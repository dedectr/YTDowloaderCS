using System.Text;
using System.Text.RegularExpressions;

namespace src.Infra.Downloader;

internal static partial class MediaFileName
{
    private static readonly HashSet<char> InvalidChars =
        Path.GetInvalidFileNameChars()
            .Concat(['<', '>', ':', '"', '/', '\\', '|', '?', '*'])
            .ToHashSet();

    public static string Sanitize(string name)
    {
        var builder = new StringBuilder(name.Length);

        foreach (var character in name)
        {
            if (character < 32 || InvalidChars.Contains(character))
                builder.Append(' ');
            else
                builder.Append(character);
        }

        var cleaned = WhitespaceRegex().Replace(builder.ToString(), " ").Trim().TrimEnd('.');
        if (cleaned.Length == 0)
            cleaned = "download";

        if (cleaned.Length > 120)
            cleaned = cleaned[..120].TrimEnd();

        return cleaned;
    }

    public static string UniquePath(string directory, string baseName, string extension)
    {
        var normalizedExtension = extension.Trim().TrimStart('.');
        if (normalizedExtension.Length == 0)
            normalizedExtension = "bin";

        var candidate = Path.Combine(directory, $"{baseName}.{normalizedExtension}");
        var counter = 1;

        while (File.Exists(candidate))
            candidate = Path.Combine(directory, $"{baseName} ({counter++}).{normalizedExtension}");

        return candidate;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
