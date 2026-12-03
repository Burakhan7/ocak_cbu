using System.Globalization;

namespace UOM.Domain.Constants;

public static class TeskilatAccounts
{
    public const string ParentPasswordEnvironmentVariable = "TESKILAT_PARENT_PASSWORD";

    public const string ParentName = "Manisa Yunusemre Merkez Teşkilatı";

    public const string ParentDistrictSlug = "yunusemre";

    public static string NormalizeName(string name) =>
        name.Trim().ToUpper(CultureInfo.GetCultureInfo("tr-TR"));
}
