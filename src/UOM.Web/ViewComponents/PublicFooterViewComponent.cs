using Microsoft.AspNetCore.Mvc;
using UOM.Application.Features.Public;

namespace UOM.Web.ViewComponents;

public sealed class PublicFooterViewComponent : ViewComponent
{
    private readonly IPublicFooterService _footer;

    public PublicFooterViewComponent(IPublicFooterService footer) => _footer = footer;

    public async Task<IViewComponentResult> InvokeAsync()
    {
        var footer = await _footer.GetAsync(HttpContext.RequestAborted);
        return View(footer);
    }
}
