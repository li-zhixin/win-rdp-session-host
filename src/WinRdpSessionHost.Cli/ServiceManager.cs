using System.ComponentModel;
using System.Runtime.InteropServices;

namespace WinRdpSessionHost;

internal sealed class ServiceManager
{
    private const string TermServiceName = "TermService";
    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceEnumerateDependents = 0x0008;
    private const uint ServiceQueryStatus = 0x0004;
    private const uint ServiceStart = 0x0010;
    private const uint ServiceStop = 0x0020;
    private const uint ServiceControlStop = 0x00000001;
    private const uint ServiceActive = 0x00000001;
    private const int ErrorMoreData = 234;
    private const int ErrorServiceAlreadyRunning = 1056;
    private const uint ServiceStopped = 1;
    private const uint ServiceRunning = 4;
    private static readonly TimeSpan StateTimeout = TimeSpan.FromSeconds(60);

    public bool IsTermServiceRunning()
    {
        return GetServiceState(TermServiceName) == ServiceRunning;
    }

    public uint GetTermServiceState()
    {
        return GetServiceState(TermServiceName);
    }

    public TermServiceSnapshot CaptureSnapshot()
    {
        var activeDependents = new List<string>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CollectActiveDependents(TermServiceName, visited, activeDependents);

        return new TermServiceSnapshot
        {
            WasRunning = IsTermServiceRunning(),
            ActiveDependents = activeDependents
        };
    }

    public void Stop(TermServiceSnapshot snapshot)
    {
        var stoppedServices = new List<string>();

        try
        {
            foreach (var serviceName in snapshot.ActiveDependents)
            {
                if (!IsServiceStopped(serviceName))
                {
                    StopService(serviceName);
                    stoppedServices.Add(serviceName);
                }
            }

            if (!IsServiceStopped(TermServiceName))
            {
                StopService(TermServiceName);
                stoppedServices.Add(TermServiceName);
            }
        }
        catch
        {
            foreach (var serviceName in stoppedServices.AsEnumerable().Reverse())
            {
                TryStartService(serviceName);
            }

            if (snapshot.WasRunning)
            {
                TryStartService(TermServiceName);
                foreach (var serviceName in snapshot.ActiveDependents.AsEnumerable().Reverse())
                {
                    TryStartService(serviceName);
                }
            }

            throw;
        }
    }

    public void Start(TermServiceSnapshot snapshot)
    {
        StartService(TermServiceName);

        foreach (var serviceName in snapshot.ActiveDependents.AsEnumerable().Reverse())
        {
            StartService(serviceName);
        }
    }

    public void RestoreRunningState(TermServiceSnapshot snapshot)
    {
        if (snapshot.WasRunning)
        {
            Start(snapshot);
        }
        else
        {
            Stop(snapshot);
        }
    }

    public static string FormatState(uint state)
    {
        return state switch
        {
            1 => "Stopped",
            2 => "Start pending",
            3 => "Stop pending",
            4 => "Running",
            5 => "Continue pending",
            6 => "Pause pending",
            7 => "Paused",
            _ => $"Unknown ({state})"
        };
    }

    private void CollectActiveDependents(
        string serviceName,
        HashSet<string> visited,
        List<string> result)
    {
        foreach (var dependent in GetActiveDependentServices(serviceName))
        {
            if (!visited.Add(dependent))
            {
                continue;
            }

            CollectActiveDependents(dependent, visited, result);
            result.Add(dependent);
        }
    }

    private List<string> GetActiveDependentServices(string serviceName)
    {
        var manager = OpenServiceManager(ScManagerConnect);
        var service = IntPtr.Zero;

        try
        {
            service = OpenServiceHandle(
                manager,
                serviceName,
                ServiceQueryStatus | ServiceEnumerateDependents);
            var buffer = IntPtr.Zero;

            try
            {
                var size = 0u;
                var firstCall = EnumDependentServices(
                    service,
                    ServiceActive,
                    IntPtr.Zero,
                    0,
                    out var bytesNeeded,
                    out _);

                if (!firstCall)
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error != ErrorMoreData)
                    {
                        throw new Win32Exception(
                            error,
                            $"Could not enumerate dependent services of {serviceName}.");
                    }

                    size = bytesNeeded;
                }

                if (size == 0)
                {
                    return [];
                }

                buffer = Marshal.AllocHGlobal((int)size);
                if (!EnumDependentServices(
                        service,
                        ServiceActive,
                        buffer,
                        size,
                        out _,
                        out var returned))
                {
                    throw new Win32Exception(
                        Marshal.GetLastWin32Error(),
                        $"Could not enumerate dependent services of {serviceName}.");
                }

                var result = new List<string>((int)returned);
                var itemSize = Marshal.SizeOf<EnumServiceStatusProcess>();
                for (var index = 0; index < returned; index++)
                {
                    var itemPointer = IntPtr.Add(buffer, checked((int)index * itemSize));
                    var item = Marshal.PtrToStructure<EnumServiceStatusProcess>(itemPointer);
                    var dependentName = Marshal.PtrToStringUni(item.ServiceName);
                    if (!string.IsNullOrWhiteSpace(dependentName))
                    {
                        result.Add(dependentName);
                    }
                }

                return result;
            }
            finally
            {
                if (buffer != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
        }
        finally
        {
            CloseServiceHandle(service);
            CloseServiceHandle(manager);
        }
    }

    private uint GetServiceState(string serviceName)
    {
        var manager = OpenServiceManager(ScManagerConnect);
        var service = IntPtr.Zero;

        try
        {
            service = OpenServiceHandle(manager, serviceName, ServiceQueryStatus);
            if (!QueryServiceStatus(service, out var status))
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(),
                    $"Could not query service {serviceName}.");
            }

            return status.CurrentState;
        }
        finally
        {
            CloseServiceHandle(service);
            CloseServiceHandle(manager);
        }
    }

    private bool IsServiceStopped(string serviceName)
    {
        return GetServiceState(serviceName) == ServiceStopped;
    }

    private void StartService(string serviceName)
    {
        if (GetServiceState(serviceName) == ServiceRunning)
        {
            return;
        }

        var manager = OpenServiceManager(ScManagerConnect);
        var service = IntPtr.Zero;

        try
        {
            service = OpenServiceHandle(
                manager,
                serviceName,
                ServiceStart | ServiceQueryStatus);

            if (!StartServiceNative(service, 0, IntPtr.Zero))
            {
                var error = Marshal.GetLastWin32Error();
                if (error != ErrorServiceAlreadyRunning)
                {
                    throw new Win32Exception(
                        error,
                        $"Could not start service {serviceName}.");
                }
            }
        }
        finally
        {
            CloseServiceHandle(service);
            CloseServiceHandle(manager);
        }

        WaitForState(serviceName, ServiceRunning);
    }

    private void StopService(string serviceName)
    {
        if (GetServiceState(serviceName) == ServiceStopped)
        {
            return;
        }

        var manager = OpenServiceManager(ScManagerConnect);
        var service = IntPtr.Zero;

        try
        {
            service = OpenServiceHandle(
                manager,
                serviceName,
                ServiceStop | ServiceQueryStatus);

            if (!ControlService(
                    service,
                    ServiceControlStop,
                    out _))
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(),
                    $"Could not stop service {serviceName}.");
            }
        }
        finally
        {
            CloseServiceHandle(service);
            CloseServiceHandle(manager);
        }

        WaitForState(serviceName, ServiceStopped);
    }

    private void WaitForState(string serviceName, uint desiredState)
    {
        var deadline = DateTime.UtcNow + StateTimeout;
        while (DateTime.UtcNow < deadline)
        {
            var state = GetServiceState(serviceName);
            if (state == desiredState)
            {
                return;
            }

            Thread.Sleep(250);
        }

        throw new TimeoutException(
            $"Timed out waiting for {serviceName} to enter state " +
            $"{FormatState(desiredState)}. Current state: " +
            $"{FormatState(GetServiceState(serviceName))}.");
    }

    private static void TryStartService(string serviceName)
    {
        try
        {
            var manager = OpenServiceManager(ScManagerConnect);
            var service = IntPtr.Zero;

            try
            {
                service = OpenServiceHandle(
                    manager,
                    serviceName,
                    ServiceStart | ServiceQueryStatus);
                if (!StartServiceNative(service, 0, IntPtr.Zero))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error != ErrorServiceAlreadyRunning)
                    {
                        return;
                    }
                }

                var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
                while (DateTime.UtcNow < deadline)
                {
                    if (!QueryServiceStatus(service, out var status) ||
                        status.CurrentState == ServiceRunning)
                    {
                        return;
                    }

                    Thread.Sleep(200);
                }
            }
            finally
            {
                CloseServiceHandle(service);
                CloseServiceHandle(manager);
            }
        }
        catch
        {
            // Best-effort recovery only.
        }
    }

    private static IntPtr OpenServiceManager(uint access)
    {
        var manager = OpenSCManager(null, null, access);
        if (manager == IntPtr.Zero)
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "Could not open the Windows Service Control Manager.");
        }

        return manager;
    }

    private static IntPtr OpenServiceHandle(
        IntPtr manager,
        string serviceName,
        uint access)
    {
        var service = OpenService(manager, serviceName, access);
        if (service == IntPtr.Zero)
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                $"Could not open service {serviceName}.");
        }

        return service;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatusProcess
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
        public uint ProcessId;
        public uint ServiceFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EnumServiceStatusProcess
    {
        public IntPtr ServiceName;
        public IntPtr DisplayName;
        public ServiceStatusProcess Status;
    }

    [DllImport(
        "advapi32.dll",
        EntryPoint = "OpenSCManagerW",
        CharSet = CharSet.Unicode,
        SetLastError = true)]
    private static extern IntPtr OpenSCManager(
        string? machineName,
        string? databaseName,
        uint desiredAccess);

    [DllImport(
        "advapi32.dll",
        EntryPoint = "OpenServiceW",
        CharSet = CharSet.Unicode,
        SetLastError = true)]
    private static extern IntPtr OpenService(
        IntPtr serviceManager,
        string serviceName,
        uint desiredAccess);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr serviceHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatus(
        IntPtr serviceHandle,
        out ServiceStatus status);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool ControlService(
        IntPtr serviceHandle,
        uint control,
        out ServiceStatus status);

    [DllImport(
        "advapi32.dll",
        EntryPoint = "StartServiceW",
        CharSet = CharSet.Unicode,
        SetLastError = true)]
    private static extern bool StartServiceNative(
        IntPtr serviceHandle,
        int argumentCount,
        IntPtr arguments);

    [DllImport(
        "advapi32.dll",
        EntryPoint = "EnumDependentServicesW",
        CharSet = CharSet.Unicode,
        SetLastError = true)]
    private static extern bool EnumDependentServices(
        IntPtr serviceHandle,
        uint serviceState,
        IntPtr services,
        uint bufferSize,
        out uint bytesNeeded,
        out uint servicesReturned);
}
