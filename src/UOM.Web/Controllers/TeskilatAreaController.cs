using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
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
    TeskilatPermissionService permissions,
    TeskilatMessageService messages,
    TeskilatTaskService tasks,
    IFileVersionProvider fileVersions,
    ILogger<TeskilatAreaController> logger) : Controller
{
    private static readonly string[] ArchiveShelfOrder =
    [
        "Yunusemre", "Şehzadeler", "Akhisar", "Salihli", "Turgutlu", "Soma", "Alaşehir",
        "Saruhanlı", "Kula", "Demirci", "Kırkağaç", "Gördes", "Sarıgöl", "Selendi",
        "Ahmetli", "Gölmarmara", "Köprübaşı",
    ];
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
    public async Task<IActionResult> Login(TeskilatLoginViewModel model, string? yanit, CancellationToken cancellationToken)
    {
        // yanit=json: giriş sayfasındaki kurt animasyonu formu fetch ile gönderir; yönlendirme yerine JSON alır.
        var json = string.Equals(yanit, "json", StringComparison.OrdinalIgnoreCase);
        if (!ModelState.IsValid)
        {
            if (json)
            {
                var first = ModelState.Values.SelectMany(entry => entry.Errors).FirstOrDefault()?.ErrorMessage;
                return Json(new { ok = false, error = string.IsNullOrEmpty(first) ? "Geçersiz giriş denemesi." : first });
            }

            return View(model);
        }

        var account = await signIn.FindByPasswordAsync(model.Name, model.Password, cancellationToken);
        if (account is null)
        {
            if (json)
            {
                return Json(new { ok = false, error = "Geçersiz giriş denemesi." });
            }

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

        if (json)
        {
            HttpContext.Items[TeskilatAuth.JsonLoginItem] = true;
        }

        await HttpContext.SignInAsync(
            TeskilatAuth.Scheme,
            principal,
            new AuthenticationProperties
            {
                IsPersistent = false,
                AllowRefresh = true,
            });

        logger.LogInformation("Teşkilat girişi: {AccountId}", account.Id);
        if (json)
        {
            var parent = account.Rank == TeskilatRank.Parent;
            return Json(new
            {
                ok = true,
                redirect = Url.Action(nameof(Home)) ?? "/teskilat-alani",
                preload = LandingAssets(parent),
                map = parent ? Url.Content("~/img/map/") : null,
            });
        }

        return RedirectToAction(nameof(Home));
    }

    // Girişten sonra açılacak sayfanın istediği dosyalar; URL'ler sayfadaki asp-append-version ile aynı (?v=),
    // böylece giriş animasyonu sırasında indirilenler önbellekten gelir.
    private IReadOnlyList<string> LandingAssets(bool parent)
    {
        string Versioned(string path) => fileVersions.AddFileVersionToPath(Request.PathBase, Url.Content(path));
        var common = new List<string>
        {
            Url.Content("~/lib/bootstrap/dist/css/bootstrap.min.css"),
            Versioned("~/css/tokens.css"),
            Versioned("~/css/site.css"),
            Versioned("~/js/teskilat-dialog.js"),
        };
        if (parent)
        {
            common.Add(Versioned("~/css/teskilat-map-25d.css"));
            common.Add(Versioned("~/js/teskilat-map-25d.js"));
            common.Add(Url.Content("~/img/map/districts.json"));
        }
        else
        {
            common.Add(Versioned("~/css/teskilat-kurmay.css"));
            common.Add(Versioned("~/js/teskilat-pano.js"));
            common.Add(Versioned("~/js/teskilat-kurmay.js"));
        }

        return common;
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

        if (account.Rank == TeskilatRank.Parent)
        {
            return View("AreaMap", await BoardPageAsync(account, cancellationToken));
        }

        return View(await ChildDeskAsync(account, cancellationToken));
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

        return View(await DeskPageAsync(null, cancellationToken));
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
            var page = await DeskPageAsync(null, cancellationToken);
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
    [HttpGet("izinler")]
    public async Task<IActionResult> Permissions(string? ilce, CancellationToken cancellationToken)
    {
        if (await ParentOnlyAsync(cancellationToken) is { } denied)
        {
            return denied;
        }

        return View(nameof(Accounts), await DeskPageAsync(ilce, cancellationToken));
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("izinler/anahtar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetChildToChild(bool enabled, CancellationToken cancellationToken)
    {
        if (await ParentOnlyAsync(cancellationToken) is { } denied)
        {
            return denied;
        }

        await permissions.SetChildToChildAsync(enabled, cancellationToken);
        logger.LogInformation("İlçeler arası iletişim anahtarı: {Enabled}", enabled);
        return RedirectToAction(nameof(Permissions));
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("izinler/{id:int}/ac")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> OpenPermission(int id, string? ilce, CancellationToken cancellationToken)
    {
        if (await ParentOnlyAsync(cancellationToken) is { } denied)
        {
            return denied;
        }

        if (await permissions.SetPairAsync(id, isOpen: true, cancellationToken))
        {
            logger.LogInformation("Teşkilat izin satırı açıldı: {PermissionId}", id);
        }

        return PermissionReturn(ilce);
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("izinler/{id:int}/kapat")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ClosePermission(int id, string? ilce, CancellationToken cancellationToken)
    {
        if (await ParentOnlyAsync(cancellationToken) is { } denied)
        {
            return denied;
        }

        if (await permissions.SetPairAsync(id, isOpen: false, cancellationToken))
        {
            logger.LogInformation("Teşkilat izin satırı kapatıldı: {PermissionId}", id);
        }

        return PermissionReturn(ilce);
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpGet("yazismalar")]
    public async Task<IActionResult> Messages(CancellationToken cancellationToken)
    {
        if (await SignedInAsync(cancellationToken) is not { } account)
        {
            return RedirectToAction(nameof(Login));
        }

        return View(await MessageListAsync(account, cancellationToken));
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("yazismalar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Send(int recipientId, string? body, CancellationToken cancellationToken)
    {
        if (await SignedInAsync(cancellationToken) is not { } account)
        {
            return RedirectToAction(nameof(Login));
        }

        var result = await messages.SendAsync(account, recipientId, body, cancellationToken);
        if (!result.Succeeded)
        {
            var page = await MessageListAsync(account, cancellationToken);
            page.Error = result.Error;
            return View(nameof(Messages), page);
        }

        logger.LogInformation("Teşkilat iletisi: {SenderId} -> {RecipientId}, yazışma {ThreadId}", account.Id, recipientId, result.ThreadId);
        return RedirectToAction(nameof(Thread), new { id = result.ThreadId });
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpGet("yazismalar/{id:int}")]
    public async Task<IActionResult> Thread(int id, CancellationToken cancellationToken)
    {
        if (await SignedInAsync(cancellationToken) is not { } account)
        {
            return RedirectToAction(nameof(Login));
        }

        var thread = await messages.OpenAsync(account, id, cancellationToken);
        if (thread is null)
        {
            return RedirectToAction(nameof(Messages));
        }

        return View(ThreadPage(thread));
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("yazismalar/{id:int}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reply(int id, string? body, CancellationToken cancellationToken)
    {
        if (await SignedInAsync(cancellationToken) is not { } account)
        {
            return RedirectToAction(nameof(Login));
        }

        var result = await messages.ReplyAsync(account, id, body, cancellationToken);
        if (result.Hidden)
        {
            return RedirectToAction(nameof(Messages));
        }

        if (!result.Succeeded)
        {
            var thread = await messages.OpenAsync(account, id, cancellationToken);
            if (thread is null)
            {
                return RedirectToAction(nameof(Messages));
            }

            var page = ThreadPage(thread);
            page.Error = result.Error;
            return View(nameof(Thread), page);
        }

        logger.LogInformation("Teşkilat yanıtı: {SenderId}, yazışma {ThreadId}", account.Id, id);
        return RedirectToAction(nameof(Thread), new { id });
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpGet("gorevler")]
    public async Task<IActionResult> Tasks(CancellationToken cancellationToken)
    {
        if (await SignedInAsync(cancellationToken) is not { } account)
        {
            return RedirectToAction(nameof(Login));
        }

        var page = await TaskListAsync(account, cancellationToken);
        if (TempData["TaskSaved"] is string saved && int.TryParse(saved, out var savedId))
        {
            page.SavedTaskId = savedId;
        }

        return View(page);
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("gorevler")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Assign(int[]? assigneeId, string? title, string? body, string? due, CancellationToken cancellationToken)
    {
        if (await SignedInAsync(cancellationToken) is not { } account)
        {
            return RedirectToAction(nameof(Login));
        }

        var result = await tasks.AssignManyAsync(account, assigneeId ?? [], title, body, due, cancellationToken);
        if (result.Forbidden)
        {
            return RedirectToAction(nameof(Tasks));
        }

        if (!result.Succeeded)
        {
            var page = await TaskListAsync(account, cancellationToken);
            page.Error = result.Error;
            page.Title = title?.Trim() ?? string.Empty;
            page.Body = body?.Trim() ?? string.Empty;
            page.Due = due?.Trim() ?? string.Empty;
            page.SelectedAssigneeIds = assigneeId ?? [];
            return View(nameof(Tasks), page);
        }

        logger.LogInformation(
            "Teşkilat görevi: {AssignerId} -> {TaskIds}",
            account.Id,
            string.Join(',', result.TaskIds));
        if (result.TaskIds.Count > 1)
        {
            return RedirectToAction(nameof(Tasks));
        }

        return RedirectToAction(nameof(TaskDetail), new { id = result.TaskId });
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("gorevler/{id:int}/ilerleme")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetProgress(int id, string? progress, CancellationToken cancellationToken)
    {
        if (await SignedInAsync(cancellationToken) is not { } account)
        {
            return RedirectToAction(nameof(Login));
        }

        if (!TryParseProgress(progress, out var value))
        {
            if (account.Rank != TeskilatRank.Parent)
            {
                return RedirectToAction(nameof(Tasks));
            }

            var invalid = await TaskListAsync(account, cancellationToken);
            invalid.Error = "İlerleme Verildi, Sürüyor veya Bitti olabilir.";
            return View(nameof(Tasks), invalid);
        }

        var result = await tasks.SetProgressAsync(account, id, value, cancellationToken);
        if (result.Forbidden)
        {
            return RedirectToAction(nameof(Tasks));
        }

        if (!result.Succeeded)
        {
            var page = await TaskListAsync(account, cancellationToken);
            page.Error = result.Error;
            return View(nameof(Tasks), page);
        }

        if (value == TeskilatTaskProgress.Bitti)
        {
            await messages.EnsureArchivedThreadsAsync(cancellationToken);
        }

        logger.LogInformation("Teşkilat görev ilerlemesi: {AccountId} görev {TaskId} {Progress}", account.Id, id, value);
        TempData["TaskSaved"] = id.ToString();
        return RedirectToAction(nameof(Tasks));
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpGet("gorevler/{id:int}")]
    public async Task<IActionResult> TaskDetail(int id, CancellationToken cancellationToken)
    {
        if (await SignedInAsync(cancellationToken) is not { } account)
        {
            return RedirectToAction(nameof(Login));
        }

        var task = await tasks.OpenAsync(account, id, cancellationToken);
        if (task is null)
        {
            return RedirectToAction(nameof(Tasks));
        }

        await messages.MarkTaskSeenAsync(account, task.Id, cancellationToken);
        return View(await TaskPageAsync(task, null, cancellationToken));
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("gorevler/{id:int}/ileti")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(30_000_000)]
    public async Task<IActionResult> ReplyOnTask(
        int id,
        string? body,
        string? yanit,
        IFormFile? ses,
        IFormFile? dosya,
        CancellationToken cancellationToken)
    {
        if (await SignedInAsync(cancellationToken) is not { } account)
        {
            return RedirectToAction(nameof(Login));
        }

        var task = await tasks.OpenAsync(account, id, cancellationToken);
        if (task is null)
        {
            if (WantsJson(yanit))
            {
                return Json(new { ok = false, error = "Görev bulunamadı." });
            }

            return RedirectToAction(nameof(Tasks));
        }

        if (ses is { Length: > 0 } && dosya is { Length: > 0 })
        {
            if (WantsJson(yanit))
            {
                return Json(new { ok = false, error = "Tek ek gönderilebilir." });
            }

            var clash = await TaskPageAsync(task, "Tek ek gönderilebilir.", cancellationToken);
            return View(nameof(TaskDetail), clash);
        }

        var result = await SendTaskMessageAsync(account, id, body, ses, dosya, cancellationToken);
        if (!result.Succeeded)
        {
            if (WantsJson(yanit))
            {
                return Json(new { ok = false, error = result.Error });
            }

            var page = await TaskPageAsync(task, result.Error, cancellationToken);
            return View(nameof(TaskDetail), page);
        }

        await messages.MarkTaskSeenAsync(account, id, cancellationToken);
        logger.LogInformation("Teşkilat görev yanıtı: {SenderId}, görev {TaskId}", account.Id, id);
        if (!WantsJson(yanit))
        {
            return RedirectToAction(nameof(TaskDetail), new { id });
        }

        var latest = await messages.LatestMessageAsync(id, cancellationToken);
        var sentAt = latest?.SentAtUtc ?? DateTime.UtcNow;
        var kind = latest?.AttachmentKind;
        var fresh = await tasks.OpenAsync(account, id, cancellationToken);
        var progress = fresh?.Progress ?? TeskilatTaskProgress.Verildi;
        return Json(new
        {
            ok = true,
            sender = latest?.SenderName ?? account.Name,
            body = latest?.Body ?? body?.Trim() ?? string.Empty,
            time = TeskilatDialogTime.Clock(sentAt),
            at = TeskilatDialogTime.Iso(sentAt),
            own = true,
            kind,
            name = latest?.AttachmentFileName,
            contentType = latest?.AttachmentContentType,
            url = string.IsNullOrEmpty(kind) || latest is null ? null : $"/teskilat-alani/iletler/{latest.Id}/ek",
            state = TeskilatTaskProgressText.Label(progress),
            cable = TeskilatTaskProgressText.Cable(progress),
        });
    }

    private async Task<TeskilatTaskPageModel> TaskPageAsync(
        TeskilatTaskView task,
        string? error,
        CancellationToken cancellationToken)
    {
        var lines = await messages.MessagesForTaskAsync(task.Id, cancellationToken);
        return new TeskilatTaskPageModel
        {
            Id = task.Id,
            Title = task.Title,
            Body = task.Body,
            AssigneeName = task.AssigneeName,
            Progress = task.Progress,
            Due = task.DueOn is DateOnly dueOn ? TeskilatDialogTime.Day(dueOn) : string.Empty,
            Late = task.Progress != TeskilatTaskProgress.Bitti && TeskilatDialogTime.Past(task.DueOn),
            Error = error,
            CanReply = task.Progress != TeskilatTaskProgress.Bitti,
            Messages = lines.Select(MapStored).ToList(),
        };
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpGet("merkez")]
    public async Task<IActionResult> ParentScreen(CancellationToken cancellationToken)
    {
        if (await ParentOnlyAsync(cancellationToken) is { } denied)
        {
            return denied;
        }

        var account = await CurrentAccountAsync(cancellationToken);
        if (account is null)
        {
            await HttpContext.SignOutAsync(TeskilatAuth.Scheme);
            return RedirectToAction(nameof(Login));
        }

        return View(await BoardPageAsync(account, cancellationToken));
    }

    private async Task<TeskilatBoardPageModel> BoardPageAsync(TeskilatAccount account, CancellationToken cancellationToken)
    {
        var board = await tasks.GetBoardDistrictsAsync(cancellationToken);
        var dialogs = await messages.DialogsForDistrictsAsync(
            account.Id,
            board.Districts.Select(district => (district.Slug, district.AccountId)).ToList(),
            cancellationToken);
        var bySlug = dialogs.ToDictionary(dialog => dialog.Slug, StringComparer.OrdinalIgnoreCase);
        return new TeskilatBoardPageModel
        {
            Name = account.Name,
            Rank = RankName(account.Rank),
            Monogram = TeskilatMonogram.From(account.Name),
            Error = TempData["BoardError"] as string,
            Connected = MapDistricts(board.Connected),
            Districts = MapDistricts(board.Districts, bySlug),
            Dialogs = board.Districts.Select(district => MapDialog(district, bySlug)).ToList(),
        };
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpGet("ilce/{slug}")]
    public async Task<IActionResult> District(string slug, int? gorev, int? arsiv, CancellationToken cancellationToken)
    {
        if (await ParentOnlyAsync(cancellationToken) is { } denied)
        {
            return denied;
        }

        var page = await DistrictPageAsync(slug, gorev, arsiv, cancellationToken);
        if (page is null)
        {
            return RedirectToAction(nameof(ParentScreen));
        }

        return View(page);
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("ilce/{slug}/gorev/{taskId:int}")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(30_000_000)]
    public async Task<IActionResult> SendDistrict(
        string slug,
        int taskId,
        string? body,
        string? yanit,
        IFormFile? ses,
        IFormFile? dosya,
        CancellationToken cancellationToken)
    {
        if (await ParentOnlyAsync(cancellationToken) is { } denied)
        {
            return denied;
        }

        if (await CurrentAccountAsync(cancellationToken) is not { } account)
        {
            return RedirectToAction(nameof(Login));
        }

        var district = await FindDistrictAsync(slug, cancellationToken);
        if (district is null)
        {
            return RedirectToAction(nameof(ParentScreen));
        }

        if (!await tasks.AssigneeOwnsAsync(district.AccountId ?? 0, taskId, cancellationToken))
        {
            if (WantsJson(yanit))
            {
                return Json(new { ok = false, error = "Görev bulunamadı." });
            }

            var missing = await DistrictPageAsync(slug, null, null, cancellationToken);
            if (missing is null)
            {
                return RedirectToAction(nameof(ParentScreen));
            }

            missing.Error = "Görev bulunamadı.";
            return View(nameof(District), missing);
        }

        if (ses is { Length: > 0 } && dosya is { Length: > 0 })
        {
            if (WantsJson(yanit))
            {
                return Json(new { ok = false, error = "Tek ek gönderilebilir." });
            }

            var clash = await DistrictPageAsync(slug, taskId, null, cancellationToken);
            if (clash is null)
            {
                return RedirectToAction(nameof(ParentScreen));
            }

            clash.Error = "Tek ek gönderilebilir.";
            return View(nameof(District), clash);
        }

        var result = await SendTaskMessageAsync(account, taskId, body, ses, dosya, cancellationToken);
        if (!result.Succeeded)
        {
            if (WantsJson(yanit))
            {
                return Json(new { ok = false, error = result.Error });
            }

            var page = await DistrictPageAsync(slug, taskId, null, cancellationToken);
            if (page is null)
            {
                return RedirectToAction(nameof(ParentScreen));
            }

            page.Error = result.Error;
            return View(nameof(District), page);
        }

        logger.LogInformation("Teşkilat görev iletisi: {SenderId}, görev {TaskId}", account.Id, taskId);
        await messages.MarkTaskSeenAsync(account, taskId, cancellationToken);
        if (WantsJson(yanit))
        {
            var latest = await messages.LatestMessageAsync(taskId, cancellationToken);
            var sentAt = latest?.SentAtUtc ?? DateTime.UtcNow;
            var kind = latest?.AttachmentKind;
            var fresh = await tasks.OpenAsync(account, taskId, cancellationToken);
            var progress = fresh?.Progress ?? TeskilatTaskProgress.Verildi;
            return Json(new
            {
                ok = true,
                sender = latest?.SenderName ?? account.Name,
                body = latest?.Body ?? body?.Trim() ?? string.Empty,
                time = TeskilatDialogTime.Clock(sentAt),
                at = TeskilatDialogTime.Iso(sentAt),
                own = true,
                kind,
                name = latest?.AttachmentFileName,
                contentType = latest?.AttachmentContentType,
                url = string.IsNullOrEmpty(kind) || latest is null ? null : $"/teskilat-alani/iletler/{latest.Id}/ek",
                state = TeskilatTaskProgressText.Label(progress),
                cable = TeskilatTaskProgressText.Cable(progress),
            });
        }

        return RedirectToAction(nameof(District), new { slug, gorev = taskId });
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("ilce/{slug}/gorev/{taskId:int}/goruldu")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkDistrictTaskSeen(string slug, int taskId, CancellationToken cancellationToken)
    {
        if (await CurrentAccountAsync(cancellationToken) is not { } account)
        {
            await HttpContext.SignOutAsync(TeskilatAuth.Scheme);
            return RedirectToAction(nameof(Login));
        }

        var district = await FindDistrictAsync(slug, cancellationToken);
        if (district is null
            || (account.Rank != TeskilatRank.Parent && district.AccountId != account.Id)
            || !await tasks.AssigneeOwnsAsync(district.AccountId ?? 0, taskId, cancellationToken))
        {
            return NotFound();
        }

        if (!await messages.MarkTaskSeenAsync(account, taskId, cancellationToken))
        {
            return NotFound();
        }

        return Json(new { ok = true });
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("ilce/{slug}/gorev/{taskId:int}/bitir")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> FinishTask(string slug, int taskId, string? yanit, CancellationToken cancellationToken) =>
        TaskWindowAsync(slug, taskId, yanit, (account, id, token) => tasks.FinishAsync(account, id, token), "Teşkilat görevi bitti: {TaskId}", cancellationToken);

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("ilce/{slug}/gorev/{taskId:int}/askiya")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> SuspendTask(string slug, int taskId, string? yanit, CancellationToken cancellationToken) =>
        TaskWindowAsync(slug, taskId, yanit, (account, id, token) => tasks.SuspendAsync(account, id, token), "Teşkilat görevi askıya alındı: {TaskId}", cancellationToken);

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("ilce/{slug}/gorev/{taskId:int}/devam")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> ResumeTask(string slug, int taskId, string? yanit, CancellationToken cancellationToken) =>
        TaskWindowAsync(slug, taskId, yanit, (account, id, token) => tasks.ResumeAsync(account, id, token), "Teşkilat görevine devam: {TaskId}", cancellationToken);

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("ilce/{slug}/gorev/{taskId:int}/sil")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> DeleteSuspendedTask(string slug, int taskId, string? yanit, CancellationToken cancellationToken) =>
        TaskWindowAsync(slug, taskId, yanit, (account, id, token) => tasks.DeleteSuspendedAsync(account, id, token), "Teşkilat görevi silindi: {TaskId}", cancellationToken);

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("ilce/{slug}/gorev/{taskId:int}/arsivden")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> RestoreArchivedTask(string slug, int taskId, string? yanit, CancellationToken cancellationToken) =>
        TaskWindowAsync(slug, taskId, yanit, (account, id, token) => tasks.RestoreArchivedAsync(account, id, token), "Teşkilat arşiv görevi bağlandı: {TaskId}", cancellationToken);

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("ilce/{slug}/gorev/{taskId:int}/arsiv-sil")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> DeleteArchivedTask(string slug, int taskId, string? yanit, CancellationToken cancellationToken) =>
        TaskWindowAsync(slug, taskId, yanit, (account, id, token) => tasks.DeleteArchivedAsync(account, id, token), "Teşkilat arşiv görevi silindi: {TaskId}", cancellationToken);

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpGet("iletler/{messageId:int}/ek")]
    public async Task<IActionResult> Attachment(int messageId, CancellationToken cancellationToken)
    {
        if (await CurrentAccountAsync(cancellationToken) is not { } account)
        {
            await HttpContext.SignOutAsync(TeskilatAuth.Scheme);
            return RedirectToAction(nameof(Login));
        }

        var opened = await messages.OpenAttachmentAsync(account, messageId, cancellationToken);
        if (opened is null)
        {
            return NotFound();
        }

        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, no-store";
        return opened.Inline
            ? File(opened.Stream, opened.ContentType, enableRangeProcessing: true)
            : File(opened.Stream, opened.ContentType, opened.DownloadName, enableRangeProcessing: true);
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpGet("ilce/{slug}/gorev")]
    public async Task<IActionResult> AddDistrictTask(string slug, CancellationToken cancellationToken)
    {
        if (await ParentOnlyAsync(cancellationToken) is { } denied)
        {
            return denied;
        }

        var page = await DistrictFormAsync(slug, cancellationToken);
        return page is null ? NotFound() : View(page);
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("ilce/{slug}/gorev")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddDistrictTask(string slug, string? title, string? body, string? due, IFormFile? gorsel, CancellationToken cancellationToken)
    {
        if (await ParentOnlyAsync(cancellationToken) is { } denied)
        {
            return denied;
        }

        var district = await FindDistrictAsync(slug, cancellationToken);
        if (district?.AccountId is not int assigneeId)
        {
            return NotFound();
        }

        if (await CurrentAccountAsync(cancellationToken) is not { } account)
        {
            return RedirectToAction(nameof(Login));
        }

        var result = await tasks.AssignAsync(account, assigneeId, title, body, due, cancellationToken);
        if (result.Forbidden || !result.Succeeded)
        {
            return View(new TeskilatDistrictFormPageModel
            {
                Name = district.Name,
                Slug = district.Slug,
                Monogram = TeskilatMonogram.From(district.Name),
                Title = title,
                Body = body,
                Due = due,
                Error = result.Error,
            });
        }

        if (result.TaskId is int taskId)
        {
            await SendTaskMessageAsync(account, taskId, body, null, gorsel, cancellationToken);
        }

        logger.LogInformation("Teşkilat görevi ilçe sayfasından: {AssignerId} -> {AssigneeId}", account.Id, assigneeId);
        return RedirectToAction(nameof(ParentScreen));
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpGet("ilce/{slug}/duzenle")]
    public async Task<IActionResult> EditDistrict(string slug, CancellationToken cancellationToken)
    {
        if (await ParentOnlyAsync(cancellationToken) is { } denied)
        {
            return denied;
        }

        var page = await DistrictFormAsync(slug, cancellationToken);
        return page is null ? NotFound() : View(page);
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("ilce/{slug}/duzenle")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditDistrict(string slug, string? password, CancellationToken cancellationToken)
    {
        if (await ParentOnlyAsync(cancellationToken) is { } denied)
        {
            return denied;
        }

        var district = await FindDistrictAsync(slug, cancellationToken);
        if (district?.AccountId is not int accountId)
        {
            return NotFound();
        }

        var result = await accounts.SetChildPasswordAsync(accountId, password ?? string.Empty, cancellationToken);
        if (!result.Succeeded)
        {
            return View(new TeskilatDistrictFormPageModel
            {
                Name = district.Name,
                Slug = district.Slug,
                Monogram = TeskilatMonogram.From(district.Name),
                Error = result.Error,
            });
        }

        logger.LogInformation("Teşkilat child şifresi ilçe sayfasından yazıldı: {AccountId}", accountId);
        return RedirectToAction(nameof(ParentScreen));
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpGet("arsiv")]
    public async Task<IActionResult> Archive(CancellationToken cancellationToken)
    {
        if (await ParentOnlyAsync(cancellationToken) is { } denied)
        {
            return denied;
        }

        var rows = await messages.ListArchiveAsync(cancellationToken);
        var compare = StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), ignoreCase: true);
        var grouped = rows.GroupBy(row => row.DistrictName, compare)
            .ToDictionary(group => group.Key, group => group.ToList(), compare);
        var districts = ArchiveShelfOrder.Select(name => ArchiveDistrict(name, grouped)).ToList();
        foreach (var name in grouped.Keys)
        {
            if (!ArchiveShelfOrder.Contains(name, compare))
            {
                districts.Add(ArchiveDistrict(name, grouped));
            }
        }

        return View(new TeskilatArchivePageModel
        {
            Rows = rows.Select(MapArchiveRow).ToList(),
            Districts = districts,
        });
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpGet("arsivim")]
    public async Task<IActionResult> OwnArchive(CancellationToken cancellationToken)
    {
        if (await CurrentAccountAsync(cancellationToken) is not { } account)
        {
            await HttpContext.SignOutAsync(TeskilatAuth.Scheme);
            return RedirectToAction(nameof(Login));
        }

        if (account.Rank == TeskilatRank.Parent)
        {
            return RedirectToAction(nameof(Archive));
        }

        return View(await ChildArchiveAsync(account, cancellationToken));
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpGet("arsiv/{taskId:int}")]
    public async Task<IActionResult> ArchiveThread(int taskId, CancellationToken cancellationToken)
    {
        if (await ParentOnlyAsync(cancellationToken) is { } denied)
        {
            return denied;
        }

        var thread = await messages.OpenArchiveAsync(taskId, cancellationToken);
        if (thread is null)
        {
            return RedirectToAction(nameof(Archive));
        }

        return View(new TeskilatArchiveThreadPageModel
        {
            TaskId = thread.TaskId,
            DistrictName = thread.DistrictName,
            Title = thread.Title,
            Messages = thread.Messages.Select(MapStored).ToList(),
        });
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("merkez/hesaplar/{id:int}/ac")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> OpenOnScreen(int id, string? password, CancellationToken cancellationToken)
    {
        if (await ParentOnlyAsync(cancellationToken) is { } denied)
        {
            return denied;
        }

        var result = await accounts.OpenChildAsync(id, password ?? string.Empty, cancellationToken);
        if (!result.Succeeded)
        {
            RememberBoardError(result.Error);
            return RedirectToAction(nameof(ParentScreen));
        }

        logger.LogInformation("Teşkilat child hesabı merkezden açıldı: {AccountId}", id);
        return RedirectToAction(nameof(ParentScreen));
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("merkez/hesaplar/{id:int}/sifre")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditOnScreen(int id, string? password, CancellationToken cancellationToken)
    {
        if (await ParentOnlyAsync(cancellationToken) is { } denied)
        {
            return denied;
        }

        var result = await accounts.SetChildPasswordAsync(id, password ?? string.Empty, cancellationToken);
        if (!result.Succeeded)
        {
            RememberBoardError(result.Error);
            return RedirectToAction(nameof(ParentScreen));
        }

        logger.LogInformation("Teşkilat child şifresi merkezden yazıldı: {AccountId}", id);
        return RedirectToAction(nameof(ParentScreen));
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("merkez/hesaplar/{id:int}/kapat")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CloseOnScreen(int id, CancellationToken cancellationToken)
    {
        if (await ParentOnlyAsync(cancellationToken) is { } denied)
        {
            return denied;
        }

        if (await accounts.CloseChildAsync(id, cancellationToken))
        {
            logger.LogInformation("Teşkilat child hesabı merkezden kapatıldı: {AccountId}", id);
        }

        return RedirectToAction(nameof(ParentScreen));
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("merkez/izinler/anahtar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SwitchOnScreen(bool enabled, CancellationToken cancellationToken)
    {
        if (await ParentOnlyAsync(cancellationToken) is { } denied)
        {
            return denied;
        }

        await permissions.SetChildToChildAsync(enabled, cancellationToken);
        logger.LogInformation("İlçeler arası iletişim anahtarı merkezden: {Enabled}", enabled);
        return RedirectToAction(nameof(ParentScreen));
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("merkez/izinler/{id:int}/ac")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> OpenPairOnScreen(int id, CancellationToken cancellationToken)
    {
        if (await ParentOnlyAsync(cancellationToken) is { } denied)
        {
            return denied;
        }

        if (await permissions.SetPairAsync(id, isOpen: true, cancellationToken))
        {
            logger.LogInformation("Teşkilat izin satırı merkezden açıldı: {PermissionId}", id);
        }

        return RedirectToAction(nameof(ParentScreen));
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("merkez/izinler/{id:int}/kapat")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ClosePairOnScreen(int id, CancellationToken cancellationToken)
    {
        if (await ParentOnlyAsync(cancellationToken) is { } denied)
        {
            return denied;
        }

        if (await permissions.SetPairAsync(id, isOpen: false, cancellationToken))
        {
            logger.LogInformation("Teşkilat izin satırı merkezden kapatıldı: {PermissionId}", id);
        }

        return RedirectToAction(nameof(ParentScreen));
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("merkez/yazismalar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendOnScreen(int recipientId, string? body, CancellationToken cancellationToken)
    {
        if (await ParentOnlyAsync(cancellationToken) is { } denied)
        {
            return denied;
        }

        var account = await CurrentAccountAsync(cancellationToken);
        if (account is null)
        {
            await HttpContext.SignOutAsync(TeskilatAuth.Scheme);
            return RedirectToAction(nameof(Login));
        }

        var result = await messages.SendAsync(account, recipientId, body, cancellationToken);
        if (!result.Succeeded)
        {
            RememberBoardError(result.Error);
            return RedirectToAction(nameof(ParentScreen));
        }

        logger.LogInformation("Teşkilat iletisi merkezden: {SenderId} -> {RecipientId}", account.Id, recipientId);
        return RedirectToAction(nameof(ParentScreen));
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("merkez/gorevler")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AssignOnScreen(int assigneeId, string? title, string? body, string? due, CancellationToken cancellationToken)
    {
        if (await ParentOnlyAsync(cancellationToken) is { } denied)
        {
            return denied;
        }

        var account = await CurrentAccountAsync(cancellationToken);
        if (account is null)
        {
            await HttpContext.SignOutAsync(TeskilatAuth.Scheme);
            return RedirectToAction(nameof(Login));
        }

        var result = await tasks.AssignAsync(account, assigneeId, title, body, due, cancellationToken);
        if (result.Forbidden || !result.Succeeded)
        {
            RememberBoardError(result.Error);
            return RedirectToAction(nameof(ParentScreen));
        }

        logger.LogInformation("Teşkilat görevi merkezden: {AssignerId} -> {AssigneeId}", account.Id, assigneeId);
        return RedirectToAction(nameof(ParentScreen));
    }

    [Authorize(AuthenticationSchemes = TeskilatAuth.Scheme)]
    [HttpPost("cikis")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(TeskilatAuth.Scheme);
        return RedirectToAction(nameof(Login));
    }

    private async Task<TeskilatAccountsPageModel> DeskPageAsync(string? ilce, CancellationToken cancellationToken)
    {
        var page = await AccountPageAsync(cancellationToken);
        page.Permissions = await PermissionPageAsync(ilce, cancellationToken);
        return page;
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

    private IActionResult PermissionReturn(string? ilce) =>
        string.IsNullOrWhiteSpace(ilce)
            ? RedirectToAction(nameof(Permissions))
            : RedirectToAction(nameof(Permissions), new { ilce = ilce.Trim() });

    private async Task<TeskilatPermissionsPageModel> PermissionPageAsync(string? ilce, CancellationToken cancellationToken)
    {
        var pairs = await permissions.ListAsync(cancellationToken);
        var compare = StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), ignoreCase: true);
        var names = pairs
            .SelectMany(pair => new[] { pair.FromName, pair.ToName })
            .Distinct(compare)
            .OrderBy(name => name, compare)
            .ToList();
        var districts = new List<TeskilatPermissionDistrictModel>(names.Count);
        for (var index = 0; index < names.Count; index++)
        {
            var name = names[index];
            var links = new List<TeskilatPermissionLinkModel>();
            foreach (var other in names)
            {
                if (compare.Equals(other, name))
                {
                    continue;
                }

                var outgoing = pairs.FirstOrDefault(pair => compare.Equals(pair.FromName, name) && compare.Equals(pair.ToName, other));
                var incoming = pairs.FirstOrDefault(pair => compare.Equals(pair.FromName, other) && compare.Equals(pair.ToName, name));
                if (outgoing is null && incoming is null)
                {
                    continue;
                }

                links.Add(new TeskilatPermissionLinkModel
                {
                    OtherName = other,
                    OutId = outgoing?.Id ?? 0,
                    OutOpen = outgoing?.IsOpen ?? false,
                    InId = incoming?.Id ?? 0,
                    InOpen = incoming?.IsOpen ?? false,
                });
            }

            districts.Add(new TeskilatPermissionDistrictModel
            {
                Name = name,
                DialogId = "izin-" + index.ToString(CultureInfo.InvariantCulture),
                OpenCount = links.Sum(link => (link.OutOpen ? 1 : 0) + (link.InOpen ? 1 : 0)),
                Links = links,
            });
        }

        return new TeskilatPermissionsPageModel
        {
            ChildToChildEnabled = await permissions.ChildToChildEnabledAsync(cancellationToken),
            OpenDistrict = names.FirstOrDefault(name => compare.Equals(name, ilce?.Trim())),
            Districts = districts,
        };
    }

    private async Task<TeskilatMessagesPageModel> MessageListAsync(TeskilatAccount account, CancellationToken cancellationToken)
    {
        var recipients = await messages.RecipientsAsync(account, cancellationToken);
        var threads = await messages.ListAsync(account, cancellationToken);
        return new TeskilatMessagesPageModel
        {
            Recipients = recipients.Select(recipient => new TeskilatRecipientOptionModel
            {
                Id = recipient.Id,
                Name = recipient.Name,
            }).ToList(),
            Threads = threads.Select(thread => new TeskilatThreadListItemModel
            {
                Id = thread.Id,
                Title = thread.Title,
                LastBody = thread.LastBody,
            }).ToList(),
        };
    }

    private static TeskilatThreadPageModel ThreadPage(TeskilatThreadView thread) =>
        new()
        {
            Id = thread.Id,
            Title = thread.Title,
            CanReply = thread.CanReply,
            Messages = thread.Messages.Select(MapStored).ToList(),
        };

    private static bool TryParseProgress(string? value, out TeskilatTaskProgress progress)
    {
        switch (value?.Trim())
        {
            case "Verildi":
                progress = TeskilatTaskProgress.Verildi;
                return true;
            case "Suruyor":
            case "Sürüyor":
                progress = TeskilatTaskProgress.Suruyor;
                return true;
            case "Bitti":
                progress = TeskilatTaskProgress.Bitti;
                return true;
            default:
                progress = TeskilatTaskProgress.Verildi;
                return false;
        }
    }

    private static bool WantsJson(string? yanit) =>
        string.Equals(yanit, "json", StringComparison.OrdinalIgnoreCase);

    private static List<TeskilatBoardDistrictModel> MapDistricts(
        IReadOnlyList<TeskilatBoardDistrict> districts,
        IReadOnlyDictionary<string, TeskilatDistrictDialogData>? dialogs = null) =>
        districts.Select(district => new TeskilatBoardDistrictModel
        {
            Name = district.Name,
            Slug = district.Slug,
            Monogram = TeskilatMonogram.From(district.Name),
            AccountId = district.AccountId,
            ArchiveCount = dialogs is not null && dialogs.TryGetValue(district.Slug, out var dialog)
                ? dialog.Archive.Count
                : 0,
            SuspendedTaskId = district.SuspendedTaskId,
            SuspendedTitle = district.SuspendedTitle,
            Cables = district.Cables.Select(cable => new TeskilatBoardCableModel
            {
                TaskId = cable.TaskId,
                Title = cable.Title,
                Progress = cable.Progress,
            }).ToList(),
        }).ToList();

    private static TeskilatBoardDialogModel MapDialog(
        TeskilatBoardDistrict district,
        IReadOnlyDictionary<string, TeskilatDistrictDialogData> dialogs)
    {
        dialogs.TryGetValue(district.Slug, out var dialog);
        return new TeskilatBoardDialogModel
        {
            Slug = district.Slug,
            Name = district.Name,
            Monogram = TeskilatMonogram.From(district.Name),
            President = district.PresidentName?.Trim() ?? string.Empty,
            ArchiveCount = dialog?.Archive.Count ?? 0,
            Live = dialog?.Live.Select(MapLive).ToList() ?? [],
            Archive = dialog?.Archive.Select(MapArchive).ToList() ?? [],
        };
    }

    private static TeskilatLiveDialogModel MapLive(TeskilatLiveDialogData task) =>
        new()
        {
            Id = task.Id,
            Title = task.Title,
            State = TeskilatTaskProgressText.Label(task.Progress),
            Cable = TeskilatTaskProgressText.Cable(task.Progress),
            Suspended = task.Suspended,
            Given = TeskilatDialogTime.Day(task.CreatedAtUtc),
            Due = task.DueOn is DateOnly due ? TeskilatDialogTime.Day(due) : string.Empty,
            Late = task.Progress != TeskilatTaskProgress.Bitti && TeskilatDialogTime.Past(task.DueOn),
            Unread = task.Unread,
            Messages = task.Messages.Select(MapLine).ToList(),
        };

    private static TeskilatArchiveDialogModel MapArchive(TeskilatArchiveDialogData task) =>
        new()
        {
            Id = task.Id,
            Title = task.Title,
            Completed = TeskilatDialogTime.Stamp(task.CompletedAtUtc),
            CompletedAt = TeskilatDialogTime.Iso(task.CompletedAtUtc),
            Preview = task.Preview,
            State = TeskilatTaskProgressText.Label(task.Progress),
            Cable = TeskilatTaskProgressText.Cable(task.Progress),
            Due = task.DueOn is DateOnly due ? TeskilatDialogTime.Day(due) : string.Empty,
            Late = TeskilatDialogTime.Past(task.DueOn),
            Messages = task.Messages.Select(MapLine).ToList(),
        };

    private static TeskilatDialogLineModel MapLine(TeskilatDialogLineData line) =>
        new()
        {
            Id = line.Id,
            Sender = line.SenderName,
            Body = line.Body,
            Time = TeskilatDialogTime.Clock(line.SentAtUtc),
            At = TeskilatDialogTime.Iso(line.SentAtUtc),
            Own = line.Own,
            Kind = line.AttachmentKind ?? string.Empty,
            Name = line.AttachmentFileName ?? string.Empty,
            ContentType = line.AttachmentContentType ?? string.Empty,
            Url = string.IsNullOrEmpty(line.AttachmentKind) ? string.Empty : $"/teskilat-alani/iletler/{line.Id}/ek",
        };

    private static TeskilatArchiveDistrictModel ArchiveDistrict(
        string name,
        Dictionary<string, List<TeskilatArchiveRow>> grouped) =>
        new()
        {
            Name = name,
            Tasks = grouped.TryGetValue(name, out var list) ? list.Select(MapArchiveRow).ToList() : [],
        };

    private static TeskilatArchiveRowModel MapArchiveRow(TeskilatArchiveRow row) =>
        new()
        {
            TaskId = row.TaskId,
            DistrictName = row.DistrictName,
            Title = row.Title,
            Started = row.StartedAtUtc == default ? string.Empty : TeskilatDialogTime.Day(row.StartedAtUtc),
            Finished = row.FinishedAtUtc == default ? string.Empty : TeskilatDialogTime.Day(row.FinishedAtUtc),
            MessageCount = row.MessageCount,
        };

    private static TeskilatMessageLineModel MapStored(TeskilatMessageLine line) =>
        new()
        {
            Id = line.Id,
            SenderName = line.SenderName,
            Body = line.Body,
            AttachmentKind = line.AttachmentKind,
            AttachmentName = line.AttachmentFileName,
            AttachmentContentType = line.AttachmentContentType,
        };

    private async Task<TeskilatMessageCommandResult> SendTaskMessageAsync(
        TeskilatAccount account,
        int taskId,
        string? body,
        IFormFile? ses,
        IFormFile? dosya,
        CancellationToken cancellationToken)
    {
        var file = ses is { Length: > 0 } ? ses : dosya is { Length: > 0 } ? dosya : null;
        if (file is null)
        {
            return await messages.SendOnTaskAsync(account, taskId, body, cancellationToken: cancellationToken);
        }

        var kind = ReferenceEquals(file, ses) ? "voice" : "media";
        await using var stream = file.OpenReadStream();
        Stream uploadStream = stream;
        if (!stream.CanSeek)
        {
            var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, cancellationToken);
            buffer.Position = 0;
            uploadStream = buffer;
        }

        var upload = new TeskilatAttachmentUpload(uploadStream, file.Length, file.FileName, kind);
        return await messages.SendOnTaskAsync(account, taskId, body, upload, cancellationToken);
    }

    private async Task<IActionResult> TaskWindowAsync(
        string slug,
        int taskId,
        string? yanit,
        Func<TeskilatAccount, int, CancellationToken, Task<TeskilatTaskCommandResult>> act,
        string logTemplate,
        CancellationToken cancellationToken)
    {
        if (await ParentOnlyAsync(cancellationToken) is { } denied)
        {
            return denied;
        }

        if (await CurrentAccountAsync(cancellationToken) is not { } account)
        {
            return RedirectToAction(nameof(Login));
        }

        var district = await FindDistrictAsync(slug, cancellationToken);
        if (district?.AccountId is not int assigneeId || !await tasks.AssigneeOwnsAsync(assigneeId, taskId, cancellationToken))
        {
            if (WantsJson(yanit))
            {
                return Json(new { ok = false, error = "Görev bulunamadı." });
            }

            return RedirectToAction(nameof(ParentScreen));
        }

        var result = await act(account, taskId, cancellationToken);
        if (result.Forbidden)
        {
            if (WantsJson(yanit))
            {
                return Json(new { ok = false, error = "Bu işlem yalnız merkezde yapılır." });
            }

            return RedirectToAction(nameof(Home));
        }

        if (!result.Succeeded)
        {
            if (WantsJson(yanit))
            {
                return Json(new { ok = false, error = result.Error });
            }

            RememberBoardError(result.Error);
            return RedirectToAction(nameof(ParentScreen));
        }

        logger.LogInformation(logTemplate, taskId);
        if (!WantsJson(yanit))
        {
            return RedirectToAction(nameof(ParentScreen));
        }

        var at = result.AtUtc ?? DateTime.UtcNow;
        return Json(new
        {
            ok = true,
            id = result.TaskId,
            suspended = result.Suspended,
            state = TeskilatTaskProgressText.Label(result.Progress),
            cable = TeskilatTaskProgressText.Cable(result.Progress),
            onBoard = result.OnBoard,
            completed = TeskilatDialogTime.Stamp(at),
            completedAt = TeskilatDialogTime.Iso(at),
        });
    }

    private void RememberBoardError(string? error)
    {
        if (!string.IsNullOrEmpty(error))
        {
            TempData["BoardError"] = error;
        }
    }

    private async Task<TeskilatTasksPageModel> TaskListAsync(TeskilatAccount account, CancellationToken cancellationToken)
    {
        var items = await tasks.ListAsync(account, cancellationToken);
        var children = account.Rank == TeskilatRank.Parent
            ? await tasks.ChildrenAsync(cancellationToken)
            : [];
        return new TeskilatTasksPageModel
        {
            CanAssign = account.Rank == TeskilatRank.Parent,
            Children = children.Select(child => new TeskilatTaskChildModel
            {
                Id = child.Id,
                Name = child.Name,
            }).ToList(),
            Tasks = items.Select(task => new TeskilatTaskListItemModel
            {
                Id = task.Id,
                Title = task.Title,
                Body = task.Body,
                AssigneeName = task.AssigneeName,
                Progress = task.Progress,
                Due = task.DueOn is DateOnly dueOn ? TeskilatDialogTime.Day(dueOn) : string.Empty,
                Late = task.Progress != TeskilatTaskProgress.Bitti && TeskilatDialogTime.Past(task.DueOn),
            }).ToList(),
        };
    }

    private async Task<TeskilatAccount?> SignedInAsync(CancellationToken cancellationToken)
    {
        var account = await CurrentAccountAsync(cancellationToken);
        if (account is null)
        {
            await HttpContext.SignOutAsync(TeskilatAuth.Scheme);
        }

        return account;
    }

    private async Task<TeskilatDistrictPageModel?> DistrictPageAsync(
        string slug,
        int? gorev,
        int? arsiv,
        CancellationToken cancellationToken)
    {
        var district = await FindDistrictAsync(slug, cancellationToken);
        if (district is null)
        {
            return null;
        }

        var rows = district.AccountId is int accountId
            ? await tasks.ListForAssigneeAsync(accountId, cancellationToken)
            : [];
        var archives = district.AccountId is int ownerId
            ? await messages.ListArchiveForAssigneeAsync(ownerId, cancellationToken)
            : [];
        var selected = rows.FirstOrDefault(item => item.Id == gorev) ?? rows.FirstOrDefault();
        var lines = selected is null
            ? []
            : await messages.MessagesForTaskAsync(selected.Id, cancellationToken);
        if (selected is not null && await CurrentAccountAsync(cancellationToken) is { } viewer)
        {
            await messages.MarkTaskSeenAsync(viewer, selected.Id, cancellationToken);
        }
        var open = archives.FirstOrDefault(item => item.TaskId == arsiv);
        var archiveLines = open is null
            ? []
            : await messages.MessagesForTaskAsync(open.TaskId, cancellationToken);
        return new TeskilatDistrictPageModel
        {
            Name = district.Name,
            Slug = district.Slug,
            Monogram = TeskilatMonogram.From(district.Name),
            HasAccount = district.AccountId is not null,
            SelectedTaskId = selected?.Id,
            OpenArchiveId = open?.TaskId,
            Tasks = rows.Select(item => new TeskilatDistrictTaskModel
            {
                Id = item.Id,
                Title = item.Title,
                Progress = item.Progress,
                ProgressLabel = TeskilatTaskProgressText.Label(item.Progress),
            }).ToList(),
            Messages = lines.Select(MapStored).ToList(),
            Archives = archives.Select(item => new TeskilatArchiveRowModel
            {
                TaskId = item.TaskId,
                DistrictName = item.DistrictName,
                Title = item.Title,
            }).ToList(),
            ArchiveMessages = archiveLines.Select(MapStored).ToList(),
        };
    }

    private async Task<TeskilatDistrictFormPageModel?> DistrictFormAsync(string slug, CancellationToken cancellationToken)
    {
        var district = await FindDistrictAsync(slug, cancellationToken);
        if (district?.AccountId is null)
        {
            return null;
        }

        return new TeskilatDistrictFormPageModel
        {
            Name = district.Name,
            Slug = district.Slug,
            Monogram = TeskilatMonogram.From(district.Name),
        };
    }

    private async Task<TeskilatBoardDistrict?> FindDistrictAsync(string slug, CancellationToken cancellationToken)
    {
        var board = await tasks.GetBoardDistrictsAsync(cancellationToken);
        return board.Districts.FirstOrDefault(item =>
            string.Equals(item.Slug, slug, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<IActionResult?> ParentOnlyAsync(CancellationToken cancellationToken)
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

        return null;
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

    private async Task<TeskilatHomeViewModel> ChildDeskAsync(
        TeskilatAccount account,
        CancellationToken cancellationToken)
    {
        var dialog = await OwnDialogAsync(account, cancellationToken);
        IReadOnlyList<TeskilatBoardDialogModel> dialogs = [];
        if (dialog is not null)
        {
            dialog.Archive = [];
            dialog.ArchiveCount = 0;
            dialogs = [dialog];
        }

        var live = dialogs.FirstOrDefault()?.Live ?? [];
        var lead = live.FirstOrDefault();
        return new TeskilatHomeViewModel
        {
            Name = account.Name,
            Rank = RankName(account.Rank),
            CanManageAccounts = false,
            Monogram = TeskilatMonogram.From(account.Name),
            Slug = dialog?.Slug ?? string.Empty,
            Active = live.Count(task => !task.Suspended),
            Running = live.Count(task => !task.Suspended && task.Cable == "suruyor"),
            Given = live.Count(task => !task.Suspended && task.Cable != "suruyor"),
            Late = live.Count(task => task.Late),
            Hung = live.Count(task => task.Suspended),
            LatestTitle = lead?.Title ?? string.Empty,
            LatestState = lead is null ? string.Empty : lead.Suspended ? "Askıda" : lead.State,
            Cards = live.Select(task => new TeskilatChildTaskModel
            {
                Id = task.Id,
                Title = task.Title,
                State = task.Suspended ? "Askıda" : task.State,
                Due = task.Due,
                Late = task.Late,
                Suspended = task.Suspended,
            }).ToList(),
            Dialogs = dialogs,
        };
    }

    private async Task<TeskilatChildArchivePageModel> ChildArchiveAsync(
        TeskilatAccount account,
        CancellationToken cancellationToken)
    {
        var dialog = await OwnDialogAsync(account, cancellationToken);
        var papers = (dialog?.Archive ?? [])
            .Select(item => new TeskilatChildArchiveItemModel
            {
                Id = item.Id,
                Title = item.Title,
                Finished = DayOnly(item.Completed),
                MessageCount = item.Messages.Count,
            })
            .ToList();
        if (dialog is not null)
        {
            dialog.Live = [];
        }

        return new TeskilatChildArchivePageModel
        {
            Name = account.Name,
            Slug = dialog?.Slug ?? string.Empty,
            Monogram = TeskilatMonogram.From(account.Name),
            Papers = papers,
            Dialogs = dialog is null ? [] : [dialog],
        };
    }

    private async Task<TeskilatBoardDialogModel?> OwnDialogAsync(
        TeskilatAccount account,
        CancellationToken cancellationToken)
    {
        var board = await tasks.GetBoardDistrictsAsync(cancellationToken);
        var mine = board.Districts.FirstOrDefault(district => district.AccountId == account.Id);
        if (mine is null)
        {
            return null;
        }

        var data = await messages.DialogsForDistrictsAsync(
            account.Id,
            [(mine.Slug, account.Id)],
            cancellationToken);
        var shell = new TeskilatBoardDistrict(
            account.Name,
            mine.Slug,
            [],
            account.Id,
            PresidentName: mine.PresidentName);
        return MapDialog(shell, data.ToDictionary(item => item.Slug, StringComparer.OrdinalIgnoreCase));
    }

    private static string DayOnly(string stamp)
    {
        var space = stamp.IndexOf(' ');
        return space > 0 ? stamp[..space] : stamp;
    }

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
