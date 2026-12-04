using System.Globalization;

namespace UOM.Web;

public static class TeskilatMonogram
{
    public static string From(string? name)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return string.Empty;
        }

        var info = new StringInfo(trimmed);
        var count = Math.Min(2, info.LengthInTextElements);
        return info.SubstringByTextElements(0, count).ToUpper(CultureInfo.GetCultureInfo("tr-TR"));
    }
}
