using src.Interfaces;
using YoutubeExplode;
using YoutubeExplode.Videos;
using YoutubeExplode.Videos.Streams;

namespace src.Infra.Downloader;

public sealed class Downloader : IDownloader
{
    private readonly YoutubeClient _youtube = new();

    public async Task<DownloadResult> DownloadAsync(
        string url,
        MediaKind kind,
        string outputDirectory,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        progress?.Report(new DownloadProgress(1, "Buscando informações do vídeo"));

        var video = await _youtube.Videos.GetAsync(url, cancellationToken);
        var manifest = await _youtube.Videos.Streams.GetManifestAsync(video.Id, cancellationToken);

        Directory.CreateDirectory(outputDirectory);

        var baseName = MediaFileName.Sanitize($"{video.Author.ChannelTitle} - {video.Title}");
        var filePath = kind == MediaKind.Audio
            ? await DownloadAudioAsync(manifest, outputDirectory, baseName, progress, cancellationToken)
            : await DownloadVideoAsync(manifest, outputDirectory, baseName, progress, cancellationToken);

        var fileInfo = new FileInfo(filePath);

        progress?.Report(new DownloadProgress(100, "Concluído"));

        return new DownloadResult(
            filePath,
            video.Title,
            video.Author.ChannelTitle,
            $"https://i.ytimg.com/vi/{video.Id}/hqdefault.jpg",
            fileInfo.Length);
    }

    private async Task<string> DownloadAudioAsync(
        StreamManifest manifest,
        string outputDirectory,
        string baseName,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        // Prefere m4a (toca em qualquer navegador) e cai para webm/opus se necessário.
        var stream = SelectAudioStream(manifest);

        var filePath = MediaFileName.UniquePath(outputDirectory, baseName, AudioExtension(stream.Container));
        await DownloadStreamAsync(
            stream,
            filePath,
            new MappedProgress(progress, 2, 99, $"Baixando áudio ({AudioExtension(stream.Container)})"),
            cancellationToken);

        return filePath;
    }

    private async Task<string> DownloadVideoAsync(
        StreamManifest manifest,
        string outputDirectory,
        string baseName,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        // mp4 primeiro para garantir compatibilidade com navegadores e players comuns.
        var videoOnly = SelectVideoStream(manifest);
        var audioOnly = SelectAudioStream(manifest, videoOnly.Container);

        if (Ffmpeg.IsAvailable)
        {
            try
            {
                return await DownloadAndMergeAsync(
                    videoOnly,
                    audioOnly,
                    outputDirectory,
                    baseName,
                    progress,
                    cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Se o ffmpeg falhar, ainda tentamos o stream combinado abaixo.
                progress?.Report(new DownloadProgress(90, "ffmpeg falhou, usando stream combinado"));
            }
        }

        var muxed = SelectMuxedStream(manifest);

        var filePath = MediaFileName.UniquePath(outputDirectory, baseName, muxed.Container.Name);
        await DownloadStreamAsync(
            muxed,
            filePath,
            new MappedProgress(progress, 2, 99, $"Baixando vídeo ({muxed.Container.Name})"),
            cancellationToken);

        return filePath;
    }

    private async Task<string> DownloadAndMergeAsync(
        IVideoStreamInfo videoStream,
        IAudioStreamInfo audioStream,
        string outputDirectory,
        string baseName,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        var temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "baixarmusic",
            Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(temporaryDirectory);

        try
        {
            var videoPath = Path.Combine(temporaryDirectory, $"video.{videoStream.Container.Name}");
            var audioPath = Path.Combine(temporaryDirectory, $"audio.{AudioExtension(audioStream.Container)}");

            await DownloadStreamAsync(
                videoStream,
                videoPath,
                new MappedProgress(progress, 2, 65, "Baixando vídeo"),
                cancellationToken);

            await DownloadStreamAsync(
                audioStream,
                audioPath,
                new MappedProgress(progress, 66, 88, "Baixando áudio"),
                cancellationToken);

            var container = videoStream.Container == audioStream.Container
                ? videoStream.Container.Name
                : "mkv";

            var outputPath = MediaFileName.UniquePath(outputDirectory, baseName, container);

            progress?.Report(new DownloadProgress(90, "Juntando vídeo e áudio com ffmpeg"));

            try
            {
                await Ffmpeg.MergeAsync(videoPath, audioPath, outputPath, cancellationToken);
            }
            catch
            {
                // Não deixa um arquivo incompleto aparecer na biblioteca.
                try
                {
                    File.Delete(outputPath);
                }
                catch
                {
                    // Ignora falha ao limpar o parcial.
                }

                throw;
            }

            return outputPath;
        }
        finally
        {
            try
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }
            catch
            {
                // Arquivos temporários são limpos pelo sistema operacional se algo falhar.
            }
        }
    }

    private async Task DownloadStreamAsync(
        IStreamInfo stream,
        string filePath,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        await _youtube.Videos.Streams.DownloadAsync(stream, filePath, progress, cancellationToken);
    }

    private static IVideoStreamInfo SelectVideoStream(StreamManifest manifest)
    {
        var streams = manifest.GetVideoOnlyStreams().ToList();
        var best = streams
            .OrderByDescending(stream => stream.VideoResolution.Height)
            .ThenByDescending(stream => stream.Bitrate.BitsPerSecond)
            .FirstOrDefault()
            ?? throw new InvalidOperationException("Nenhum stream de vídeo disponível para este vídeo.");

        // Na mesma resolução, prefere mp4 por compatibilidade.
        return streams
            .Where(stream => stream.VideoResolution.Height == best.VideoResolution.Height)
            .OrderByDescending(stream => stream.Container == Container.Mp4)
            .ThenByDescending(stream => stream.Bitrate.BitsPerSecond)
            .First();
    }

    private static IAudioStreamInfo SelectAudioStream(StreamManifest manifest, Container? preferredContainer = null)
    {
        var streams = manifest.GetAudioOnlyStreams().ToList();

        return (preferredContainer is not null
                   ? streams
                       .Where(stream => stream.Container == preferredContainer)
                       .OrderByDescending(stream => stream.Bitrate.BitsPerSecond)
                       .FirstOrDefault()
                   : null)
               ?? streams
                   .Where(stream => stream.Container == Container.Mp4)
                   .OrderByDescending(stream => stream.Bitrate.BitsPerSecond)
                   .FirstOrDefault()
               ?? streams
                   .OrderByDescending(stream => stream.Bitrate.BitsPerSecond)
                   .FirstOrDefault()
               ?? throw new InvalidOperationException("Nenhum stream de áudio disponível para este vídeo.");
    }

    private static string AudioExtension(Container container)
    {
        // O container "mp4" de um stream só de áudio é, na prática, um arquivo .m4a.
        return container == Container.Mp4 ? "m4a" : container.Name;
    }

    private static MuxedStreamInfo SelectMuxedStream(StreamManifest manifest)
    {
        var streams = manifest.GetMuxedStreams().ToList();

        return streams
                   .Where(stream => stream.Container == Container.Mp4)
                   .OrderByDescending(stream => stream.Bitrate.BitsPerSecond)
                   .FirstOrDefault()
               ?? streams
                   .OrderByDescending(stream => stream.Bitrate.BitsPerSecond)
                   .FirstOrDefault()
               ?? throw new InvalidOperationException("Nenhum stream combinado disponível para este vídeo.");
    }

    private sealed class MappedProgress(
        IProgress<DownloadProgress>? inner,
        double from,
        double to,
        string stage) : IProgress<double>
    {
        public void Report(double value)
        {
            var percent = from + (to - from) * Math.Clamp(value, 0, 1);
            inner?.Report(new DownloadProgress(percent, stage));
        }
    }
}
