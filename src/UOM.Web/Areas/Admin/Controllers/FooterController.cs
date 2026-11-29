using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UOM.Application.Authorization;
using UOM.Domain.Entities;
using UOM.Infrastructure.Features.Admin;
using UOM.Web.Areas.Admin;
using UOM.Web.Areas.Admin.Models;
using UOM.Web.Filters;

namespace UOM.Web.Areas.Admin.Controllers;

[Area(AdminArea.Name)]
[Authorize(Policy = PolicyNames.CanManageSiteSettings)]
[ServiceFilter(typeof(AdminSecurityFilter))]
[Route("yonetim/footer")]
public sealed class FooterController(FooterAdminService footer) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await LoadPageAsync(cancellationToken));

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(
        [Bind(Prefix = "Content")] FooterContent content,
        CancellationToken cancellationToken)
    {
        var result = await footer.SaveContentAsync(content, cancellationToken);
        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, result.Error ?? "Kayıt başarısız.");
            return View(new FooterAdminPageModel
            {
                Content = content,
                Links = await footer.ListLinksAsync(cancellationToken),
            });
        }

        TempData["Success"] = "Footer kaydedildi.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("baglanti/yeni")]
    public async Task<IActionResult> CreateLink(CancellationToken cancellationToken) =>
        View("EditLink", new FooterLink { SortOrder = await footer.NextSortOrderAsync(cancellationToken) });

    [HttpGet("baglanti/{id:int}/duzenle")]
    public async Task<IActionResult> EditLink(int id, CancellationToken cancellationToken)
    {
        var row = await footer.GetLinkAsync(id, cancellationToken);
        return row is null ? NotFound() : View(row);
    }

    [HttpPost("baglanti/kaydet")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveLink(
        FooterLink model,
        CancellationToken cancellationToken)
    {
        var result = await footer.SaveLinkAsync(model, cancellationToken);
        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, result.Error ?? "Kayıt başarısız.");
            return View("EditLink", model);
        }

        TempData["Success"] = "Bağlantı kaydedildi.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("baglanti/{id:int}/sil")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var result = await footer.DeleteLinkAsync(id, cancellationToken);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Succeeded ? "Bağlantı silindi." : result.Error;
        return RedirectToAction(nameof(Index));
    }

    private async Task<FooterAdminPageModel> LoadPageAsync(CancellationToken cancellationToken) =>
        new()
        {
            Content = await footer.GetContentAsync(cancellationToken),
            Links = await footer.ListLinksAsync(cancellationToken),
        };
}
