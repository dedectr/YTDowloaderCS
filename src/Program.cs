using Spectre.Console;
using src.Cli;

namespace src;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        using var cancellation = new CancellationTokenSource();

        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
            AnsiConsole.MarkupLine("\n[yellow]Cancelando...[/]");
        };

        try
        {
            var options = CliOptions.Parse(args);

            if (options.ShowHelp)
            {
                CliOutput.PrintHelp();
                return 0;
            }

            return options.Command == "serve"
                ? await ServerCommand.RunAsync(options, cancellation.Token)
                : await DownloadCommand.RunAsync(options, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            AnsiConsole.MarkupLine("[yellow]Operação cancelada.[/]");
            return 130;
        }
        catch (ArgumentException exception)
        {
            AnsiConsole.MarkupLine($"[red]Argumento inválido:[/] {Markup.Escape(exception.Message)}");
            AnsiConsole.MarkupLine("[grey]Use [white]--help[/] para ver os comandos.[/]");
            return 2;
        }
        catch (Exception exception)
        {
            AnsiConsole.MarkupLine($"[red]Erro:[/] {Markup.Escape(exception.Message)}");
            return 1;
        }
    }
}
