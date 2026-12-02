using src.Interfaces;

namespace src.Cli;

public sealed record CliOptions
{
    public string Command { get; init; } = "download";
    public string? Url { get; init; }
    public MediaKind Kind { get; init; } = MediaKind.Audio;
    public bool KindSpecified { get; init; }
    public string? OutputDirectory { get; init; }
    public int Port { get; init; } = 5080;
    public bool OpenBrowser { get; init; }
    public bool ShowHelp { get; init; }

    public static CliOptions Parse(string[] args)
    {
        var command = "download";
        string? url = null;
        var kind = MediaKind.Audio;
        var kindSpecified = false;
        string? outputDirectory = null;
        var port = 5080;
        var openBrowser = false;
        var showHelp = false;

        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];

            switch (argument)
            {
                case "-h":
                case "--help":
                    showHelp = true;
                    break;

                case "-a":
                case "--audio":
                    SetKind(MediaKind.Audio);
                    break;

                case "-v":
                case "--video":
                    SetKind(MediaKind.Video);
                    break;

                case "-o":
                case "--out":
                    outputDirectory = ReadValue(args, ref index, argument);
                    break;

                case "-p":
                case "--port":
                    var portValue = ReadValue(args, ref index, argument);
                    if (!int.TryParse(portValue, out port) || port is < 1 or > 65535)
                        throw new ArgumentException($"Porta inválida: {portValue}");
                    break;

                case "--open":
                    openBrowser = true;
                    break;

                case "serve":
                    if (url is not null)
                        throw new ArgumentException("O comando 'serve' não aceita uma URL.");
                    command = "serve";
                    break;

                default:
                    if (argument.StartsWith('-'))
                        throw new ArgumentException($"Opção desconhecida: {argument}");

                    if (url is not null)
                        throw new ArgumentException($"URL duplicada: {argument}");

                    url = argument;
                    break;
            }
        }

        if (command == "serve" && outputDirectory is not null)
            throw new ArgumentException("A opção --out só vale para downloads.");

        if (command == "serve" && url is not null)
            throw new ArgumentException("O comando 'serve' não aceita uma URL.");

        return new CliOptions
        {
            Command = command,
            Url = url,
            Kind = kind,
            KindSpecified = kindSpecified,
            OutputDirectory = outputDirectory,
            Port = port,
            OpenBrowser = openBrowser,
            ShowHelp = showHelp
        };

        void SetKind(MediaKind newKind)
        {
            if (kindSpecified && kind != newKind)
                throw new ArgumentException("Escolha apenas um formato: --audio ou --video.");

            kind = newKind;
            kindSpecified = true;
        }
    }

    private static string ReadValue(string[] args, ref int index, string option)
    {
        if (index + 1 >= args.Length)
            throw new ArgumentException($"A opção {option} precisa de um valor.");

        return args[++index];
    }
}

internal static class ProjectPaths
{
    public static string Root { get; } = FindRoot();
    public static string Downloads => Path.Combine(Root, "downloads");
    public static string Web => Path.Combine(Root, "web");

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "src", "src.csproj")) ||
                Directory.Exists(Path.Combine(directory.FullName, ".git")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        return Directory.GetCurrentDirectory();
    }
}
