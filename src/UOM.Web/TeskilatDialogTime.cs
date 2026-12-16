using System.Globalization;

namespace UOM.Web;

public static class TeskilatDialogTime
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    public static string Clock(DateTime utc) => Local(utc).ToString("HH:mm", Turkish);

    public static string Stamp(DateTime utc) => Local(utc).ToString("dd.MM.yyyy HH:mm", Turkish);

    public static string Day(DateTime utc) => Local(utc).ToString("dd.MM.yyyy", Turkish);

    public static string Day(DateOnly day) => day.ToString("dd.MM.yyyy", Turkish);

    public static DateOnly Today() => DateOnly.FromDateTime(Local(DateTime.UtcNow));

    // Son günün kendisi geç kalmış sayılmaz; ertesi İstanbul günü gecikir.
    public static bool Past(DateOnly? due) => due is DateOnly day && day < Today();

    public static string Iso(DateTime utc) =>
        new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToString("o", CultureInfo.InvariantCulture);

    private static DateTime Local(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone());

    private static TimeZoneInfo Zone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Turkey Standard Time");
        }
    }
}
