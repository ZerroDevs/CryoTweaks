using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using Microsoft.Win32;

namespace CryoTweaks.Services
{
    public sealed class ServiceInspection
    {
        public string ServiceName { get; init; } = string.Empty;
        public string DisplayName { get; init; } = string.Empty;
        public ServiceStartMode StartType { get; init; }
        public ServiceControllerStatus Status { get; init; }
        public bool IsRunning => Status == ServiceControllerStatus.Running;
        public string Description { get; init; } = string.Empty;
        public IReadOnlyList<string> DependentServices { get; init; } = Array.Empty<string>();
        public bool IsProtectedCore { get; init; }
        public string SafetyTag { get; init; } = "Review"; // SafeToDisable | Review | CoreDoNotTouch
    }

    public sealed class ScheduledTaskInspection
    {
        public string TaskPath { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public bool Enabled { get; init; }
        public string State { get; init; } = "Unknown";
        public string Description { get; init; } = string.Empty;
    }

    /// <summary>
    /// Windows Service Control Manager + Dependent Services + Telemetry Scheduled Tasks manager.
    /// </summary>
    public sealed class ServicesManagerService
    {
        public static ServicesManagerService Instance { get; } = new();

        private static readonly HashSet<string> CoreProtectedServices = new(StringComparer.OrdinalIgnoreCase)
        {
            "RpcSs", "RpcEptMapper", "DcomLaunch", "LSM", "SamSs", "Wininit", "PlugPlay",
            "Power", "BrokerInfrastructure", "SystemEventsBroker", "Schedule", "EventLog",
            "BFE", "mpssvc", "WinDefend", "SecurityHealthService", "CoreMessagingRegistrar",
            "UserManager", "ProfSvc", "StateRepository", "Appinfo", "CryptSvc", "Dhcp", "Dnscache"
        };

        private static readonly HashSet<string> SafeOptionalServices = new(StringComparer.OrdinalIgnoreCase)
        {
            "DiagTrack", "dmwappushservice", "WerSvc", "Fax", "MapsBroker", "RetailDemo",
            "RemoteRegistry", "RemoteAccess", "WSearch", "SysMain", "PrintNotify", "Spooler",
            "XblAuthManager", "XblGameSave", "XboxGipSvc", "XboxNetApiSvc", "WpcMonSvc",
            "lfsvc", "PhoneSvc", "MessagingService", "wisvc", "diagnosticshub.standardcollector.service",
            "WalletService", "SharedAccess"
        };

        public static readonly string[] KnownTelemetryTaskPaths =
        {
            @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser",
            @"\Microsoft\Windows\Application Experience\ProgramDataUpdater",
            @"\Microsoft\Windows\Autochk\Proxy",
            @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator",
            @"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip",
            @"\Microsoft\Windows\DiskDiagnostic\Microsoft-Windows-DiskDiagnosticDataCollector",
            @"\Microsoft\Windows\Feedback\Siuf\DmClient",
            @"\Microsoft\Windows\Feedback\Siuf\DmClientOnScenarioDownload",
            @"\Microsoft\Windows\Maps\MapsToastTask",
            @"\Microsoft\Windows\Maps\MapsUpdateTask",
            @"\Microsoft\Windows\Windows Error Reporting\QueueReporting"
        };

        private ServicesManagerService() { }

        public bool IsProtectedCoreService(string serviceName) => CoreProtectedServices.Contains(serviceName);

        public IReadOnlyList<ServiceInspection> ListServices()
        {
            var results = new List<ServiceInspection>();
            try
            {
                foreach (var sc in ServiceController.GetServices())
                {
                    using (sc)
                    {
                        try
                        {
                            string name = sc.ServiceName;
                            bool isCore = CoreProtectedServices.Contains(name);
                            string tag = isCore
                                ? "CoreDoNotTouch"
                                : (SafeOptionalServices.Contains(name) ? "SafeToDisable" : "Review");

                            results.Add(new ServiceInspection
                            {
                                ServiceName = name,
                                DisplayName = sc.DisplayName,
                                StartType = sc.StartType,
                                Status = sc.Status,
                                Description = ReadServiceDescription(name),
                                DependentServices = sc.DependentServices.Select(d => d.ServiceName).ToArray(),
                                IsProtectedCore = isCore,
                                SafetyTag = tag
                            });
                        }
                        catch
                        {
                            // Skip inaccessible per-session or protected PPL entries cleanly.
                        }
                    }
                }
            }
            catch
            {
                // Ignore enumeration error.
            }

            return results
                .OrderBy(s => s.SafetyTag == "SafeToDisable" ? 0 : s.SafetyTag == "Review" ? 1 : 2)
                .ThenBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public ServiceInspection? InspectService(string serviceName)
        {
            if (string.IsNullOrWhiteSpace(serviceName)) return null;
            try
            {
                using var sc = new ServiceController(serviceName);
                var status = sc.Status;
                var startType = sc.StartType;
                bool isCore = CoreProtectedServices.Contains(serviceName);
                return new ServiceInspection
                {
                    ServiceName = sc.ServiceName,
                    DisplayName = sc.DisplayName,
                    StartType = startType,
                    Status = status,
                    Description = ReadServiceDescription(serviceName),
                    DependentServices = sc.DependentServices.Select(d => d.ServiceName).ToArray(),
                    IsProtectedCore = isCore,
                    SafetyTag = isCore ? "CoreDoNotTouch" : (SafeOptionalServices.Contains(serviceName) ? "SafeToDisable" : "Review")
                };
            }
            catch
            {
                return null;
            }
        }

        public IReadOnlyList<string> GetActiveDependents(string serviceName)
        {
            try
            {
                using var sc = new ServiceController(serviceName);
                return sc.DependentServices
                    .Where(d => d.Status == ServiceControllerStatus.Running || d.StartType != ServiceStartMode.Disabled)
                    .Select(d => $"{d.DisplayName} ({d.ServiceName})")
                    .ToList();
            }
            catch
            {
                return Array.Empty<string>();
            }
        }

        public bool SetStartType(string serviceName, ServiceStartMode startMode, out string? error, bool allowProtectedOverride = false)
        {
            error = null;
            if (!allowProtectedOverride && CoreProtectedServices.Contains(serviceName))
            {
                error = $"Service '{serviceName}' is marked Core Protected and cannot be disabled.";
                return false;
            }

            IntPtr scm = NativeMethods.OpenSCManagerW(null, null, NativeMethods.SC_MANAGER_CONNECT);
            if (scm == IntPtr.Zero)
            {
                error = $"OpenSCManagerW failed (Win32={Marshal.GetLastWin32Error()}).";
                return false;
            }

            try
            {
                IntPtr svc = NativeMethods.OpenServiceW(scm, serviceName, NativeMethods.SERVICE_CHANGE_CONFIG | NativeMethods.SERVICE_QUERY_STATUS);
                if (svc == IntPtr.Zero)
                {
                    error = $"OpenServiceW('{serviceName}') failed (Win32={Marshal.GetLastWin32Error()}).";
                    return false;
                }

                try
                {
                    bool ok = NativeMethods.ChangeServiceConfigW(
                        svc,
                        NativeMethods.SERVICE_NO_CHANGE,
                        (uint)startMode,
                        NativeMethods.SERVICE_NO_CHANGE,
                        null, null, IntPtr.Zero, null, null, null, null);
                    if (!ok)
                    {
                        error = $"ChangeServiceConfigW failed (Win32={Marshal.GetLastWin32Error()}).";
                    }
                    return ok;
                }
                finally
                {
                    NativeMethods.CloseServiceHandle(svc);
                }
            }
            finally
            {
                NativeMethods.CloseServiceHandle(scm);
            }
        }

        public bool TryStopService(string serviceName, out string? error)
        {
            error = null;
            if (CoreProtectedServices.Contains(serviceName))
            {
                error = $"Service '{serviceName}' is Core Protected.";
                return false;
            }

            try
            {
                using var sc = new ServiceController(serviceName);
                if (sc.Status == ServiceControllerStatus.Stopped || sc.Status == ServiceControllerStatus.StopPending)
                {
                    return true;
                }
                if (!sc.CanStop)
                {
                    error = $"Service '{serviceName}' does not accept stop commands right now.";
                    return false;
                }
                sc.Stop();
                sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(8));
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public bool TryStartService(string serviceName, out string? error)
        {
            error = null;
            try
            {
                using var sc = new ServiceController(serviceName);
                if (sc.Status == ServiceControllerStatus.Running) return true;
                sc.Start();
                sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(8));
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public IReadOnlyList<ScheduledTaskInspection> ListKnownTelemetryTasks()
        {
            var list = new List<ScheduledTaskInspection>();
            foreach (string path in KnownTelemetryTaskPaths)
            {
                var info = InspectScheduledTask(path);
                if (info != null) list.Add(info);
            }
            return list;
        }

        public ScheduledTaskInspection? InspectScheduledTask(string fullTaskPath)
        {
            if (string.IsNullOrWhiteSpace(fullTaskPath)) return null;
            try
            {
                var taskServiceType = Type.GetTypeFromProgID("Schedule.Service");
                if (taskServiceType == null) return null;
                dynamic service = Activator.CreateInstance(taskServiceType)!;
                service.Connect();
                dynamic folder = service.GetFolder(@"\");
                string relative = fullTaskPath.StartsWith(@"\", StringComparison.Ordinal) ? fullTaskPath[1..] : fullTaskPath;
                dynamic task = folder.GetTask(relative);
                bool enabled = (bool)task.Enabled;
                int stateInt = (int)task.State;
                string name = System.IO.Path.GetFileName(fullTaskPath);
                string desc = string.Empty;
                try { desc = (string?)task.Definition?.RegistrationInfo?.Description ?? string.Empty; } catch { }

                return new ScheduledTaskInspection
                {
                    TaskPath = fullTaskPath,
                    Name = name,
                    Enabled = enabled,
                    State = stateInt switch { 1 => "Disabled", 2 => "Queued", 3 => "Ready", 4 => "Running", _ => "Unknown" },
                    Description = desc
                };
            }
            catch
            {
                return null;
            }
        }

        public bool SetScheduledTaskEnabled(string fullTaskPath, bool enabled, out string? error)
        {
            error = null;
            try
            {
                var taskServiceType = Type.GetTypeFromProgID("Schedule.Service");
                if (taskServiceType == null)
                {
                    error = "Task Scheduler COM service unavailable.";
                    return false;
                }
                dynamic service = Activator.CreateInstance(taskServiceType)!;
                service.Connect();
                dynamic folder = service.GetFolder(@"\");
                string relative = fullTaskPath.StartsWith(@"\", StringComparison.Ordinal) ? fullTaskPath[1..] : fullTaskPath;
                dynamic task = folder.GetTask(relative);
                task.Enabled = enabled;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static string ReadServiceDescription(string serviceName)
        {
            try
            {
                using var key = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)
                    .OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{serviceName}");
                return key?.GetValue("Description")?.ToString() ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }
    }
}
