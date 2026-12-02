namespace src.Interfaces;

public enum MediaKind
{
    Audio,
    Video
}

/// <summary>Progresso de um download. <see cref="Percent"/> vai de 0 a 100.</summary>
public readonly record struct DownloadProgress(double Percent, string Stage);

public sealed record DownloadResult(
    string FilePath,
    string Title,
    string Author,
    string? ThumbnailUrl,
    long SizeBytes);

public interface IDownloader
{
    Task<DownloadResult> DownloadAsync(
        string url,
        MediaKind kind,
        string outputDirectory,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
