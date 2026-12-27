namespace WinRdpSessionHost;

internal sealed class CommandOptions
{
    public string Command { get; private set; } = "help";
    public bool DryRun { get; private set; }
    public bool Json { get; private set; }
    public bool Verbose { get; private set; }
    public bool IfNeeded { get; private set; }
    public bool Silent { get; private set; }
    public string? TaskAction { get; private set; }

    public static CommandOptions Parse(string[] args)
    {
        var options = new CommandOptions();
        if (args.Length == 0)
        {
            return options;
        }

        options.Command = args[0].ToLowerInvariant();
        for (var index = 1; index < args.Length; index++)
        {
            switch (args[index].ToLowerInvariant())
            {
                case "--dry-run":
                    options.DryRun = true;
                    break;
                case "--json":
                    options.Json = true;
                    break;
                case "--verbose":
                    options.Verbose = true;
                    break;
                case "--if-needed":
                    options.IfNeeded = true;
                    break;
                case "--silent":
                    options.Silent = true;
                    break;
                default:
                    if (options.Command == "task" && options.TaskAction is null)
                    {
                        options.TaskAction = args[index].ToLowerInvariant();
                        break;
                    }

                    throw new ArgumentException($"Unknown option: {args[index]}");
            }
        }

        return options;
    }
}
