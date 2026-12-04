using UOM.Domain.Enums;

namespace UOM.Web;

public static class TeskilatTaskProgressText
{
    public static string Label(TeskilatTaskProgress progress) => progress switch
    {
        TeskilatTaskProgress.Suruyor => "Sürüyor",
        TeskilatTaskProgress.Bitti => "Bitti",
        _ => "Verildi",
    };

    public static string Cable(TeskilatTaskProgress progress) => progress switch
    {
        TeskilatTaskProgress.Suruyor => "suruyor",
        TeskilatTaskProgress.Bitti => "bitti",
        _ => "verildi",
    };
}
