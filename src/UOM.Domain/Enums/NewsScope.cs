namespace UOM.Domain.Enums;

public enum NewsScope
{
    Province = 0,
    Campus = 1,
    District = 2,
}

/// <summary>Kapsamın sitede ve yönetimde görünen Türkçe adı.</summary>
public static class NewsScopeLabels
{
    public static string ToTurkish(this NewsScope scope) =>
        scope switch
        {
            NewsScope.Province => "İl",
            NewsScope.Campus => "Kampüs",
            NewsScope.District => "İlçe",
            _ => scope.ToString(),
        };
}
