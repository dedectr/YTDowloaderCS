using System.Diagnostics;

namespace src.Infra.Downloader;

internal static class Ffmpeg
{
    private static readonly Lazy<bool> AvailableLazy = new(CheckAvailability);

    public static bool IsAvailable => AvailableLazy.Value;

    public static async Task MergeAsync(
        string videoPath,
        string audioPath,
        string outputPath,
        CancellationToken cancellationToken)
    {
        var arguments = new List<string>
        {
            "-y",
            "-loglevel", "error",
            "-i", videoPath,
            "-i", audioPath,
            "-map", "0:v:0",
            "-map", "1:a:0",
            "-c", "copy"
        };

        if (outputPath.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
            arguments.AddRange(["-movflags", "+faststart"]);

        arguments.Add(outputPath);

        var startInfo = new ProcessStartInfo
        {
            FileName = "ffmpeg",
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Não foi possível iniciar o ffmpeg.");

        var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        var error = await errorTask;

        if (process.ExitCode != 0)
            throw new InvalidOperationException($"O ffmpeg falhou ao juntar os arquivos: {error.Trim()}");
    }

    private static bool CheckAvailability()
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "ffmpeg",
                ArgumentList = { "-version" },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(startInfo);
            if (process is null)
                return false;

            return process.WaitForExit(3000) && process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
