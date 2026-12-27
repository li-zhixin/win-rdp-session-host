using System.Text;

namespace WinRdpSessionHost;

internal sealed class Logger
{
    private readonly bool _verbose;
    private readonly object _sync = new();
    private string? _logPath;

    public Logger(bool verbose)
    {
        _verbose = verbose;
    }

    public string? LogPath => _logPath;

    public void AttachFile(string path)
    {
        _logPath = path;
    }

    public void Info(string message)
    {
        Write("INFO", message, Console.Out);
    }

    public void Success(string message)
    {
        Write("OK", message, Console.Out);
    }

    public void Warn(string message)
    {
        Write("WARN", message, Console.Error);
    }

    public void Error(string message)
    {
        Write("ERROR", message, Console.Error);
    }

    public void Debug(string message)
    {
        if (_verbose)
        {
            Write("DEBUG", message, Console.Out);
        }
    }

    public void WriteException(Exception exception)
    {
        if (_logPath is null)
        {
            return;
        }

        try
        {
            var builder = new StringBuilder();
            builder.AppendLine($"{DateTimeOffset.Now:O} [EXCEPTION] {exception}");
            File.AppendAllText(_logPath, builder.ToString(), Encoding.UTF8);
        }
        catch
        {
            // The original error has already been written to the console.
        }
    }

    private void Write(string level, string message, TextWriter console)
    {
        lock (_sync)
        {
            console.WriteLine($"{level}: {message}");

            if (_logPath is null)
            {
                return;
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_logPath)!);
                File.AppendAllText(
                    _logPath,
                    $"{DateTimeOffset.Now:O} [{level}] {message}{Environment.NewLine}",
                    Encoding.UTF8);
            }
            catch
            {
                // Logging must not hide the operation's result.
            }
        }
    }
}
