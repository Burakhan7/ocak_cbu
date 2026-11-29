namespace UOM.Infrastructure.Features.Public;

internal static class FooterHref
{
    public const int IntroMax = 400;
    public const int AddressMax = 500;
    public const int PhoneMax = 40;
    public const int EmailMax = 200;
    public const int UrlMax = 500;
    public const int LabelMax = 120;

    public static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static bool TryAccept(string? value, out string? href, out string? error)
    {
        href = Clean(value);
        error = null;
        if (href is null)
        {
            return true;
        }

        if (href.Length > UrlMax || HasControl(href) || href.Any(char.IsWhiteSpace))
        {
            error = InvalidMessage;
            href = null;
            return false;
        }

        if (IsInternal(href) || IsHttp(href))
        {
            return true;
        }

        error = InvalidMessage;
        href = null;
        return false;
    }

    public static bool IsInternal(string href) =>
        href.StartsWith('/')
        && !href.StartsWith("//", StringComparison.Ordinal)
        && !href.Contains('\\', StringComparison.Ordinal)
        && !href.Contains("://", StringComparison.Ordinal);

    public static bool IsHttp(string href) =>
        Uri.TryCreate(href, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && !string.IsNullOrEmpty(uri.Host);

    public static string? PhoneHref(string? phone)
    {
        var cleaned = Clean(phone);
        if (cleaned is null)
        {
            return null;
        }

        var dial = new string(cleaned.Where(c => char.IsDigit(c) || c == '+').ToArray());
        if (dial.Count(char.IsDigit) < 7)
        {
            return null;
        }

        if (dial.Contains('+', StringComparison.Ordinal) && !dial.StartsWith('+'))
        {
            return null;
        }

        if (dial.Count(c => c == '+') > 1)
        {
            return null;
        }

        return "tel:" + dial;
    }

    public static string? EmailHref(string? email)
    {
        var cleaned = Clean(email);
        if (cleaned is null || !IsEmail(cleaned))
        {
            return null;
        }

        return "mailto:" + cleaned;
    }

    public static bool IsEmail(string value)
    {
        if (value.Length > EmailMax || value.Any(char.IsWhiteSpace))
        {
            return false;
        }

        var at = value.IndexOf('@');
        if (at <= 0 || at != value.LastIndexOf('@') || at == value.Length - 1)
        {
            return false;
        }

        var domain = value[(at + 1)..];
        return domain.Contains('.', StringComparison.Ordinal)
            && !domain.StartsWith('.')
            && !domain.EndsWith('.');
    }

    private static bool HasControl(string value) => value.Any(char.IsControl);

    private const string InvalidMessage =
        "Adres site içi bir yol (/haberler) veya http(s) bağlantısı olmalıdır.";
}
