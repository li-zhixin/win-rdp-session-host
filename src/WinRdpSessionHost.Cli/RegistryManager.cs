using Microsoft.Win32;

namespace WinRdpSessionHost;

internal sealed class RegistryManager
{
    public const string TermServiceParametersKey =
        @"SYSTEM\CurrentControlSet\Services\TermService\Parameters";
    public const string TerminalServerControlKey =
        @"SYSTEM\CurrentControlSet\Control\Terminal Server";
    public const string TerminalServicesPolicyKey =
        @"SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services";
    public const string RdpTcpKey =
        @"SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations\RDP-Tcp";

    public RegistryValueSnapshot CaptureString(string keyPath, string valueName)
    {
        using var key = Registry.LocalMachine.OpenSubKey(keyPath, writable: false);
        if (key is null)
        {
            return new RegistryValueSnapshot();
        }

        var value = key.GetValue(
            valueName,
            null,
            RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (value is null)
        {
            return new RegistryValueSnapshot();
        }

        var kind = key.GetValueKind(valueName);
        if (kind is not (RegistryValueKind.String or RegistryValueKind.ExpandString))
        {
            throw new InvalidOperationException(
                $"Registry value {keyPath}\\{valueName} has unsupported kind {kind}.");
        }

        return new RegistryValueSnapshot
        {
            ValueExists = true,
            Kind = kind.ToString(),
            StringValue = value.ToString()
        };
    }

    public RegistryValueSnapshot CaptureDword(string keyPath, string valueName)
    {
        using var key = Registry.LocalMachine.OpenSubKey(keyPath, writable: false);
        if (key is null)
        {
            return new RegistryValueSnapshot();
        }

        var value = key.GetValue(valueName, null);
        if (value is null)
        {
            return new RegistryValueSnapshot();
        }

        var kind = key.GetValueKind(valueName);
        if (kind != RegistryValueKind.DWord)
        {
            throw new InvalidOperationException(
                $"Registry value {keyPath}\\{valueName} has unsupported kind {kind}.");
        }

        return new RegistryValueSnapshot
        {
            ValueExists = true,
            Kind = kind.ToString(),
            DwordValue = Convert.ToInt32(value)
        };
    }

    public string GetServiceDllRaw()
    {
        var snapshot = CaptureString(TermServiceParametersKey, "ServiceDll");
        if (!snapshot.ValueExists || string.IsNullOrWhiteSpace(snapshot.StringValue))
        {
            throw new InvalidOperationException(
                "TermService\\Parameters\\ServiceDll is missing.");
        }

        return snapshot.StringValue;
    }

    public string ExpandServiceDll(string rawValue)
    {
        return Path.GetFullPath(Environment.ExpandEnvironmentVariables(rawValue.Trim('"')));
    }

    public void SetWrapperServiceDll(string wrapperPath)
    {
        using var key = Registry.LocalMachine.OpenSubKey(
            TermServiceParametersKey,
            writable: true)
            ?? throw new InvalidOperationException(
                $"Registry key not found: HKLM\\{TermServiceParametersKey}");
        key.SetValue(
            "ServiceDll",
            wrapperPath,
            RegistryValueKind.ExpandString);
    }

    public void SetSingleSessionControlValue(int value)
    {
        using var key = Registry.LocalMachine.CreateSubKey(
            TerminalServerControlKey,
            writable: true)
            ?? throw new InvalidOperationException(
                $"Could not open HKLM\\{TerminalServerControlKey}");
        key.SetValue(
            "fSingleSessionPerUser",
            value,
            RegistryValueKind.DWord);
    }

    public void SetSingleSessionPolicyValue(int value)
    {
        using var key = Registry.LocalMachine.CreateSubKey(
            TerminalServicesPolicyKey,
            writable: true)
            ?? throw new InvalidOperationException(
                $"Could not open HKLM\\{TerminalServicesPolicyKey}");
        key.SetValue(
            "fSingleSessionPerUser",
            value,
            RegistryValueKind.DWord);
    }

    public void RestoreString(
        string keyPath,
        string valueName,
        RegistryValueSnapshot snapshot)
    {
        if (!snapshot.ValueExists)
        {
            DeleteValue(keyPath, valueName);
            return;
        }

        var kind = snapshot.Kind?.ToLowerInvariant() switch
        {
            "expandstring" => RegistryValueKind.ExpandString,
            "string" => RegistryValueKind.String,
            _ => throw new InvalidOperationException(
                $"Unsupported saved registry kind for {valueName}: {snapshot.Kind}")
        };

        using var key = Registry.LocalMachine.CreateSubKey(keyPath, writable: true)
            ?? throw new InvalidOperationException(
                $"Could not open HKLM\\{keyPath}");
        key.SetValue(valueName, snapshot.StringValue ?? string.Empty, kind);
    }

    public void RestoreDword(
        string keyPath,
        string valueName,
        RegistryValueSnapshot snapshot)
    {
        if (!snapshot.ValueExists)
        {
            DeleteValue(keyPath, valueName);
            return;
        }

        if (snapshot.DwordValue is null)
        {
            throw new InvalidOperationException(
                $"Saved DWORD value is missing for {keyPath}\\{valueName}.");
        }

        using var key = Registry.LocalMachine.CreateSubKey(keyPath, writable: true)
            ?? throw new InvalidOperationException(
                $"Could not open HKLM\\{keyPath}");
        key.SetValue(
            valueName,
            snapshot.DwordValue.Value,
            RegistryValueKind.DWord);
    }

    public int GetRdpPort()
    {
        var snapshot = CaptureDword(RdpTcpKey, "PortNumber");
        if (!snapshot.ValueExists || snapshot.DwordValue is null)
        {
            return 3389;
        }

        var port = snapshot.DwordValue.Value;
        return port is > 0 and <= 65535 ? port : 3389;
    }

    public int? GetSingleSessionControlValue()
    {
        return CaptureDword(TerminalServerControlKey, "fSingleSessionPerUser").DwordValue;
    }

    public int? GetSingleSessionPolicyValue()
    {
        return CaptureDword(TerminalServicesPolicyKey, "fSingleSessionPerUser").DwordValue;
    }

    private static void DeleteValue(string keyPath, string valueName)
    {
        using var key = Registry.LocalMachine.OpenSubKey(keyPath, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }
}
