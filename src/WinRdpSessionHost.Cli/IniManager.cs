using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace WinRdpSessionHost;

internal static class IniManager
{
    private static readonly string[] VersionRequiredKeys =
    [
        "LocalOnlyPatch.x64",
        "LocalOnlyOffset.x64",
        "LocalOnlyCode.x64",
        "SingleUserPatch.x64",
        "SingleUserOffset.x64",
        "SingleUserCode.x64",
        "DefPolicyPatch.x64",
        "DefPolicyOffset.x64",
        "DefPolicyCode.x64",
        "SLInitHook.x64",
        "SLInitOffset.x64",
        "SLInitFunc.x64"
    ];

    private static readonly string[] SlInitOffsetKeys =
    [
        "bInitialized.x64",
        "bServerSku.x64",
        "lMaxUserSessions.x64",
        "bAppServerAllowed.x64",
        "bRemoteConnAllowed.x64",
        "bMultimonAllowed.x64",
        "ulMaxDebugSessions.x64",
        "bFUSEnabled.x64"
    ];

    private static readonly string[] SlInitValueKeys =
    [
        "bServerSku",
        "bRemoteConnAllowed",
        "bFUSEnabled",
        "bAppServerAllowed",
        "bMultimonAllowed",
        "lMaxUserSessions",
        "ulMaxDebugSessions",
        "bInitialized"
    ];

    public static string PrepareForCurrentVersion(
        AppPaths paths,
        string termsrvRawVersion)
    {
        ValidateInputFiles(paths);

        var content = NormalizeLineEndings(File.ReadAllText(paths.BaseIniPath));
        var document = IniDocument.Parse(content);

        if (!HasCompleteVersionConfiguration(document, termsrvRawVersion))
        {
            var generated = RunOffsetFinder(paths.OffsetFinderPath, paths.SystemTermsrvPath);
            var generatedDocument = IniDocument.Parse(generated);

            if (!HasVersionSection(generatedDocument, termsrvRawVersion) ||
                !HasSlInitOffsets(generatedDocument, termsrvRawVersion))
            {
                throw new InvalidOperationException(
                    $"OffsetFinder output does not contain a complete {termsrvRawVersion} configuration.");
            }

            content = RemoveSection(content, termsrvRawVersion);
            content = RemoveSection(content, $"{termsrvRawVersion}-SLInit");
            content = $"{content.TrimEnd()}\r\n\r\n{generated.Trim()}\r\n";
            document = IniDocument.Parse(content);
        }

        if (!content.Contains("__LOG_FILE__", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Base configuration is missing the LogFile placeholder.");
        }

        content = content.Replace(
            "__LOG_FILE__",
            paths.RdpWrapLogPath,
            StringComparison.Ordinal);
        document = IniDocument.Parse(content);

        ValidateFinalConfiguration(document, termsrvRawVersion);
        return NormalizeLineEndings(content);
    }

    public static bool IsCurrentVersionAvailable(string iniPath, string termsrvRawVersion)
    {
        if (!File.Exists(iniPath))
        {
            return false;
        }

        try
        {
            var content = NormalizeLineEndings(File.ReadAllText(iniPath));
            var document = IniDocument.Parse(content);
            ValidateFinalConfiguration(document, termsrvRawVersion);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string ComputeSha256(string content)
    {
        var bytes = Encoding.UTF8.GetBytes(NormalizeLineEndings(content));
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    private static void ValidateInputFiles(AppPaths paths)
    {
        var requiredFiles = new[]
        {
            paths.WrapperDllPath,
            paths.OffsetFinderPath,
            paths.BaseIniPath
        };

        foreach (var path in requiredFiles)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException(
                    $"Required installation file is missing: {path}",
                    path);
            }
        }
    }

    private static string RunOffsetFinder(string offsetFinderPath, string termsrvPath)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = offsetFinderPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(termsrvPath);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start RDPWrapOffsetFinder.exe.");

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try
        {
            process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
                // The process may have exited between timeout and kill.
            }

            throw new TimeoutException("Offset detection timed out after 90 seconds.");
        }

        var stdout = stdoutTask.GetAwaiter().GetResult().Trim();
        var stderr = stderrTask.GetAwaiter().GetResult().Trim();

        if (process.ExitCode != 0)
        {
            var detail = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
            throw new InvalidOperationException(
                $"Offset detection failed with exit code {process.ExitCode}: {detail}");
        }

        if (string.IsNullOrWhiteSpace(stdout))
        {
            throw new InvalidOperationException(
                "Offset detection produced no output for the installed termsrv.dll.");
        }

        if (stdout.Contains("ERROR:", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Offset detection could not identify every required patch:{Environment.NewLine}{stdout}");
        }

        return NormalizeLineEndings(stdout);
    }

    private static void ValidateFinalConfiguration(
        IniDocument document,
        string termsrvVersion)
    {
        var errors = new List<string>();
        var versionSectionName = termsrvVersion;

        if (!document.TryGetSection(versionSectionName, out var versionSection))
        {
            errors.Add($"Missing [{versionSectionName}] section.");
        }
        else
        {
            foreach (var key in VersionRequiredKeys)
            {
                if (!versionSection.ContainsKey(key) ||
                    string.IsNullOrWhiteSpace(versionSection[key]))
                {
                    errors.Add($"Missing {key} in [{versionSectionName}].");
                }
            }

            foreach (var key in new[]
                     {
                         "LocalOnlyPatch.x64",
                         "SingleUserPatch.x64",
                         "DefPolicyPatch.x64",
                         "SLInitHook.x64"
                     })
            {
                if (versionSection.TryGetValue(key, out var enabled) &&
                    enabled.Trim() != "1")
                {
                    errors.Add($"{key} must be 1 in [{versionSectionName}].");
                }
            }

            if (!document.TryGetSection("PatchCodes", out var patchCodes))
            {
                errors.Add("Missing [PatchCodes] section.");
            }
            else
            {
                foreach (var codeKey in new[]
                         {
                             "LocalOnlyCode.x64",
                             "SingleUserCode.x64",
                             "DefPolicyCode.x64"
                         })
                {
                    if (!versionSection.TryGetValue(codeKey, out var patchName))
                    {
                        continue;
                    }

                    if (!patchCodes.TryGetValue(patchName.Trim(), out var patchHex) ||
                        !IsValidPatchHex(patchHex))
                    {
                        errors.Add(
                            $"Patch code '{patchName}' referenced by {codeKey} is missing or invalid.");
                    }
                }
            }
        }

        var slInitSectionName = $"{termsrvVersion}-SLInit";
        if (!document.TryGetSection(slInitSectionName, out var slInitOffsets))
        {
            errors.Add($"Missing [{slInitSectionName}] section.");
        }
        else
        {
            foreach (var key in SlInitOffsetKeys)
            {
                if (!slInitOffsets.TryGetValue(key, out var value) ||
                    !IsHexNumber(value))
                {
                    errors.Add($"Missing or invalid {key} in [{slInitSectionName}].");
                }
            }
        }

        if (!document.TryGetSection("SLInit", out var slInitValues))
        {
            errors.Add("Missing [SLInit] section.");
        }
        else
        {
            foreach (var key in SlInitValueKeys)
            {
                if (!slInitValues.TryGetValue(key, out var value) ||
                    !IsHexNumber(value))
                {
                    errors.Add($"Missing or invalid {key} in [SLInit].");
                }
            }
        }

        if (!document.TryGetSection("Main", out var main) ||
            !main.TryGetValue("LogFile", out var logFile) ||
            string.IsNullOrWhiteSpace(logFile) ||
            logFile.Contains("__LOG_FILE__", StringComparison.Ordinal))
        {
            errors.Add("Missing resolved LogFile in [Main].");
        }

        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                "The generated RDPWrap configuration is incomplete:" +
                Environment.NewLine +
                string.Join(Environment.NewLine, errors.Select(error => $"- {error}")));
        }
    }

    private static bool HasCompleteVersionConfiguration(
        IniDocument document,
        string termsrvVersion)
    {
        if (!HasVersionSection(document, termsrvVersion) ||
            !HasSlInitOffsets(document, termsrvVersion))
        {
            return false;
        }

        if (!document.TryGetSection(termsrvVersion, out var versionSection) ||
            !document.TryGetSection("PatchCodes", out var patchCodes))
        {
            return false;
        }

        foreach (var codeKey in new[]
                 {
                     "LocalOnlyCode.x64",
                     "SingleUserCode.x64",
                     "DefPolicyCode.x64"
                 })
        {
            if (!versionSection.TryGetValue(codeKey, out var patchName) ||
                !patchCodes.TryGetValue(patchName.Trim(), out var patchHex) ||
                !IsValidPatchHex(patchHex))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasVersionSection(IniDocument document, string termsrvVersion)
    {
        if (!document.TryGetSection(termsrvVersion, out var section))
        {
            return false;
        }

        foreach (var key in VersionRequiredKeys)
        {
            if (!section.TryGetValue(key, out var value) ||
                string.IsNullOrWhiteSpace(value))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasSlInitOffsets(IniDocument document, string termsrvVersion)
    {
        if (!document.TryGetSection($"{termsrvVersion}-SLInit", out var section))
        {
            return false;
        }

        foreach (var key in SlInitOffsetKeys)
        {
            if (!section.TryGetValue(key, out var value) ||
                !IsHexNumber(value))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValidPatchHex(string value)
    {
        var trimmed = value.Trim();
        return trimmed.Length >= 2 &&
               trimmed.Length % 2 == 0 &&
               IsHexNumber(trimmed);
    }

    private static bool IsHexNumber(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[2..];
        }

        return trimmed.Length > 0 &&
               trimmed.All(character => Uri.IsHexDigit(character));
    }

    private static string RemoveSection(string content, string sectionName)
    {
        var pattern = $@"(?ms)^\[{Regex.Escape(sectionName)}\]\r?\n.*?(?=^\[|\z)";
        return Regex.Replace(content, pattern, string.Empty);
    }

    private static string NormalizeLineEndings(string content)
    {
        return content
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Replace("\n", "\r\n", StringComparison.Ordinal);
    }
}

internal sealed class IniDocument
{
    private readonly Dictionary<string, Dictionary<string, string>> _sections;

    private IniDocument(Dictionary<string, Dictionary<string, string>> sections)
    {
        _sections = sections;
    }

    public static IniDocument Parse(string content)
    {
        var sections = new Dictionary<string, Dictionary<string, string>>(
            StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string>? currentSection = null;

        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#'))
            {
                continue;
            }

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                var sectionName = line[1..^1].Trim();
                currentSection = new Dictionary<string, string>(
                    StringComparer.OrdinalIgnoreCase);
                sections[sectionName] = currentSection;
                continue;
            }

            if (currentSection is null)
            {
                continue;
            }

            var separatorIndex = line.IndexOf('=');
            if (separatorIndex <= 0)
            {
                continue;
            }

            var key = line[..separatorIndex].Trim();
            var value = line[(separatorIndex + 1)..].Trim();
            currentSection[key] = value;
        }

        return new IniDocument(sections);
    }

    public bool TryGetSection(
        string name,
        out Dictionary<string, string> section)
    {
        return _sections.TryGetValue(name, out section!);
    }
}
