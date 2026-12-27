namespace WinRdpSessionHost;

internal static class Program
{
    public static int Main(string[] args)
    {
        CommandOptions options;
        try
        {
            options = CommandOptions.Parse(args);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"ERROR: {exception.Message}");
            Console.Error.WriteLine("Run with --help for usage.");
            return 2;
        }

        if (options.Command is "help" or "--help" or "-h")
        {
            Console.WriteLine(SessionHostManager.GetHelpText());
            return 0;
        }

        if (options.Command is "version" or "--version" or "-v")
        {
            Console.WriteLine(ProductInfo.Version);
            return 0;
        }

        var logger = new Logger(options.Verbose);
        try
        {
            var manager = new SessionHostManager(logger);
            return manager.Execute(options);
        }
        catch (Exception exception)
        {
            logger.Error(exception.Message);
            logger.WriteException(exception);
            return 1;
        }
    }
}
