using UOM.Application.Features.Public.Models;
using UOM.Web.Maps;

namespace UOM.Web.Models;

public sealed record VisitUsSectionModel(
    SiteSettingsDto Site,
    IReadOnlyList<DistrictExplorerEntry> Districts,
    string? MapsApiKey);

public sealed record DistrictExplorerEntry(
    string Name,
    string Slug,
    string? PresidentName,
    string? Address,
    string? Phone,
    double? Latitude,
    double? Longitude,
    ManisaDistrictShape Shape);
