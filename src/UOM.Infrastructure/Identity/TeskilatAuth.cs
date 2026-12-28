namespace UOM.Infrastructure.Identity;

public static class TeskilatAuth
{
    public const string Scheme = "Teskilat";

    public const string CookieName = ".UOM.Teskilat";

    public const string RankClaim = "teskilat_rank";

    public const string LoginPath = "/teskilat-alani/giris";

    public const string HomePath = "/teskilat-alani";

    /// <summary>
    /// HttpContext.Items anahtarı: giriş JSON ile yapılıyor (giriş sayfasındaki kurt animasyonu).
    /// Varsa çerez işleyicisi girişten sonra ?ReturnUrl= adresine kendiliğinden yönlendirmez; yanıt JSON kalır.
    /// </summary>
    public const string JsonLoginItem = "teskilat-json-login";
}
