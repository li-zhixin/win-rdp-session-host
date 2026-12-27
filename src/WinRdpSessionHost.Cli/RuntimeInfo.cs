using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace WinRdpSessionHost;

internal static class RuntimeInfo
{
    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static void EnsureAdministrator()
    {
        if (!IsAdministrator())
        {
            throw new UnauthorizedAccessException(
                "Administrator rights are required. Start an elevated terminal and retry.");
        }
    }

    public static void EnsureSupportedPlatform()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows is required.");
        }

        if (!Environment.Is64BitOperatingSystem ||
            !Environment.Is64BitProcess ||
            RuntimeInformation.OSArchitecture != Architecture.X64)
        {
            throw new PlatformNotSupportedException(
                "This release supports x64 Windows only.");
        }

        if (Environment.OSVersion.Version.Build < 19041)
        {
            throw new PlatformNotSupportedException(
                "This release supports Windows 10 x64 (build 19041 or newer) " +
                "and Windows 11 x64.");
        }
    }

    public static string GetTermsrvRawVersion(string termsrvPath)
    {
        var version = FileVersionInfo.GetVersionInfo(termsrvPath);
        return $"{version.FileMajorPart}.{version.FileMinorPart}." +
               $"{version.FileBuildPart}.{version.FilePrivatePart}";
    }

    public static string GetTermsrvLabelVersion(string termsrvPath)
    {
        var version = FileVersionInfo.GetVersionInfo(termsrvPath);
        return string.IsNullOrWhiteSpace(version.FileVersion)
            ? "unknown"
            : version.FileVersion.Trim();
    }

    public static string GetWindowsDescription()
    {
        var version = Environment.OSVersion.Version;
        var name = version.Build >= 22000
            ? "Windows 11"
            : version.Build >= 19041
                ? "Windows 10"
                : "Windows";
        var architecture = RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
        return $"{name} {architecture} (build {version.Build})";
    }
}
