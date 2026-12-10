namespace UOM.Infrastructure.Identity;

public static class TeskilatAttachmentKind
{
    public const string Voice = "voice";

    public const string Media = "media";
}

public sealed record TeskilatAttachmentUpload(Stream Content, long Length, string? FileName, string Kind);

public sealed record TeskilatCheckedAttachment(string Extension, string ContentType);

public sealed class TeskilatAttachmentContent(Stream stream, string contentType, string downloadName, bool inline) : IDisposable
{
    public Stream Stream { get; } = stream;

    public string ContentType { get; } = contentType;

    public string DownloadName { get; } = downloadName;

    public bool Inline { get; } = inline;

    public void Dispose() => Stream.Dispose();
}

public static class TeskilatAttachmentInspector
{
    public static TeskilatCheckedAttachment? Inspect(ReadOnlySpan<byte> header, string kind)
    {
        if (kind is not (TeskilatAttachmentKind.Voice or TeskilatAttachmentKind.Media))
        {
            return null;
        }

        if (IsWebm(header))
        {
            return kind == TeskilatAttachmentKind.Voice
                ? new TeskilatCheckedAttachment(".webm", "audio/webm")
                : new TeskilatCheckedAttachment(".webm", "video/webm");
        }

        if (IsOgg(header))
        {
            return new TeskilatCheckedAttachment(".ogg", "audio/ogg");
        }

        if (IsWav(header))
        {
            return new TeskilatCheckedAttachment(".wav", "audio/wav");
        }

        if (IsMp3(header))
        {
            return new TeskilatCheckedAttachment(".mp3", "audio/mpeg");
        }

        if (IsMp4(header))
        {
            return kind == TeskilatAttachmentKind.Voice
                ? new TeskilatCheckedAttachment(".m4a", "audio/mp4")
                : new TeskilatCheckedAttachment(".mp4", "video/mp4");
        }

        if (kind == TeskilatAttachmentKind.Voice)
        {
            return null;
        }

        if (IsJpeg(header))
        {
            return new TeskilatCheckedAttachment(".jpg", "image/jpeg");
        }

        if (IsPng(header))
        {
            return new TeskilatCheckedAttachment(".png", "image/png");
        }

        if (IsGif(header))
        {
            return new TeskilatCheckedAttachment(".gif", "image/gif");
        }

        if (IsWebp(header))
        {
            return new TeskilatCheckedAttachment(".webp", "image/webp");
        }

        if (IsPdf(header))
        {
            return new TeskilatCheckedAttachment(".pdf", "application/pdf");
        }

        if (IsZip(header))
        {
            return new TeskilatCheckedAttachment(".zip", "application/zip");
        }

        return null;
    }

    public static bool IsImage(string contentType) =>
        contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);

    public static bool Inline(string contentType) =>
        contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
        || contentType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase)
        || contentType.StartsWith("video/", StringComparison.OrdinalIgnoreCase);

    public static string DisplayName(string? fileName, string kind)
    {
        if (kind == TeskilatAttachmentKind.Voice)
        {
            return "Ses kaydı";
        }

        var name = Path.GetFileName(fileName ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            return "Dosya";
        }

        var cleaned = new string(name.Where(ch => !char.IsControl(ch) && ch != '"' && ch != '\\' && ch != '/').ToArray());
        if (cleaned.Length == 0)
        {
            return "Dosya";
        }

        return cleaned.Length <= 180 ? cleaned : cleaned[..180];
    }

    public static bool OwnedPath(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return false;
        }

        var path = relativePath.Replace('\\', '/');
        return path.StartsWith("teskilat/", StringComparison.Ordinal)
            && !path.Contains("..", StringComparison.Ordinal);
    }

    private static bool IsWebm(ReadOnlySpan<byte> header) =>
        header.Length >= 4 && header[0] == 0x1A && header[1] == 0x45 && header[2] == 0xDF && header[3] == 0xA3;

    private static bool IsOgg(ReadOnlySpan<byte> header) =>
        header.Length >= 4 && header[0] == 0x4F && header[1] == 0x67 && header[2] == 0x67 && header[3] == 0x53;

    private static bool IsWav(ReadOnlySpan<byte> header) =>
        header.Length >= 12
        && header[0] == 0x52 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x46
        && header[8] == 0x57 && header[9] == 0x41 && header[10] == 0x56 && header[11] == 0x45;

    private static bool IsMp3(ReadOnlySpan<byte> header) =>
        header.Length >= 3 && header[0] == 0x49 && header[1] == 0x44 && header[2] == 0x33
        || header.Length >= 2 && header[0] == 0xFF && (header[1] & 0xE0) == 0xE0;

    private static bool IsMp4(ReadOnlySpan<byte> header) =>
        header.Length >= 8
        && header[4] == 0x66 && header[5] == 0x74 && header[6] == 0x79 && header[7] == 0x70;

    private static bool IsJpeg(ReadOnlySpan<byte> header) =>
        header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF;

    private static bool IsPng(ReadOnlySpan<byte> header) =>
        header.Length >= 8
        && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47
        && header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A;

    private static bool IsGif(ReadOnlySpan<byte> header) =>
        header.Length >= 6
        && header[0] == 0x47 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x38
        && (header[4] == 0x37 || header[4] == 0x39) && header[5] == 0x61;

    private static bool IsWebp(ReadOnlySpan<byte> header) =>
        header.Length >= 12
        && header[0] == 0x52 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x46
        && header[8] == 0x57 && header[9] == 0x45 && header[10] == 0x42 && header[11] == 0x50;

    private static bool IsPdf(ReadOnlySpan<byte> header) =>
        header.Length >= 4 && header[0] == 0x25 && header[1] == 0x50 && header[2] == 0x44 && header[3] == 0x46;

    private static bool IsZip(ReadOnlySpan<byte> header) =>
        header.Length >= 4 && header[0] == 0x50 && header[1] == 0x4B && header[2] == 0x03 && header[3] == 0x04;
}
