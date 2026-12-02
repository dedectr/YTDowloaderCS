using Spectre.Console;
using src.Infra.Downloader;
using src.Interfaces;

namespace src.Cli;

internal static class DownloadCommand
{
    public static async Task<int> RunAsync(CliOptions options, CancellationToken cancellationToken)
    {
        CliOutput.PrintBanner();

        var url = options.Url;
        if (string.IsNullOrWhiteSpace(url))
            url = AnsiConsole.Ask<string>("[grey]Cole a URL do YouTube:[/]");

        if (string.IsNullOrWhiteSpace(url))
        {
            AnsiConsole.MarkupLine("[red]Nenhuma URL informada.[/]");
            return 2;
        }

        var kind = options.Kind;
        if (options.Url is null && !options.KindSpecified)
        {
            kind = AnsiConsole.Prompt(
                new SelectionPrompt<MediaKind>()
                    .Title("[grey]O que você quer baixar?[/]")
                    .AddChoices(MediaKind.Audio, MediaKind.Video)
                    .UseConverter(choice => choice == MediaKind.Audio ? "Áudio" : "Vídeo"));
        }

        var outputDirectory = options.OutputDirectory is { Length: > 0 }
            ? Path.GetFullPath(options.OutputDirectory)
            : Path.Combine(ProjectPaths.Downloads, kind == MediaKind.Audio ? "audio" : "video");

        var downloader = new Downloader();
        DownloadResult result = null!;

        AnsiConsole.WriteLine();

        await AnsiConsole.Progress()
            .AutoClear(false)
            .Columns(
                new TaskDescriptionColumn(),
                new ProgressBarColumn(),
                new PercentageColumn(),
                new RemainingTimeColumn(),
                new SpinnerColumn())
            .StartAsync(async context =>
            {
                var task = context.AddTask("[mediumpurple1]Preparando[/]", maxValue: 100);

                var progress = new SyncProgress<DownloadProgress>(update =>
                {
                    task.Description = $"[mediumpurple1]{Markup.Escape(update.Stage)}[/]";
                    task.Value = Math.Clamp(update.Percent, 0, 100);
                });

                result = await downloader.DownloadAsync(
                    url!,
                    kind,
                    outputDirectory,
                    progress,
                    cancellationToken);

                task.Value = 100;
                task.Description = "[green]Concluído[/]";
            });

        AnsiConsole.WriteLine();

        var panel = new Panel(
                new Markup(
                    $"[bold white]{Markup.Escape(result.Title)}[/]\n" +
                    $"[grey]{Markup.Escape(result.Author)}[/]\n\n" +
                    $"[mediumpurple1]{Markup.Escape(result.FilePath)}[/]\n" +
                    $"[grey]{CliOutput.FormatBytes(result.SizeBytes)}[/]"))
            .Header("[green]Download concluído[/]")
            .Border(BoxBorder.Rounded)
            .BorderColor(Color.Green);

        AnsiConsole.Write(panel);
        return 0;
    }
}
