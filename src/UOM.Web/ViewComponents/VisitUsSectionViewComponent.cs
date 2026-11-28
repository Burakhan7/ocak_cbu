using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using UOM.Application.Features.Public;
using UOM.Web.Configuration;
using UOM.Web.Maps;
using UOM.Web.Models;

namespace UOM.Web.ViewComponents;

public sealed class VisitUsSectionViewComponent(
    ISiteSettingsProvider settings,
    IPublicOrganizationService organization,
    IOptions<GoogleMapsOptions> maps) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var site = await settings.GetAsync(HttpContext.RequestAborted);
        var records = await organization.GetDistrictExplorerAsync(HttpContext.RequestAborted);
        var entries = new List<DistrictExplorerEntry>();
        foreach (var district in records)
        {
            var name = district.Name.Trim();
            var shape = ManisaDistrictShapes.Find(district.Slug, name);
            if (shape is null || name.Length == 0)
            {
                continue;
            }

            // Pasif ilçe teşkilat sayfasında da gizlenir. Kartta yalnızca ilçe adı kalır.
            string? president = null;
            string? address = null;
            string? phone = null;
            double? latitude = null;
            double? longitude = null;
            if (district.IsActive)
            {
                president = BlankToNull(district.PresidentName);
                address = BlankToNull(district.Address);
                phone = BlankToNull(district.Phone);
                if (district.Latitude is double lat
                    && district.Longitude is double lng
                    && MapViewportMath.IsUsable(lat, lng))
                {
                    latitude = lat;
                    longitude = lng;
                }
            }

            entries.Add(new DistrictExplorerEntry(name, district.Slug, president, address, phone, latitude, longitude, shape));
        }

        entries.Sort(static (left, right) => right.Shape.Area.CompareTo(left.Shape.Area));
        var key = maps.Value.ApiKey?.Trim();
        if (string.IsNullOrEmpty(key))
        {
            key = null;
        }

        return View(new VisitUsSectionModel(site, entries, key));
    }

    private static string? BlankToNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
