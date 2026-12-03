using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using UOM.Domain.Entities;
using UOM.Domain.Enums;
using UOM.Infrastructure.Identity;
using UOM.Web.Models;

namespace UOM.Web.Controllers;

[Route("teskilat-alani")]
public sealed class TeskilatAreaController(
    TeskilatSignInService signIn,
    TeskilatAccountService accounts,
    ILogger<TeskilatAreaController> logger) : Controller
{
    [AllowAnonymous]
    [HttpGet("giris")]
    public async Task<IActionResult> Login(CancellationToken cancellationToken)
    {
        if (await IsTeskilatSignedInAsync() && await CurrentAccountAsync(cancellationToken) is not null)
        {
            return RedirectToAction(nameof(Home));
        }

        return View(new TeskilatLoginViewModel());
    }

    [AllowAnonymous]
    [HttpPost("giris")]
    [EnableRateLimiting("login")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(TeskilatLoginViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var account = await signIn.FindByPasswordAsync(model.Name, model.Password, cancellationToken);
        if (account is null)
        {
            model.Password = string.Empty;
            ModelState.Remove(nameof(model.Password));
            ModelState.AddModelError(string.Empty, "Geçersiz giriş denemesi.");
            return View(model);
        }

        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, account.Id.ToString()),
                new Claim(ClaimTypes.Name, account.Name),
                new Claim(TeskilatAuth.RankClaim, RankName(account.Rank)),
            ],
            TeskilatAuth.Scheme));

        await HttpContext.SignInAsync(
            TeskilatAuth.Scheme,
            principal,
            new AuthenticationProperties
            {
                IsPersistent = false,
                AllowRefresh = true,
            });

        logger.LogInformation("Teşkilat girişi: {AccountId}", account.Id);
        return RedirectToAction(nameof(Home));
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpGet("")]
    public async Task<IActionResult> Home(CancellationToken cancellationToken)
    {
        var account = await CurrentAccountAsync(cancellationToken);
        if (account is null)
        {
            await HttpContext.SignOutAsync(TeskilatAuth.Scheme);
            return RedirectToAction(nameof(Login));
        }

        return View(HomeModel(account));
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpGet("hesaplar")]
    public async Task<IActionResult> Accounts(CancellationToken cancellationToken)
    {
        var account = await CurrentAccountAsync(cancellationToken);
        if (account is null)
        {
            await HttpContext.SignOutAsync(TeskilatAuth.Scheme);
            return RedirectToAction(nameof(Login));
        }

        if (account.Rank != TeskilatRank.Parent)
        {
            return RedirectToAction(nameof(Home));
        }

        return View(await AccountPageAsync(cancellationToken));
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("hesaplar/{id:int}/ac")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Open(int id, string? password, CancellationToken cancellationToken)
    {
        var account = await CurrentAccountAsync(cancellationToken);
        if (account is null)
        {
            await HttpContext.SignOutAsync(TeskilatAuth.Scheme);
            return RedirectToAction(nameof(Login));
        }

        if (account.Rank != TeskilatRank.Parent)
        {
            return RedirectToAction(nameof(Home));
        }

        var result = await accounts.OpenChildAsync(id, password ?? string.Empty, cancellationToken);
        if (!result.Succeeded)
        {
            var page = await AccountPageAsync(cancellationToken);
            page.ErrorAccountId = id;
            page.Error = result.Error;
            return View(nameof(Accounts), page);
        }

        logger.LogInformation("Teşkilat child hesabı açıldı: {AccountId}", id);
        return RedirectToAction(nameof(Accounts));
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("hesaplar/{id:int}/kapat")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Close(int id, CancellationToken cancellationToken)
    {
        var account = await CurrentAccountAsync(cancellationToken);
        if (account is null)
        {
            await HttpContext.SignOutAsync(TeskilatAuth.Scheme);
            return RedirectToAction(nameof(Login));
        }

        if (account.Rank != TeskilatRank.Parent)
        {
            return RedirectToAction(nameof(Home));
        }

        if (await accounts.CloseChildAsync(id, cancellationToken))
        {
            logger.LogInformation("Teşkilat child hesabı kapatıldı: {AccountId}", id);
        }

        return RedirectToAction(nameof(Accounts));
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("cikis")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(TeskilatAuth.Scheme);
        return RedirectToAction(nameof(Login));
    }

    private async Task<TeskilatAccountsPageModel> AccountPageAsync(CancellationToken cancellationToken)
    {
        var rows = await accounts.ListAsync(cancellationToken);
        return new TeskilatAccountsPageModel
        {
            Accounts = rows.Select(row => new TeskilatAccountRowModel
            {
                Id = row.Id,
                Name = row.Name,
                Rank = RankName(row.Rank),
                IsOpen = row.IsOpen,
                CanToggle = row.Rank == TeskilatRank.Child,
            }).ToList(),
        };
    }

    private async Task<TeskilatAccount?> CurrentAccountAsync(CancellationToken cancellationToken)
    {
        var raw = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!int.TryParse(raw, out var id))
        {
            return null;
        }

        return await accounts.FindActiveAsync(id, cancellationToken);
    }

    private static TeskilatHomeViewModel HomeModel(TeskilatAccount account) =>
        new()
        {
            Name = account.Name,
            Rank = RankName(account.Rank),
            CanManageAccounts = account.Rank == TeskilatRank.Parent,
        };

    private async Task<bool> IsTeskilatSignedInAsync()
    {
        var result = await HttpContext.AuthenticateAsync(TeskilatAuth.Scheme);
        return result.Succeeded && result.Principal?.Identity?.IsAuthenticated == true;
    }

    private static string RankName(TeskilatRank rank) => rank switch
    {
        TeskilatRank.Parent => "parent",
        TeskilatRank.Child => "child",
        _ => rank.ToString().ToLowerInvariant(),
    };
}
