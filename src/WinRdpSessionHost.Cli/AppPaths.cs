namespace WinRdpSessionHost;

internal sealed class AppPaths
{
    public AppPaths()
    {
        InstallDirectory = Path.TrimEndingDirectorySeparator(
            Path.GetFullPath(AppContext.BaseDirectory));
        ProgramDataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "WinRdpSessionHost");

        WrapperDllPath = Path.Combine(InstallDirectory, "RDPWrap.dll");
        OffsetFinderPath = Path.Combine(InstallDirectory, "RDPWrapOffsetFinder.exe");
        CliPath = Path.Combine(InstallDirectory, "WinRdpSessionHost.Cli.exe");
        BaseIniPath = Path.Combine(InstallDirectory, "rdpwrap.base.ini");
        ActiveIniPath = Path.Combine(InstallDirectory, "rdpwrap.ini");

        StatePath = Path.Combine(ProgramDataDirectory, "install-state.json");
        RdpWrapLogPath = Path.Combine(ProgramDataDirectory, "rdpwrap.txt");
        InstallLogPath = Path.Combine(ProgramDataDirectory, "install.log");
        SystemTermsrvPath = Path.Combine(Environment.SystemDirectory, "termsrv.dll");
    }

    public string InstallDirectory { get; }
    public string ProgramDataDirectory { get; }
    public string WrapperDllPath { get; }
    public string OffsetFinderPath { get; }
    public string CliPath { get; }
    public string BaseIniPath { get; }
    public string ActiveIniPath { get; }
    public string StatePath { get; }
    public string RdpWrapLogPath { get; }
    public string InstallLogPath { get; }
    public string SystemTermsrvPath { get; }
}
