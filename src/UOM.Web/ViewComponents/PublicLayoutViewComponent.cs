using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using UOM.Application.Features.Public;
using UOM.Web.Models;

namespace UOM.Web.ViewComponents;

public sealed class PublicLayoutViewComponent : ViewComponent
{
    private readonly ISiteSettingsProvider _settings;
    private readonly IConfiguration _configuration;

    public PublicLayoutViewComponent(ISiteSettingsProvider settings, IConfiguration configuration)
    {
        _settings = settings;
        _configuration = configuration;
    }

    public async Task<IViewComponentResult> InvokeAsync()
    {
        var site = await _settings.GetAsync(HttpContext.RequestAborted);
        return View(new PublicLayoutModel
        {
            Site = site,
            SearchEnabled = _configuration.GetValue("Features:Search", true),
        });
    }
}