using System.Diagnostics;
using Spectre.Console;
using src.Api;

namespace src.Cli;

internal static class ServerCommand
{
    public static async Task<int> RunAsync(CliOptions options, CancellationToken cancellationToken)
    {
        CliOutput.PrintBanner();

        var server = new ApiServer(ProjectPaths.Root, options.Port);
        var address = $"http://localhost:{options.Port}";

        var panel = new Panel(
                new Markup(
                    $"Painel: [link={address}/]{address}/[/]\n" +
                    $"API:    [link={address}/api/health]{address}/api/health[/]\n\n" +
                    "[grey]O painel também funciona com [white]python -m http.server[/] na raiz do projeto.[/]\n" +
                    "[grey]Pressione [white]Ctrl+C[/] para encerrar.[/]"))
            .Header("[mediumpurple1]BaixarMusic no ar[/]")
            .Border(BoxBorder.Rounded)
            .BorderColor(Color.MediumPurple1);

        AnsiConsole.Write(panel);

        if (options.OpenBrowser)
            TryOpenBrowser($"{address}/");

        await server.RunAsync(cancellationToken);
        return 0;
    }

    private static void TryOpenBrowser(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch
        {
            // Sem ambiente gráfico: o usuário abre o link manualmente.
        }
    }
}
