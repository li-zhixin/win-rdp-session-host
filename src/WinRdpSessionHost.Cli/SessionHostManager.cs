using System.Diagnostics;
using System.Text.Json;

namespace WinRdpSessionHost;

internal sealed class SessionHostManager
{
    private readonly AppPaths _paths = new();
    private readonly Logger _logger;
    private readonly RegistryManager _registry = new();
    private readonly ServiceManager _service = new();
    private readonly StateStore _stateStore = new();

    public SessionHostManager(Logger logger)
    {
        _logger = logger;
    }

    public int Execute(CommandOptions options)
    {
        return options.Command switch
        {
            "install" => RunInstall(options),
            "status" => RunStatus(options),
            "repair" => RunRepair(options),
            "uninstall" => RunUninstall(options),
            "task" => RunTask(options),
            _ => throw new ArgumentException($"Unknown command: {options.Command}")
        };
    }

    public static string GetHelpText()
    {
        return """
               Win RDP Session Host

               Usage:
                 WinRdpSessionHost.Cli.exe install [--dry-run]
                 WinRdpSessionHost.Cli.exe status [--json]
                 WinRdpSessionHost.Cli.exe repair [--if-needed] [--dry-run]
                 WinRdpSessionHost.Cli.exe uninstall [--dry-run]
                 WinRdpSessionHost.Cli.exe task install|remove|status
                 WinRdpSessionHost.Cli.exe version

               Options:
                 --dry-run     Validate and show what would change
                 --if-needed   Skip repair when the current installation is healthy
                 --json        Emit machine-readable status
                 --verbose     Include diagnostic logging
                 --silent      Accepted for scheduled-task use
               """;
    }

    private int RunInstall(CommandOptions options)
    {
        PrepareMutatingCommand(options);

        return ExecuteWithLock(() =>
        {
            var plan = BuildPlan(requireExistingState: false);
            if (options.DryRun)
            {
                PrintPlan(plan);
                _logger.Info("Dry run complete. No changes were made.");
                return 0;
            }

            ApplyPlan(plan);
            return 0;
        });
    }

    private int RunRepair(CommandOptions options)
    {
        PrepareMutatingCommand(options);

        return ExecuteWithLock(() =>
        {
            var state = _stateStore.Read(_paths.StatePath);
            if (state is null)
            {
                throw new InvalidOperationException(
                    "Win RDP Session Host is not installed. Run install first.");
            }

            if (options.IfNeeded)
            {
                var rawVersion = RuntimeInfo.GetTermsrvRawVersion(_paths.SystemTermsrvPath);
                if (IsHealthy(state, rawVersion))
                {
                    _logger.Success(
                        $"Already healthy for termsrv.dll {rawVersion}; no changes were needed.");
                    return 0;
                }
            }

            var plan = BuildPlan(requireExistingState: true);
            if (options.DryRun)
            {
                PrintPlan(plan);
                _logger.Info("Dry run complete. No changes were made.");
                return 0;
            }

            ApplyPlan(plan);
            return 0;
        });
    }

    private int RunUninstall(CommandOptions options)
    {
        PrepareMutatingCommand(options);

        return ExecuteWithLock(() =>
        {
            var state = _stateStore.Read(_paths.StatePath);
            var currentServiceDll = _registry.CaptureString(
                RegistryManager.TermServiceParametersKey,
                "ServiceDll");

            if (state is null)
            {
                EnsureTaskRemoved();

                if (IsWrapperReference(currentServiceDll))
                {
                    throw new InvalidOperationException(
                        "TermService points to RDPWrap.dll, but the install-state file is missing. " +
                        "Refusing to guess the original ServiceDll value.");
                }

                _logger.Success("Win RDP Session Host is not installed.");
                return 0;
            }

            ValidateSavedState(state);
            if (options.DryRun)
            {
                _logger.Info("Uninstall would restore:");
                _logger.Info($"  ServiceDll = {state.ServiceDll.StringValue}");
                _logger.Info(
                    $"  fSingleSessionPerUser control = " +
                    $"{FormatSavedDword(state.SingleSessionControl)}");
                _logger.Info(
                    $"  fSingleSessionPerUser policy = " +
                    $"{(state.PolicyValueOverridden ? FormatSavedDword(state.SingleSessionPolicy) : "unchanged")}");
                _logger.Info(
                    $"  TermService running = {state.TermServiceWasRunning}");
                _logger.Info($"  RDP port {_registry.GetRdpPort()} will be preserved.");
                _logger.Info("Dry run complete. No changes were made.");
                return 0;
            }

            EnsureTaskRemoved();
            UninstallInternal(state);
            _logger.Success("Uninstalled. Original RDP service settings were restored.");
            return 0;
        });
    }

    private int RunStatus(CommandOptions options)
    {
        var report = BuildStatusReport();
        if (options.Json)
        {
            var json = JsonSerializer.Serialize(
                report,
                new JsonSerializerOptions
                {
                    WriteIndented = true,
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase
                });
            Console.WriteLine(json);
            return 0;
        }

        Console.WriteLine($"{ProductInfo.Name} {ProductInfo.Version}");
        Console.WriteLine($"Windows: {report.Windows}");
        Console.WriteLine($"TermService: {report.TermService}");
        Console.WriteLine(
            $"termsrv.dll: {report.TermsrvRawVersion} " +
            $"(file label {report.TermsrvLabelVersion})");
        Console.WriteLine($"RDP port: {report.RdpPort}");
        Console.WriteLine($"ServiceDll: {report.ServiceDll}");
        Console.WriteLine($"Managed installation: {(report.Managed ? "Yes" : "No")}");
        Console.WriteLine(
            $"SingleUser registry: control={FormatNullable(report.SingleSessionControl)}, " +
            $"policy={FormatNullable(report.SingleSessionPolicy)}");
        Console.WriteLine(
            $"Configuration: " +
            $"{(report.ConfigurationCurrent ? "current termsrv supported" : "not ready for current termsrv")}");
        Console.WriteLine($"Patch log: {(report.LogHealthy ? "OK" : "Not healthy")}");
        Console.WriteLine($"Auto-repair task: {(report.AutoRepairTask ? "Installed" : "Not installed")}");
        Console.WriteLine($"Healthy: {(report.Healthy ? "Yes" : "No")}");

        if (!string.IsNullOrWhiteSpace(report.StateError))
        {
            Console.WriteLine($"State error: {report.StateError}");
        }

        if (!string.IsNullOrWhiteSpace(report.LogError))
        {
            Console.WriteLine($"Log error: {report.LogError}");
        }

        return 0;
    }

    private int RunTask(CommandOptions options)
    {
        var action = options.TaskAction ?? "status";
        if (action is not ("install" or "remove" or "status"))
        {
            throw new ArgumentException(
                "Usage: WinRdpSessionHost.Cli.exe task install|remove|status");
        }

        if (action is "install" or "remove")
        {
            PrepareMutatingCommand(options);
        }

        return ExecuteWithLock(() =>
        {
            var installed = IsTaskInstalled();
            if (action == "status")
            {
                Console.WriteLine(
                    $"Auto-repair task {ProductInfo.TaskName}: " +
                    $"{(installed ? "Installed" : "Not installed")}");
                return 0;
            }

            if (options.DryRun)
            {
                _logger.Info(
                    $"Dry run: auto-repair task would be " +
                    $"{(action == "install" ? "installed" : "removed")}.");
                return 0;
            }

            if (action == "install")
            {
                InstallTask();
                _logger.Success("Auto-repair scheduled task installed.");
            }
            else
            {
                EnsureTaskRemoved();
                _logger.Success("Auto-repair scheduled task removed.");
            }

            return 0;
        });
    }

    private void PrepareMutatingCommand(CommandOptions options)
    {
        if (options.DryRun)
        {
            return;
        }

        RuntimeInfo.EnsureAdministrator();

        if (options.Command is "install" or "repair")
        {
            RuntimeInfo.EnsureSupportedPlatform();
        }

        if (options.Command != "task" ||
            options.TaskAction is "install" or "remove")
        {
            Directory.CreateDirectory(_paths.ProgramDataDirectory);
            _logger.AttachFile(_paths.InstallLogPath);
        }
    }

    private int ExecuteWithLock(Func<int> action)
    {
        using var mutex = new Mutex(
            initiallyOwned: false,
            name: @"Global\WinRdpSessionHost.Manage");

        var acquired = false;
        try
        {
            try
            {
                acquired = mutex.WaitOne(TimeSpan.FromSeconds(15));
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }

            if (!acquired)
            {
                throw new TimeoutException(
                    "Another Win RDP Session Host operation is already running.");
            }

            return action();
        }
        finally
        {
            if (acquired)
            {
                mutex.ReleaseMutex();
            }
        }
    }

    private RuntimePlan BuildPlan(bool requireExistingState)
    {
        RuntimeInfo.EnsureSupportedPlatform();
        EnsureServiceReadableInstallLocation();

        var rawVersion = RuntimeInfo.GetTermsrvRawVersion(_paths.SystemTermsrvPath);
        var labelVersion = RuntimeInfo.GetTermsrvLabelVersion(_paths.SystemTermsrvPath);
        var existingState = _stateStore.Read(_paths.StatePath);

        if (requireExistingState && existingState is null)
        {
            throw new InvalidOperationException(
                "Win RDP Session Host is not installed. Run install first.");
        }

        var iniContent = IniManager.PrepareForCurrentVersion(_paths, rawVersion);
        var currentServiceDll = _registry.CaptureString(
            RegistryManager.TermServiceParametersKey,
            "ServiceDll");
        if (!currentServiceDll.ValueExists ||
            string.IsNullOrWhiteSpace(currentServiceDll.StringValue))
        {
            throw new InvalidOperationException(
                "TermService\\Parameters\\ServiceDll is missing.");
        }

        var wrapperReference = IsWrapperReference(currentServiceDll);
        if (wrapperReference && existingState is null)
        {
            throw new InvalidOperationException(
                "TermService already points to this wrapper, but install-state is missing. " +
                "Refusing to overwrite unknown original settings.");
        }

        if (!wrapperReference && !IsDefaultTermsrvReference(currentServiceDll))
        {
            throw new InvalidOperationException(
                $"TermService\\Parameters\\ServiceDll already points to another component: " +
                $"{_registry.ExpandServiceDll(currentServiceDll.StringValue!)}. " +
                "Remove the existing RDP wrapper before installing.");
        }

        var currentControl = _registry.CaptureDword(
            RegistryManager.TerminalServerControlKey,
            "fSingleSessionPerUser");
        var currentPolicy = _registry.CaptureDword(
            RegistryManager.TerminalServicesPolicyKey,
            "fSingleSessionPerUser");

        var now = DateTimeOffset.UtcNow;
        var targetState = new InstallState
        {
            SchemaVersion = 1,
            ProductVersion = ProductInfo.Version,
            InstallDirectory = _paths.InstallDirectory,
            WrapperDllPath = _paths.WrapperDllPath,
            TermsrvVersion = rawVersion,
            IniSha256 = IniManager.ComputeSha256(iniContent),
            UpdatedAtUtc = now
        };

        if (existingState is not null)
        {
            ValidateSavedState(existingState);
            targetState.ServiceDll = CloneSnapshot(existingState.ServiceDll);
            targetState.SingleSessionControl = CloneSnapshot(
                existingState.SingleSessionControl);
            targetState.SingleSessionPolicy = CloneSnapshot(
                existingState.SingleSessionPolicy);
            targetState.PolicyValueOverridden = existingState.PolicyValueOverridden;
            targetState.TermServiceWasRunning = existingState.TermServiceWasRunning;
            targetState.InstalledAtUtc = existingState.InstalledAtUtc == default
                ? now
                : existingState.InstalledAtUtc;
        }
        else
        {
            targetState.ServiceDll = CloneSnapshot(currentServiceDll);
            targetState.SingleSessionControl = CloneSnapshot(currentControl);
            targetState.SingleSessionPolicy = CloneSnapshot(currentPolicy);
            targetState.PolicyValueOverridden =
                currentPolicy.ValueExists && currentPolicy.DwordValue != 0;
            targetState.TermServiceWasRunning = _service.IsTermServiceRunning();
            targetState.InstalledAtUtc = now;
        }

        return new RuntimePlan
        {
            TermsrvLabelVersion = labelVersion,
            TermsrvRawVersion = rawVersion,
            IniContent = iniContent,
            CurrentServiceDll = currentServiceDll,
            CurrentSingleSessionControl = currentControl,
            CurrentSingleSessionPolicy = currentPolicy,
            TargetState = targetState,
            IsFirstInstall = existingState is null
        };
    }

    private void EnsureServiceReadableInstallLocation()
    {
        var userProfile = Path.TrimEndingDirectorySeparator(
            Path.GetFullPath(Environment.GetFolderPath(
                Environment.SpecialFolder.UserProfile)));
        var installDirectory = Path.TrimEndingDirectorySeparator(
            Path.GetFullPath(_paths.InstallDirectory));
        var profilePrefix = userProfile + Path.DirectorySeparatorChar;
        var installPrefix = installDirectory + Path.DirectorySeparatorChar;

        if (installPrefix.StartsWith(profilePrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Installation files cannot be loaded from a user profile directory " +
                "because TermService runs as NetworkService. Use the installer or extract " +
                "the portable package under a machine-readable directory such as ProgramData.");
        }
    }

    private void PrintPlan(RuntimePlan plan)
    {
        _logger.Info($"Windows: {RuntimeInfo.GetWindowsDescription()}");
        _logger.Info(
            $"termsrv.dll: {plan.TermsrvRawVersion} " +
            $"(file label {plan.TermsrvLabelVersion})");
        _logger.Info($"RDP port: {_registry.GetRdpPort()} (will be preserved)");
        _logger.Info(
            $"ServiceDll: {plan.CurrentServiceDll.StringValue} -> " +
            _paths.WrapperDllPath);
        _logger.Info("fSingleSessionPerUser control value -> 0");
        if (plan.CurrentSingleSessionPolicy.ValueExists)
        {
            _logger.Info(
                $"fSingleSessionPerUser policy value -> 0 " +
                $"(was {plan.CurrentSingleSessionPolicy.DwordValue})");
        }
        else
        {
            _logger.Info("fSingleSessionPerUser policy value: not present; unchanged");
        }

        _logger.Info(
            $"Configuration for {plan.TermsrvRawVersion}: generated and validated");
        _logger.Info(
            $"TermService will be restored to " +
            $"{(plan.TargetState.TermServiceWasRunning ? "running" : "stopped")} state.");
    }

    private void ApplyPlan(RuntimePlan plan)
    {
        Directory.CreateDirectory(_paths.ProgramDataDirectory);

        var previousIni = File.Exists(_paths.ActiveIniPath)
            ? File.ReadAllBytes(_paths.ActiveIniPath)
            : null;
        var previousState = File.Exists(_paths.StatePath)
            ? File.ReadAllBytes(_paths.StatePath)
            : null;
        var currentServiceSnapshot = _service.CaptureSnapshot();
        var policyWillChange =
            plan.CurrentSingleSessionPolicy.ValueExists &&
            plan.CurrentSingleSessionPolicy.DwordValue != 0;

        try
        {
            _logger.Info("Stopping TermService...");
            _service.Stop(currentServiceSnapshot);

            StateStore.WriteTextAtomic(_paths.ActiveIniPath, plan.IniContent);
            _stateStore.Write(_paths.StatePath, plan.TargetState);

            if (File.Exists(_paths.RdpWrapLogPath))
            {
                File.Delete(_paths.RdpWrapLogPath);
            }

            _logger.Info("Applying registry settings...");
            _registry.SetWrapperServiceDll(_paths.WrapperDllPath);
            _registry.SetSingleSessionControlValue(0);
            if (policyWillChange)
            {
                _registry.SetSingleSessionPolicyValue(0);
            }

            _logger.Info("Starting TermService and validating patches...");
            _service.Start(currentServiceSnapshot);
            var validation = LogValidator.WaitForHealthyLog(
                _paths.RdpWrapLogPath,
                TimeSpan.FromSeconds(25));

            if (!validation.IsHealthy)
            {
                var detail = validation.ErrorLine
                    ?? $"missing markers: {string.Join(", ", validation.MissingMarkers)}";
                throw new InvalidOperationException(
                    $"RDPWrap patch validation failed ({detail}).");
            }

            if (!currentServiceSnapshot.WasRunning)
            {
                _service.Stop(currentServiceSnapshot);
            }

            _logger.Success(
                $"Installed for termsrv.dll {plan.TermsrvRawVersion}. " +
                $"RDP port {_registry.GetRdpPort()} was not changed.");
            _logger.Info(
                $"Configuration: {_paths.ActiveIniPath}");
            _logger.Info(
                $"Patch log: {_paths.RdpWrapLogPath}");
        }
        catch (Exception primaryException)
        {
            var rollbackErrors = new List<Exception>();
            TryRollback(
                rollbackErrors,
                () => _service.Stop(currentServiceSnapshot));
            TryRollback(
                rollbackErrors,
                () => _registry.RestoreString(
                    RegistryManager.TermServiceParametersKey,
                    "ServiceDll",
                    plan.CurrentServiceDll));
            TryRollback(
                rollbackErrors,
                () => _registry.RestoreDword(
                    RegistryManager.TerminalServerControlKey,
                    "fSingleSessionPerUser",
                    plan.CurrentSingleSessionControl));
            if (policyWillChange)
            {
                TryRollback(
                    rollbackErrors,
                    () => _registry.RestoreDword(
                        RegistryManager.TerminalServicesPolicyKey,
                        "fSingleSessionPerUser",
                        plan.CurrentSingleSessionPolicy));
            }

            TryRollback(
                rollbackErrors,
                () => RestoreFileBytes(_paths.ActiveIniPath, previousIni));
            TryRollback(
                rollbackErrors,
                () => RestoreFileBytes(_paths.StatePath, previousState));
            TryRollback(
                rollbackErrors,
                () => _service.RestoreRunningState(currentServiceSnapshot));

            if (rollbackErrors.Count > 0)
            {
                var rollbackDetail = string.Join(
                    "; ",
                    rollbackErrors.Select(error => error.Message));
                throw new InvalidOperationException(
                    $"Installation failed: {primaryException.Message} " +
                    $"Rollback also reported: {rollbackDetail}",
                    new AggregateException(
                        new[] { primaryException }.Concat(rollbackErrors)));
            }

            throw new InvalidOperationException(
                $"Installation failed and was rolled back: {primaryException.Message}",
                primaryException);
        }
    }

    private void UninstallInternal(InstallState state)
    {
        var currentSnapshot = _service.CaptureSnapshot();
        var currentServiceDll = _registry.CaptureString(
            RegistryManager.TermServiceParametersKey,
            "ServiceDll");
        var currentControl = _registry.CaptureDword(
            RegistryManager.TerminalServerControlKey,
            "fSingleSessionPerUser");
        var currentPolicy = _registry.CaptureDword(
            RegistryManager.TerminalServicesPolicyKey,
            "fSingleSessionPerUser");

        try
        {
            _logger.Info("Stopping TermService...");
            _service.Stop(currentSnapshot);

            _logger.Info("Restoring original registry settings...");
            _registry.RestoreString(
                RegistryManager.TermServiceParametersKey,
                "ServiceDll",
                state.ServiceDll);
            _registry.RestoreDword(
                RegistryManager.TerminalServerControlKey,
                "fSingleSessionPerUser",
                state.SingleSessionControl);
            if (state.PolicyValueOverridden)
            {
                _registry.RestoreDword(
                    RegistryManager.TerminalServicesPolicyKey,
                    "fSingleSessionPerUser",
                    state.SingleSessionPolicy);
            }

            var originalRunningSnapshot = new TermServiceSnapshot
            {
                WasRunning = state.TermServiceWasRunning,
                ActiveDependents = [.. currentSnapshot.ActiveDependents]
            };
            _service.RestoreRunningState(originalRunningSnapshot);
        }
        catch (Exception primaryException)
        {
            var rollbackErrors = new List<Exception>();
            TryRollback(
                rollbackErrors,
                () => _registry.RestoreString(
                    RegistryManager.TermServiceParametersKey,
                    "ServiceDll",
                    currentServiceDll));
            TryRollback(
                rollbackErrors,
                () => _registry.RestoreDword(
                    RegistryManager.TerminalServerControlKey,
                    "fSingleSessionPerUser",
                    currentControl));
            TryRollback(
                rollbackErrors,
                () => _registry.RestoreDword(
                    RegistryManager.TerminalServicesPolicyKey,
                    "fSingleSessionPerUser",
                    currentPolicy));
            TryRollback(
                rollbackErrors,
                () => _service.RestoreRunningState(currentSnapshot));

            if (rollbackErrors.Count > 0)
            {
                throw new InvalidOperationException(
                    $"Uninstall failed: {primaryException.Message} " +
                    $"Rollback also reported: " +
                    $"{string.Join("; ", rollbackErrors.Select(error => error.Message))}",
                    new AggregateException(
                        new[] { primaryException }.Concat(rollbackErrors)));
            }

            throw new InvalidOperationException(
                $"Uninstall failed and was rolled back: {primaryException.Message}",
                primaryException);
        }

        DeleteIfExists(_paths.ActiveIniPath);
        try
        {
            DeleteIfExists(_paths.RdpWrapLogPath);
        }
        catch (Exception exception)
        {
            _logger.Warn($"Could not remove patch log: {exception.Message}");
        }

        DeleteIfExists(_paths.StatePath);
    }

    private StatusReport BuildStatusReport()
    {
        InstallState? state = null;
        string? stateError = null;
        try
        {
            state = _stateStore.Read(_paths.StatePath);
        }
        catch (Exception exception)
        {
            stateError = exception.Message;
        }

        var rawVersion = RuntimeInfo.GetTermsrvRawVersion(_paths.SystemTermsrvPath);
        var labelVersion = RuntimeInfo.GetTermsrvLabelVersion(_paths.SystemTermsrvPath);
        var serviceDllSnapshot = _registry.CaptureString(
            RegistryManager.TermServiceParametersKey,
            "ServiceDll");
        var serviceDll = serviceDllSnapshot.StringValue ?? "<missing>";
        var expandedServiceDll = serviceDllSnapshot.ValueExists
            ? SafeExpandServiceDll(serviceDll)
            : serviceDll;
        var managedReference =
            serviceDllSnapshot.ValueExists &&
            PathsEqual(expandedServiceDll, _paths.WrapperDllPath);
        var control = _registry.GetSingleSessionControlValue();
        var policy = _registry.GetSingleSessionPolicyValue();
        var configurationCurrent =
            IniManager.IsCurrentVersionAvailable(_paths.ActiveIniPath, rawVersion);
        var logValidation = LogValidator.Validate(_paths.RdpWrapLogPath);
        var taskInstalled = IsTaskInstalled();
        var termState = _service.GetTermServiceState();
        var termRunning = termState == 4;
        var healthy =
            state is not null &&
            stateError is null &&
            managedReference &&
            control == 0 &&
            (policy is null or 0) &&
            configurationCurrent &&
            logValidation.IsHealthy &&
            (termRunning || !state.TermServiceWasRunning);

        return new StatusReport
        {
            ProductVersion = ProductInfo.Version,
            Windows = RuntimeInfo.GetWindowsDescription(),
            TermService = ServiceManager.FormatState(termState),
            TermsrvRawVersion = rawVersion,
            TermsrvLabelVersion = labelVersion,
            RdpPort = _registry.GetRdpPort(),
            ServiceDll = serviceDll,
            Managed = managedReference && state is not null,
            ConfigurationCurrent = configurationCurrent,
            SingleSessionControl = control,
            SingleSessionPolicy = policy,
            LogHealthy = logValidation.IsHealthy,
            LogError = logValidation.ErrorLine,
            AutoRepairTask = taskInstalled,
            Healthy = healthy,
            StateError = stateError
        };
    }

    private bool IsHealthy(InstallState state, string rawVersion)
    {
        if (!string.Equals(state.TermsrvVersion, rawVersion, StringComparison.Ordinal) ||
            !PathsEqual(state.WrapperDllPath, _paths.WrapperDllPath))
        {
            return false;
        }

        var serviceDll = _registry.CaptureString(
            RegistryManager.TermServiceParametersKey,
            "ServiceDll");
        if (!serviceDll.ValueExists ||
            string.IsNullOrWhiteSpace(serviceDll.StringValue) ||
            !IsWrapperReference(serviceDll))
        {
            return false;
        }

        if (_registry.GetSingleSessionControlValue() != 0)
        {
            return false;
        }

        var policy = _registry.GetSingleSessionPolicyValue();
        if (policy is not (null or 0))
        {
            return false;
        }

        if (!IniManager.IsCurrentVersionAvailable(_paths.ActiveIniPath, rawVersion))
        {
            return false;
        }

        return !_service.IsTermServiceRunning() ||
               LogValidator.Validate(_paths.RdpWrapLogPath).IsHealthy;
    }

    private bool IsWrapperReference(RegistryValueSnapshot snapshot)
    {
        if (!snapshot.ValueExists || string.IsNullOrWhiteSpace(snapshot.StringValue))
        {
            return false;
        }

        return PathsEqual(
            _registry.ExpandServiceDll(snapshot.StringValue),
            _paths.WrapperDllPath);
    }

    private bool IsDefaultTermsrvReference(RegistryValueSnapshot snapshot)
    {
        if (!snapshot.ValueExists || string.IsNullOrWhiteSpace(snapshot.StringValue))
        {
            return false;
        }

        return PathsEqual(
            _registry.ExpandServiceDll(snapshot.StringValue),
            _paths.SystemTermsrvPath);
    }

    private static bool PathsEqual(string first, string second)
    {
        try
        {
            return string.Equals(
                Path.GetFullPath(first),
                Path.GetFullPath(second),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(
                first,
                second,
                StringComparison.OrdinalIgnoreCase);
        }
    }

    private string SafeExpandServiceDll(string value)
    {
        try
        {
            return _registry.ExpandServiceDll(value);
        }
        catch
        {
            return value;
        }
    }

    private static void ValidateSavedState(InstallState state)
    {
        if (state.SchemaVersion != 1 ||
            !state.ServiceDll.ValueExists ||
            string.IsNullOrWhiteSpace(state.ServiceDll.StringValue) ||
            (state.SingleSessionControl.ValueExists &&
             state.SingleSessionControl.Kind is null) ||
            (state.SingleSessionPolicy.ValueExists &&
             state.SingleSessionPolicy.Kind is null))
        {
            throw new InvalidOperationException(
                "Saved install state is incomplete or from an unsupported version.");
        }
    }

    private static RegistryValueSnapshot CloneSnapshot(RegistryValueSnapshot source)
    {
        return new RegistryValueSnapshot
        {
            ValueExists = source.ValueExists,
            Kind = source.Kind,
            StringValue = source.StringValue,
            DwordValue = source.DwordValue
        };
    }

    private static void TryRollback(
        List<Exception> errors,
        Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            errors.Add(exception);
        }
    }

    private static void RestoreFileBytes(string path, byte[]? bytes)
    {
        if (bytes is null)
        {
            DeleteIfExists(path);
            return;
        }

        var directory = Path.GetDirectoryName(path)
            ?? throw new InvalidOperationException($"Invalid file path: {path}");
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(path, bytes);
    }

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static string FormatNullable(int? value)
    {
        return value?.ToString() ?? "not set";
    }

    private static string FormatSavedDword(RegistryValueSnapshot snapshot)
    {
        return snapshot.ValueExists && snapshot.DwordValue is not null
            ? snapshot.DwordValue.Value.ToString()
            : "not set";
    }

    private bool IsTaskInstalled()
    {
        var result = RunProcess(
            "schtasks.exe",
            ["/Query", "/TN", ProductInfo.TaskName]);
        return result.ExitCode == 0;
    }

    private void InstallTask()
    {
        var taskCommand =
            $"\"{_paths.CliPath}\" repair --if-needed --silent";
        var result = RunProcess(
            "schtasks.exe",
            [
                "/Create",
                "/TN", ProductInfo.TaskName,
                "/TR", taskCommand,
                "/SC", "ONSTART",
                "/RU", "SYSTEM",
                "/RL", "HIGHEST",
                "/F"
            ]);

        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Could not create auto-repair task: {result.Error.Trim()}");
        }
    }

    private void EnsureTaskRemoved()
    {
        if (!IsTaskInstalled())
        {
            return;
        }

        var result = RunProcess(
            "schtasks.exe",
            ["/Delete", "/TN", ProductInfo.TaskName, "/F"]);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Could not remove auto-repair task: {result.Error.Trim()}");
        }
    }

    private static ProcessResult RunProcess(
        string fileName,
        IEnumerable<string> arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Could not start {fileName}.");
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return new ProcessResult(process.ExitCode, stdout, stderr);
    }

    private sealed record ProcessResult(int ExitCode, string Output, string Error);
}
