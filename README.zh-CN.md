[English](README.md) | 简体中文

# Win RDP Session Host

在普通 Windows 上保留本地控制台，同时允许**同一账号**建立第二条独立的 RDP 交互会话。它解决 RDP 与本地 Win32 输入队列隔离问题，不依赖虚拟机或 DWM 虚拟桌面。

## 安装 0.0.1

1. 从 [Releases](https://github.com/li-zhixin/win-rdp-session-host/releases) 下载 `WinRdpSessionHost-0.0.1-x64-setup.exe`。
2. 以管理员权限运行安装向导。默认安装到 `C:\Program Files\WinRdpSessionHost`。
3. 安装过程会重启 `TermService`，正在连接的 RDP 客户端会断开。
4. 检查安装状态：

```powershell
& 'C:\Program Files\WinRdpSessionHost\WinRdpSessionHost.Cli.exe' status
```

`Healthy: Yes` 表示服务、注册表、当前 `termsrv.dll` 配置和补丁日志均通过检查。

## 常用命令

在管理员终端执行：

```powershell
$cli = 'C:\Program Files\WinRdpSessionHost\WinRdpSessionHost.Cli.exe'

& $cli status
& $cli repair
& $cli repair --if-needed
& $cli uninstall
& $cli task status
```

`--dry-run` 可用于 `install`、`repair` 和 `uninstall`。

## 安装器行为

- 保留现有 RDP 端口，不写死 `3389`。
- 未知 `termsrv.dll` 版本由本机 `RDPWrapOffsetFinder.exe` 生成配置。
- 配置生成、注册表修改或补丁日志检查失败时自动回滚。
- 备份并恢复原始 `ServiceDll`、策略值和服务状态。
- 不添加 Defender 排除项，不创建防火墙规则，不修改服务启动类型。
- 可选创建 SYSTEM 开机任务，在 Windows 更新后运行 `repair --if-needed`。

文件位置：

- 程序：`C:\Program Files\WinRdpSessionHost`
- 状态与日志：`C:\ProgramData\WinRdpSessionHost`
- 补丁日志：`C:\ProgramData\WinRdpSessionHost\rdpwrap.txt`
- 安装日志：`C:\ProgramData\WinRdpSessionHost\install.log`

## 支持范围

- Windows 10 x64 2004 及以上版本（build 19041+）或 Windows 11 x64。
- 仅支持 `x64` 版 `termsrv.dll`。
- 检测到其他 RDP Wrapper 占用 `ServiceDll` 时拒绝覆盖。
- 安装目录必须能被 `NetworkService` 读取；便携包不要解压到用户目录。

## 同机连接

Windows 自带的 `mstsc /v:127.0.0.1` 会拦截本机回环连接并提示：

> Your computer could not connect to another console session on the remote computer because you already have a console session in progress.

该提示来自 Microsoft RDP 客户端的回环检查。本机连接请改用 FreeRDP。以下是 Chocolatey 便携包示例：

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

按提示输入 Windows 账号密码。`wfreerdp` 默认会打开窗口。需要无人值守、不抢焦点时，请在隐藏的 Win32 桌面或后台宿主进程中启动。

## 更新与卸载

Windows 更新后运行 `repair --if-needed`。未知版本的 `termsrv.dll` 如果无法找到全部偏移，修复会在修改服务前停止。

可从“应用和功能”卸载，或运行：

```powershell
& $cli uninstall
```

如果无法恢复原始服务配置，卸载器会保留程序文件并显示错误。

许可证和第三方归属见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
