namespace WinRdpSessionHost;

internal static class LogValidator
{
    private static readonly string[] RequiredMarkers =
    [
        "Patch CEnforcementCore::GetInstanceOfTSLicense",
        "Patch CSessionArbitrationHelper::IsSingleSessionPerUserEnabled",
        "Patch CDefPolicy::Query",
        "Hook CSLQuery::Initialize",
        "SLInit [",
        "bInitialized = 1",
        "lMaxUserSessions = 0"
    ];

    public static LogValidation WaitForHealthyLog(
        string logPath,
        TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        var validation = Validate(logPath);

        while (!validation.IsHealthy && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(500);
            validation = Validate(logPath);
        }

        return validation;
    }

    public static LogValidation Validate(string logPath)
    {
        if (!File.Exists(logPath))
        {
            return new LogValidation
            {
                FileExists = false,
                IsHealthy = false,
                MissingMarkers = [.. RequiredMarkers]
            };
        }

        string content;
        try
        {
            content = File.ReadAllText(logPath);
        }
        catch (IOException)
        {
            return new LogValidation
            {
                FileExists = true,
                IsHealthy = false,
                MissingMarkers = [.. RequiredMarkers]
            };
        }

        var missing = RequiredMarkers
            .Where(marker => !content.Contains(marker, StringComparison.Ordinal))
            .ToList();
        var errorLine = content
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(line =>
                line.Contains("Error:", StringComparison.OrdinalIgnoreCase));

        return new LogValidation
        {
            FileExists = true,
            IsHealthy = missing.Count == 0 && errorLine is null,
            MissingMarkers = missing,
            ErrorLine = errorLine
        };
    }
}
