namespace WinRdpSessionHost;

internal sealed class InstallState
{
    public int SchemaVersion { get; set; } = 1;
    public string ProductVersion { get; set; } = ProductInfo.Version;
    public string InstallDirectory { get; set; } = string.Empty;
    public string WrapperDllPath { get; set; } = string.Empty;
    public RegistryValueSnapshot ServiceDll { get; set; } = new();
    public RegistryValueSnapshot SingleSessionControl { get; set; } = new();
    public RegistryValueSnapshot SingleSessionPolicy { get; set; } = new();
    public bool PolicyValueOverridden { get; set; }
    public bool TermServiceWasRunning { get; set; }
    public string TermsrvVersion { get; set; } = string.Empty;
    public string IniSha256 { get; set; } = string.Empty;
    public DateTimeOffset InstalledAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

internal sealed class RegistryValueSnapshot
{
    public bool ValueExists { get; set; }
    public string? Kind { get; set; }
    public string? StringValue { get; set; }
    public int? DwordValue { get; set; }
}

internal sealed class TermServiceSnapshot
{
    public bool WasRunning { get; init; }
    public List<string> ActiveDependents { get; init; } = [];
}

internal sealed class RuntimePlan
{
    public required string TermsrvLabelVersion { get; init; }
    public required string TermsrvRawVersion { get; init; }
    public required string IniContent { get; init; }
    public required RegistryValueSnapshot CurrentServiceDll { get; init; }
    public required RegistryValueSnapshot CurrentSingleSessionControl { get; init; }
    public required RegistryValueSnapshot CurrentSingleSessionPolicy { get; init; }
    public required InstallState TargetState { get; init; }
    public required bool IsFirstInstall { get; init; }
}

internal sealed class LogValidation
{
    public bool FileExists { get; init; }
    public bool IsHealthy { get; init; }
    public List<string> MissingMarkers { get; init; } = [];
    public string? ErrorLine { get; init; }
}

internal sealed class StatusReport
{
    public string ProductVersion { get; set; } = ProductInfo.Version;
    public string Windows { get; set; } = string.Empty;
    public string TermService { get; set; } = string.Empty;
    public string TermsrvRawVersion { get; set; } = string.Empty;
    public string TermsrvLabelVersion { get; set; } = string.Empty;
    public int RdpPort { get; set; }
    public string ServiceDll { get; set; } = string.Empty;
    public bool Managed { get; set; }
    public bool ConfigurationCurrent { get; set; }
    public int? SingleSessionControl { get; set; }
    public int? SingleSessionPolicy { get; set; }
    public bool LogHealthy { get; set; }
    public string? LogError { get; set; }
    public bool AutoRepairTask { get; set; }
    public bool Healthy { get; set; }
    public string? StateError { get; set; }
}
