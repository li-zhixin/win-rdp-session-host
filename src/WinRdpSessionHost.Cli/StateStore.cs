using System.Text;
using System.Text.Json;

namespace WinRdpSessionHost;

internal sealed class StateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public InstallState? Read(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(path, Encoding.UTF8);
            return JsonSerializer.Deserialize<InstallState>(json, JsonOptions)
                ?? throw new InvalidOperationException("Install state file is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException(
                $"Install state file is invalid: {path}",
                exception);
        }
    }

    public void Write(string path, InstallState state)
    {
        var directory = Path.GetDirectoryName(path)
            ?? throw new InvalidOperationException("State path has no parent directory.");
        Directory.CreateDirectory(directory);

        var json = JsonSerializer.Serialize(state, JsonOptions);
        WriteTextAtomic(path, json);
    }

    public static void WriteTextAtomic(string path, string content)
    {
        var directory = Path.GetDirectoryName(path)
            ?? throw new InvalidOperationException($"Invalid file path: {path}");
        Directory.CreateDirectory(directory);

        var temporaryPath = Path.Combine(
            directory,
            $"{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");

        try
        {
            File.WriteAllText(
                temporaryPath,
                content,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }
}
