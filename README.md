# Win RDP Session Host

在普通 Windows 11 上保留本地控制台，同时允许**同一账号**建立第二条独立的 RDP 交互会话。它解决 RDP/Win32 输入队列隔离问题，不依赖虚拟机或 DWM 虚拟桌面。

## 0.0.1 安装

1. 从 [Releases](https://github.com/li-zhixin/win-rdp-session-host/releases) 下载 `WinRdpSessionHost-0.0.1-x64-setup.exe`。
2. 以管理员权限运行安装向导。默认安装到 `C:\Program Files\WinRdpSessionHost`。
3. 安装过程会重启 `TermService`，正在连接的 RDP 客户端会断开。
4. 安装完成后检查：

```powershell
& 'C:\Program Files\WinRdpSessionHost\WinRdpSessionHost.Cli.exe' status
```

`Healthy: Yes` 表示服务、注册表、当前 `termsrv.dll` 配置和补丁日志均通过检查。

## 常用命令

在管理员终端执行：

```powershell
$cli = 'C:\Program Files\WinRdpSessionHost\WinRdpSessionHost.Cli.exe'

& $cli status                 # 查看状态
& $cli repair                 # 重新生成配置并应用
& $cli repair --if-needed     # 健康时跳过
& $cli uninstall              # 恢复安装前设置
& $cli task status            # 查看开机自动修复任务
```

`--dry-run` 可用于 `install`、`repair` 和 `uninstall`，只显示将变化的项目。

## 安装器行为

- 保留现有 RDP 端口，不写死 `3389`。
- 备份并恢复原始 `ServiceDll`、`fSingleSessionPerUser`、策略值及服务运行状态。
- 已知 `termsrv.dll` 使用随包配置；未知版本由 `RDPWrapOffsetFinder.exe` 在本机生成。
- 配置生成、注册表修改或补丁日志检查失败时自动回滚。
- 安装包可选创建开机自动修复任务；健康时不会重启服务。
- 不添加 Defender 排除项，不创建防火墙规则，不修改服务启动类型。

文件位置：

- 程序：`C:\Program Files\WinRdpSessionHost`
- 状态与日志：`C:\ProgramData\WinRdpSessionHost`
- 补丁日志：`C:\ProgramData\WinRdpSessionHost\rdpwrap.txt`
- 安装日志：`C:\ProgramData\WinRdpSessionHost\install.log`

## 更新与卸载

Windows 更新后，先运行 `repair --if-needed`。未知版本如果无法找到全部偏移，修复会在修改服务前停止。

可从“应用和功能”卸载，或运行：

```powershell
& $cli uninstall
```

如果卸载前无法恢复原始服务配置，卸载器会保留程序文件并显示错误，避免 `ServiceDll` 指向已删除文件。

## 0.0.1 限制

- 仅支持 Windows 11 x64（build 22000 及以上）。
- 仅支持 `x64` 版 `termsrv.dll`。
- 检测到其他 RDP Wrapper 占用 `ServiceDll` 时拒绝覆盖。
- 安装目录必须能被 `NetworkService` 读取；便携包不要放在用户目录。
- Release 未配置签名证书时，Windows 会显示未知发布者。
- CI 验证构建、配置、安装包和只读命令；同账号双会话登录需要人工验收。

许可证和第三方归属见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
