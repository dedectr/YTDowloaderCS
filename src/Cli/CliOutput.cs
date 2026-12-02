using Spectre.Console;
using src.Interfaces;

namespace src.Cli;

internal static class CliOutput
{
    public static void PrintBanner()
    {
        AnsiConsole.Write(
            new FigletText("BaixarMusic")
                .LeftJustified()
                .Color(Color.MediumPurple1));

        AnsiConsole.MarkupLine("[grey]YouTube → áudio ou vídeo, direto no seu computador.[/]\n");
    }

    public static void PrintHelp()
    {
        PrintBanner();

        var table = new Table()
            .Border(TableBorder.Rounded)
            .BorderColor(Color.Grey)
            .Expand()
            .AddColumn(new TableColumn("[bold]Comando[/]").NoWrap())
            .AddColumn("[bold]O que faz[/]");

        table.AddRow(
            "[mediumpurple1]dotnet run --project src -- <url>[/]",
            "Baixa o áudio do vídeo (padrão).");
        table.AddRow(
            "[mediumpurple1]dotnet run --project src -- <url> --video[/]",
            "Baixa o vídeo na melhor qualidade.");
        table.AddRow(
            "[mediumpurple1]dotnet run --project src -- <url> --audio --out ./meus-audios[/]",
            "Escolhe a pasta de saída.");
        table.AddRow(
            "[mediumpurple1]dotnet run --project src -- serve[/]",
            "Sobe a API + painel em http://localhost:5080.");
        table.AddRow(
            "[mediumpurple1]python -m http.server 8000[/]",
            "Serve só o painel estático em /web/.");

        AnsiConsole.Write(table);
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[grey]Dica: instale o [white]ffmpeg[/] para vídeos com áudio na melhor qualidade.[/]");
    }

    public static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;

        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? $"{value:0} {units[unit]}"
            : $"{value:0.0} {units[unit]}";
    }
}

/// <summary>Reporta progresso de forma síncrona, sem postar no thread pool.</summary>
internal sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
{
    public void Report(T value) => handler(value);
}
