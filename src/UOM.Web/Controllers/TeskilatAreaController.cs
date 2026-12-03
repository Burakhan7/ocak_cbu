using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using UOM.Domain.Enums;
using UOM.Infrastructure.Identity;
using UOM.Web.Models;

namespace UOM.Web.Controllers;

[Route("teskilat-alani")]
public sealed class TeskilatAreaController(TeskilatSignInService signIn, ILogger<TeskilatAreaController> logger) : Controller
{
    [AllowAnonymous]
    [HttpGet("giris")]
    public async Task<IActionResult> Login()
    {
        if (await IsTeskilatSignedInAsync())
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
    public IActionResult Home() =>
        View(new TeskilatHomeViewModel
        {
            Name = User.Identity?.Name ?? string.Empty,
            Rank = User.FindFirst(TeskilatAuth.RankClaim)?.Value ?? string.Empty,
        });

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("cikis")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(TeskilatAuth.Scheme);
        return RedirectToAction(nameof(Login));
    }

    private async Task<bool> IsTeskilatSignedInAsync()
    {
        var result = await HttpContext.AuthenticateAsync(TeskilatAuth.Scheme);
        return result.Succeeded && result.Principal?.Identity?.IsAuthenticated == true;
    }

    private static string RankName(TeskilatRank rank) =>
        rank == TeskilatRank.Parent ? "parent" : rank.ToString().ToLowerInvariant();
}
