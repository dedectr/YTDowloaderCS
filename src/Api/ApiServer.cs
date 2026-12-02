using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using src.Infra.Downloader;
using src.Interfaces;

namespace src.Api;

public sealed record DownloadRequest(string Url, string? Kind);

public sealed record JobState(
    string Id,
    string Url,
    string Kind,
    string Status,
    double Progress,
    string Stage,
    string? Title,
    string? Author,
    string? ThumbnailUrl,
    string? FileName,
    string? FileUrl,
    long? SizeBytes,
    string? Error,
    DateTime CreatedAt,
    DateTime? StartedAt,
    DateTime? FinishedAt);

public sealed record LibraryItem(
    string Name,
    string Kind,
    string Url,
    long SizeBytes,
    DateTime ModifiedAt);

public sealed class ApiServer
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    // O .mp4 aparece na pasta de áudio em downloads antigos (stream m4a).
    private static readonly string[] AudioExtensions = [".mp3", ".m4a", ".mp4", ".aac", ".opus", ".ogg", ".wav", ".flac"];
    private static readonly string[] VideoExtensions = [".mp4", ".mkv", ".mov"];

    private readonly string _webRoot;
    private readonly string _downloadsRoot;
    private readonly int _port;
    private readonly Downloader _downloader = new();
    private readonly ConcurrentDictionary<string, JobState> _jobs = new();

    public ApiServer(string root, int port)
    {
        _webRoot = Path.Combine(root, "web");
        _downloadsRoot = Path.Combine(root, "downloads");
        _port = port;
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var listener = new HttpListener();
        listener.Prefixes.Add($"http://localhost:{_port}/");
        listener.Prefixes.Add($"http://127.0.0.1:{_port}/");
        listener.Start();

        using var registration = cancellationToken.Register(() =>
        {
            try
            {
                listener.Stop();
            }
            catch
            {
                // Listener já encerrado.
            }
        });

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                HttpListenerContext context;

                try
                {
                    context = await listener.GetContextAsync();
                }
                catch (Exception) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (HttpListenerException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                _ = Task.Run(() => HandleAsync(context, cancellationToken), CancellationToken.None);
            }
        }
        finally
        {
            listener.Close();
        }
    }

    private async Task HandleAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        var request = context.Request;
        var response = context.Response;

        AddCorsHeaders(response);

        try
        {
            if (request.HttpMethod.Equals("OPTIONS", StringComparison.OrdinalIgnoreCase))
            {
                response.StatusCode = 204;
                response.Close();
                return;
            }

            var path = request.Url?.AbsolutePath.TrimEnd('/') ?? string.Empty;
            if (path.Length == 0)
                path = "/";

            if (request.HttpMethod == "GET" && path == "/api/health")
            {
                await WriteJsonAsync(response, new
                {
                    name = "BaixarMusic",
                    version = "1.0.0",
                    ffmpeg = Ffmpeg.IsAvailable,
                    downloads = _downloadsRoot
                });
                return;
            }

            if (request.HttpMethod == "POST" && path == "/api/download")
            {
                await HandleDownloadAsync(request, response, cancellationToken);
                return;
            }

            if (request.HttpMethod == "GET" && path == "/api/jobs")
            {
                await WriteJsonAsync(response, _jobs.Values
                    .OrderByDescending(job => job.CreatedAt)
                    .Take(100)
                    .ToList());
                return;
            }

            if (request.HttpMethod == "GET" && path.StartsWith("/api/jobs/", StringComparison.Ordinal))
            {
                var id = path["/api/jobs/".Length..];
                if (_jobs.TryGetValue(id, out var job))
                    await WriteJsonAsync(response, job);
                else
                    await WriteErrorAsync(response, 404, "Download não encontrado.");
                return;
            }

            if (request.HttpMethod == "GET" && path == "/api/library")
            {
                await WriteJsonAsync(response, BuildLibrary());
                return;
            }

            if (request.HttpMethod == "GET" && path.StartsWith("/media/", StringComparison.Ordinal))
            {
                await ServeMediaAsync(request, response, path, cancellationToken);
                return;
            }

            if (request.HttpMethod is "GET" or "HEAD")
            {
                if (path == "/web" || path.StartsWith("/web/", StringComparison.Ordinal))
                    path = path["/web".Length..];

                if (path.Length == 0)
                    path = "/";

                await ServeStaticAsync(request, response, path, cancellationToken);
                return;
            }

            await WriteErrorAsync(response, 405, "Método não permitido.");
        }
        catch (OperationCanceledException)
        {
            response.Abort();
        }
        catch (Exception exception)
        {
            try
            {
                await WriteErrorAsync(response, 500, exception.Message);
            }
            catch
            {
                response.Abort();
            }
        }
    }

    private async Task HandleDownloadAsync(
        HttpListenerRequest request,
        HttpListenerResponse response,
        CancellationToken cancellationToken)
    {
        DownloadRequest? payload;

        try
        {
            using var reader = new StreamReader(request.InputStream, request.ContentEncoding ?? Encoding.UTF8);
            var body = await reader.ReadToEndAsync(cancellationToken);
            payload = JsonSerializer.Deserialize<DownloadRequest>(body, JsonOptions);
        }
        catch (JsonException)
        {
            await WriteErrorAsync(response, 400, "JSON inválido.");
            return;
        }

        if (payload is null || string.IsNullOrWhiteSpace(payload.Url))
        {
            await WriteErrorAsync(response, 400, "Informe a URL do vídeo.");
            return;
        }

        var url = payload.Url.Trim();

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsYouTubeHost(uri))
        {
            await WriteErrorAsync(response, 400, "A URL precisa ser do YouTube.");
            return;
        }

        if (!TryParseKind(payload.Kind, out var kind))
        {
            await WriteErrorAsync(response, 400, "Formato inválido. Use 'audio' ou 'video'.");
            return;
        }

        var id = Guid.NewGuid().ToString("N")[..10];
        var job = new JobState(
            id,
            url,
            kind == MediaKind.Audio ? "audio" : "video",
            "queued",
            0,
            "Na fila",
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            DateTime.UtcNow,
            null,
            null);

        _jobs[id] = job;
        _ = Task.Run(() => RunJobAsync(job, cancellationToken), CancellationToken.None);

        response.StatusCode = 202;
        await WriteJsonAsync(response, job, 202);
    }

    private async Task RunJobAsync(JobState initial, CancellationToken cancellationToken)
    {
        Update(initial.Id, job => job with
        {
            Status = "downloading",
            Stage = "Buscando informações do vídeo",
            StartedAt = DateTime.UtcNow
        });

        var progress = new SyncProgress<DownloadProgress>(update =>
        {
            Update(initial.Id, job => job.Status == "downloading"
                ? job with
                {
                    Progress = Math.Round(Math.Clamp(update.Percent, 0, 100), 1),
                    Stage = update.Stage
                }
                : job);
        });

        try
        {
            var kind = initial.Kind == "audio" ? MediaKind.Audio : MediaKind.Video;
            var outputDirectory = Path.Combine(_downloadsRoot, initial.Kind);

            var result = await _downloader.DownloadAsync(
                initial.Url,
                kind,
                outputDirectory,
                progress,
                cancellationToken);

            var fileName = Path.GetFileName(result.FilePath);
            var fileUrl = $"/media/{initial.Kind}/{Uri.EscapeDataString(fileName)}";

            Update(initial.Id, job => job with
            {
                Status = "completed",
                Progress = 100,
                Stage = "Concluído",
                Title = result.Title,
                Author = result.Author,
                ThumbnailUrl = result.ThumbnailUrl,
                FileName = fileName,
                FileUrl = fileUrl,
                SizeBytes = result.SizeBytes,
                FinishedAt = DateTime.UtcNow
            });
        }
        catch (OperationCanceledException)
        {
            Update(initial.Id, job => job with
            {
                Status = "failed",
                Stage = "Cancelado",
                Error = "Download cancelado.",
                FinishedAt = DateTime.UtcNow
            });
        }
        catch (Exception exception)
        {
            Update(initial.Id, job => job with
            {
                Status = "failed",
                Stage = "Falhou",
                Error = exception.Message,
                FinishedAt = DateTime.UtcNow
            });
        }
    }

    private void Update(string id, Func<JobState, JobState> update)
    {
        while (true)
        {
            if (!_jobs.TryGetValue(id, out var current))
                return;

            if (_jobs.TryUpdate(id, update(current), current))
                return;
        }
    }

    private List<LibraryItem> BuildLibrary()
    {
        var items = new List<LibraryItem>();

        foreach (var kind in new[] { "audio", "video" })
        {
            var directory = Path.Combine(_downloadsRoot, kind);
            if (!Directory.Exists(directory))
                continue;

            foreach (var file in Directory.EnumerateFiles(directory))
            {
                var extension = Path.GetExtension(file).ToLowerInvariant();
                var allowed = kind == "audio"
                    ? AudioExtensions.Contains(extension) || extension == ".webm"
                    : VideoExtensions.Contains(extension) || extension == ".webm";

                if (!allowed)
                    continue;

                var info = new FileInfo(file);
                items.Add(new LibraryItem(
                    info.Name,
                    kind,
                    $"/media/{kind}/{Uri.EscapeDataString(info.Name)}",
                    info.Length,
                    info.LastWriteTimeUtc));
            }
        }

        return items
            .OrderByDescending(item => item.ModifiedAt)
            .ToList();
    }

    private async Task ServeMediaAsync(
        HttpListenerRequest request,
        HttpListenerResponse response,
        string path,
        CancellationToken cancellationToken)
    {
        var relative = path["/media/".Length..];
        var parts = relative.Split('/', 2);

        if (parts.Length != 2 || parts[0] is not ("audio" or "video"))
        {
            await WriteErrorAsync(response, 404, "Arquivo não encontrado.");
            return;
        }

        var directory = Path.GetFullPath(Path.Combine(_downloadsRoot, parts[0]));
        var fileName = Uri.UnescapeDataString(parts[1]);
        var fullPath = Path.GetFullPath(Path.Combine(directory, fileName));

        if (!fullPath.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            !File.Exists(fullPath))
        {
            await WriteErrorAsync(response, 404, "Arquivo não encontrado.");
            return;
        }

        var info = new FileInfo(fullPath);
        var isAudioFile = parts[0] == "audio";
        var start = 0L;
        var end = info.Length - 1;
        var partial = false;

        var rangeHeader = request.Headers["Range"];
        if (!string.IsNullOrWhiteSpace(rangeHeader) &&
            rangeHeader.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
        {
            var spec = rangeHeader["bytes=".Length..].Split(',')[0];
            var bounds = spec.Split('-', 2);

            if (long.TryParse(bounds[0], out var parsedStart))
                start = parsedStart;

            if (bounds.Length > 1 && long.TryParse(bounds[1], out var parsedEnd))
                end = parsedEnd;

            start = Math.Max(0, start);
            end = Math.Min(info.Length - 1, end);

            if (start > end)
            {
                response.StatusCode = 416;
                response.AddHeader("Content-Range", $"bytes */{info.Length}");
                response.Close();
                return;
            }

            partial = true;
        }

        var length = end - start + 1;

        response.StatusCode = partial ? 206 : 200;
        response.ContentType = ContentTypeFor(fullPath, isAudioFile);
        response.ContentLength64 = length;
        response.AddHeader("Accept-Ranges", "bytes");

        if (partial)
            response.AddHeader("Content-Range", $"bytes {start}-{end}/{info.Length}");

        if (request.HttpMethod == "HEAD")
        {
            response.Close();
            return;
        }

        await using var stream = new FileStream(
            fullPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 64 * 1024,
            useAsync: true);

        stream.Seek(start, SeekOrigin.Begin);

        var buffer = new byte[64 * 1024];
        var remaining = length;

        while (remaining > 0)
        {
            var read = await stream.ReadAsync(
                buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)),
                cancellationToken);

            if (read == 0)
                break;

            await response.OutputStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            remaining -= read;
        }

        response.Close();
    }

    private async Task ServeStaticAsync(
        HttpListenerRequest request,
        HttpListenerResponse response,
        string path,
        CancellationToken cancellationToken)
    {
        var relative = Uri.UnescapeDataString(path).TrimStart('/');
        if (relative.Length == 0 || relative.EndsWith('/'))
            relative = Path.Combine(relative, "index.html");

        var webRoot = Path.GetFullPath(_webRoot);
        var fullPath = Path.GetFullPath(Path.Combine(webRoot, relative));

        if (!fullPath.StartsWith(webRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            !File.Exists(fullPath))
        {
            await WriteErrorAsync(response, 404, "Página não encontrada.");
            return;
        }

        var info = new FileInfo(fullPath);

        response.StatusCode = 200;
        response.ContentType = ContentTypeFor(fullPath);
        response.ContentLength64 = info.Length;

        if (request.HttpMethod == "HEAD")
        {
            response.Close();
            return;
        }

        await using var stream = new FileStream(
            fullPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 64 * 1024,
            useAsync: true);

        await stream.CopyToAsync(response.OutputStream, cancellationToken);
        response.Close();
    }

    private static void AddCorsHeaders(HttpListenerResponse response)
    {
        response.AddHeader("Access-Control-Allow-Origin", "*");
        response.AddHeader("Access-Control-Allow-Methods", "GET, POST, OPTIONS");
        response.AddHeader("Access-Control-Allow-Headers", "Content-Type");
        response.AddHeader("Cache-Control", "no-store");
    }

    private static async Task WriteJsonAsync(
        HttpListenerResponse response,
        object value,
        int statusCode = 200)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, value.GetType(), JsonOptions);

        response.StatusCode = statusCode;
        response.ContentType = "application/json; charset=utf-8";
        response.ContentLength64 = bytes.Length;

        await response.OutputStream.WriteAsync(bytes);
        response.Close();
    }

    private static async Task WriteErrorAsync(
        HttpListenerResponse response,
        int statusCode,
        string message)
    {
        await WriteJsonAsync(response, new { error = message }, statusCode);
    }

    private static bool IsYouTubeHost(Uri uri)
    {
        var host = uri.Host.ToLowerInvariant();

        return host is "youtu.be" or "youtube.com" or "youtube-nocookie.com" ||
               host.EndsWith(".youtube.com", StringComparison.Ordinal) ||
               host.EndsWith(".youtube-nocookie.com", StringComparison.Ordinal);
    }

    private static bool TryParseKind(string? value, out MediaKind kind)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "audio":
                kind = MediaKind.Audio;
                return true;
            case "video":
                kind = MediaKind.Video;
                return true;
            default:
                kind = MediaKind.Audio;
                return false;
        }
    }

    private static string ContentTypeFor(string path, bool audioFile = false)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();

        if (audioFile && extension == ".mp4")
            return "audio/mp4";

        if (audioFile && extension == ".webm")
            return "audio/webm";

        return extension switch
        {
            ".html" => "text/html; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".js" => "text/javascript; charset=utf-8",
            ".json" => "application/json; charset=utf-8",
            ".svg" => "image/svg+xml",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".ico" => "image/x-icon",
            ".mp3" => "audio/mpeg",
            ".m4a" => "audio/mp4",
            ".aac" => "audio/aac",
            ".opus" => "audio/ogg",
            ".ogg" => "audio/ogg",
            ".wav" => "audio/wav",
            ".flac" => "audio/flac",
            ".webm" => "video/webm",
            ".mp4" => "video/mp4",
            ".mkv" => "video/x-matroska",
            ".mov" => "video/quicktime",
            _ => "application/octet-stream"
        };
    }

    private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
