English | [简体中文](README.zh-CN.md)

# Win RDP Session Host

Keep the local console active and start a second, independent RDP session for the **same Windows account**. It isolates RDP and local Win32 input queues without a VM or a DWM virtual desktop.

## Install 0.0.1

1. Download `WinRdpSessionHost-0.0.1-x64-setup.exe` from [Releases](https://github.com/li-zhixin/win-rdp-session-host/releases).
2. Run the installer as administrator. The default directory is `C:\Program Files\WinRdpSessionHost`.
3. `TermService` restarts during installation, so connected RDP clients disconnect.
4. Verify the installation:

```powershell
& 'C:\Program Files\WinRdpSessionHost\WinRdpSessionHost.Cli.exe' status
```

`Healthy: Yes` means the service, registry values, current `termsrv.dll` configuration, and patch log passed validation.

## Commands

Run these commands in an elevated terminal:

```powershell
$cli = 'C:\Program Files\WinRdpSessionHost\WinRdpSessionHost.Cli.exe'

& $cli status
& $cli repair
& $cli repair --if-needed
& $cli uninstall
& $cli task status
```

`--dry-run` works with `install`, `repair`, and `uninstall`.

## Installer behavior

- Preserves the existing RDP port, including non-default ports.
- Generates `termsrv.dll` offsets locally when the installed version is unknown.
- Rolls back registry and service changes when configuration or patch-log validation fails.
- Backs up and restores the original `ServiceDll`, policy values, and service state.
- Does not add Defender exclusions, create firewall rules, or change the service startup type.
- Offers an optional SYSTEM startup task that runs `repair --if-needed` after Windows updates.

Files:

- Program: `C:\Program Files\WinRdpSessionHost`
- State and logs: `C:\ProgramData\WinRdpSessionHost`
- Patch log: `C:\ProgramData\WinRdpSessionHost\rdpwrap.txt`
- Install log: `C:\ProgramData\WinRdpSessionHost\install.log`

## Requirements and limits

- Windows 10 x64 version 2004 or newer (build 19041+) or Windows 11 x64.
- An x64 `termsrv.dll`.
- Refuses to overwrite another RDP Wrapper already set as `ServiceDll`.
- The install directory must be readable by `NetworkService`. Do not extract the portable package under a user profile.

## Same-machine connections

Windows `mstsc /v:127.0.0.1` blocks loopback connections with:

> Your computer could not connect to another console session on the remote computer because you already have a console session in progress.

This message comes from the Microsoft RDP client's loopback check. Use FreeRDP for a same-machine session. Example using Chocolatey's portable package:

```powershell
choco install freerdp.portable -y
$cli = 'C:\Program Files\WinRdpSessionHost\WinRdpSessionHost.Cli.exe'
$port = (& $cli status --json | ConvertFrom-Json).rdpPort
$account = whoami.exe /upn 2>$null
if ($LASTEXITCODE -ne 0 -or -not $account) {
    $account = whoami.exe
}

wfreerdp "/v:127.0.0.1:$port" "/u:$account" /cert:ignore /f -floatbar
```

Enter the Windows account password when prompted. `wfreerdp` opens a window by default. For unattended, no-focus operation, start it on a hidden Win32 desktop or from a background host process.

## Updates and uninstall

After a Windows update, run `repair --if-needed`. If an unknown `termsrv.dll` version cannot provide every required offset, repair stops before changing the service.

Uninstall from Apps & features or run:

```powershell
& $cli uninstall
```

If the original service configuration cannot be restored, the uninstaller keeps the program files and reports the error.

Licensing and third-party notices: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
