using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Security.Cryptography;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using CryoTweaks.Models;
using Microsoft.Win32;

namespace CryoTweaks.Services
{
    public interface IRegistryAccessor
    {
        (bool Existed, RegistryValueKind Kind, object? Value) ReadValue(string hive, string subKey, string? valueName);
        void WriteValue(string hive, string subKey, string? valueName, RegistryValueKind kind, object value);
        void DeleteValue(string hive, string subKey, string? valueName);
        void DeleteSubKeyTree(string hive, string subKey);
        IReadOnlyList<(string SubKey, string? ValueName, RegistryValueKind Kind, object? Value)> EnumerateSubKeyTree(string hive, string subKey);
        void EnsureSubKey(string hive, string subKey);
    }

    public sealed class WindowsRegistryAccessor : IRegistryAccessor
    {
        public (bool Existed, RegistryValueKind Kind, object? Value) ReadValue(string hive, string subKey, string? valueName)
        {
            using var baseKey = OpenBase(hive);
            using var key = baseKey.OpenSubKey(subKey, writable: false);
            if (key == null) return (false, RegistryValueKind.None, null);

            string targetName = valueName ?? string.Empty;
            string[] names = key.GetValueNames();
            bool exists = valueName == null
                ? key.GetValue(string.Empty, null) != null
                : names.Any(n => string.Equals(n, targetName, StringComparison.OrdinalIgnoreCase));

            if (!exists) return (false, RegistryValueKind.None, null);

            object? val = key.GetValue(targetName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (val == null) return (false, RegistryValueKind.None, null);
            RegistryValueKind kind = key.GetValueKind(targetName);
            return (true, kind, val);
        }

        public void WriteValue(string hive, string subKey, string? valueName, RegistryValueKind kind, object value)
        {
            using var baseKey = OpenBase(hive);
            using var key = baseKey.CreateSubKey(subKey, writable: true);
            key?.SetValue(valueName ?? string.Empty, value, kind);
        }

        public void DeleteValue(string hive, string subKey, string? valueName)
        {
            using var baseKey = OpenBase(hive);
            using var key = baseKey.OpenSubKey(subKey, writable: true);
            if (key == null) return;
            key.DeleteValue(valueName ?? string.Empty, throwOnMissingValue: false);
        }

        public void DeleteSubKeyTree(string hive, string subKey)
        {
            using var baseKey = OpenBase(hive);
            baseKey.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);
        }

        public void EnsureSubKey(string hive, string subKey)
        {
            using var baseKey = OpenBase(hive);
            using var _ = baseKey.CreateSubKey(subKey, writable: true);
        }

        public IReadOnlyList<(string SubKey, string? ValueName, RegistryValueKind Kind, object? Value)> EnumerateSubKeyTree(string hive, string subKey)
        {
            var list = new List<(string SubKey, string? ValueName, RegistryValueKind Kind, object? Value)>();
            try
            {
                using var baseKey = OpenBase(hive);
                CollectSubKeyTree(baseKey, subKey, list);
            }
            catch
            {
                // Ignore inaccessible registry branch.
            }
            return list;
        }

        private static void CollectSubKeyTree(
            RegistryKey baseKey,
            string subKey,
            List<(string SubKey, string? ValueName, RegistryValueKind Kind, object? Value)> sink)
        {
            using var key = baseKey.OpenSubKey(subKey, writable: false);
            if (key == null) return;

            string[] valueNames = key.GetValueNames();
            if (valueNames.Length == 0)
            {
                sink.Add((subKey, null, RegistryValueKind.None, null));
            }
            else
            {
                foreach (string name in valueNames)
                {
                    object? val = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    RegistryValueKind kind = key.GetValueKind(name);
                    sink.Add((subKey, string.IsNullOrEmpty(name) ? null : name, kind, val));
                }
            }

            foreach (string child in key.GetSubKeyNames())
            {
                CollectSubKeyTree(baseKey, $@"{subKey}\{child}", sink);
            }
        }

        private static RegistryKey OpenBase(string hive)
        {
            RegistryHive regHive = hive.Trim().ToUpperInvariant() switch
            {
                "HKCU" or "HKEY_CURRENT_USER" => RegistryHive.CurrentUser,
                "HKCR" or "HKEY_CLASSES_ROOT" => RegistryHive.ClassesRoot,
                "HKU" or "HKEY_USERS" => RegistryHive.Users,
                _ => RegistryHive.LocalMachine
            };
            return RegistryKey.OpenBaseKey(regHive, RegistryView.Registry64);
        }
    }

    /// <summary>
    /// Captures binary-exact pre-change Registry/Service/Task baselines and performs true rollback & .reg v5 export.
    /// </summary>
    public sealed class SnapshotService
    {
        public static SnapshotService Instance { get; } = new(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "CryoTweaks", "Snapshots"),
            new WindowsRegistryAccessor());

        private readonly string _snapshotsDir;
        private readonly IRegistryAccessor _registry;
        private readonly object _lock = new();
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        public SnapshotService(string snapshotsDir, IRegistryAccessor registry)
        {
            _snapshotsDir = snapshotsDir;
            _registry = registry;
            Directory.CreateDirectory(_snapshotsDir);
        }

        public IRegistryAccessor RegistryAccessor => _registry;

        public string SnapshotsDirectory => _snapshotsDir;

        public SystemSnapshot Capture(
            string label,
            string triggerSource,
            IEnumerable<(string Hive, string SubKey, string? ValueName)> registryTargets,
            IEnumerable<string>? serviceNames = null,
            IEnumerable<string>? taskPaths = null,
            string? tweakOrPresetId = null)
        {
            var metrics = SystemMetricsService.Capture();
            var snapshot = new SystemSnapshot
            {
                SnapshotId = DateTime.UtcNow.ToString("yyyyMMddHHmmss") + "_" + Guid.NewGuid().ToString("N")[..6],
                CreatedUtc = DateTime.UtcNow,
                Label = label,
                TriggerSource = triggerSource,
                TweakOrPresetId = tweakOrPresetId,
                OsBuild = $"{metrics.ProductName} ({metrics.EditionId}) Build {metrics.BuildNumber}"
            };

            var seenReg = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (hive, subKey, valueName) in registryTargets)
            {
                string keyId = $"{hive}|{subKey}|{valueName ?? ""}";
                if (!seenReg.Add(keyId)) continue;

                var (existed, kind, val) = _registry.ReadValue(hive, subKey, valueName);
                snapshot.RegistryEntries.Add(new RegistrySnapshotEntry
                {
                    Hive = hive,
                    SubKey = subKey,
                    ValueName = valueName,
                    ExistedBefore = existed,
                    ValueKind = kind.ToString(),
                    SerializedValue = SerializeValue(kind, val)
                });
            }

            if (serviceNames != null)
            {
                foreach (string svcName in serviceNames.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    var state = ServicesManagerService.Instance.InspectService(svcName);
                    snapshot.ServiceEntries.Add(new ServiceSnapshotEntry
                    {
                        ServiceName = svcName,
                        DisplayName = state?.DisplayName ?? svcName,
                        ExistedBefore = state != null,
                        StartTypeBefore = (int)(state?.StartType ?? ServiceStartMode.Manual),
                        WasRunning = state?.IsRunning ?? false
                    });
                }
            }

            if (taskPaths != null)
            {
                foreach (string taskPath in taskPaths.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    var taskInfo = ServicesManagerService.Instance.InspectScheduledTask(taskPath);
                    snapshot.ScheduledTaskEntries.Add(new ScheduledTaskSnapshotEntry
                    {
                        TaskPath = taskPath,
                        ExistedBefore = taskInfo != null,
                        WasEnabled = taskInfo?.Enabled ?? false
                    });
                }
            }

            snapshot.ChecksumSha256 = ComputeChecksum(snapshot);
            Save(snapshot);
            return snapshot;
        }

        public void Save(SystemSnapshot snapshot)
        {
            lock (_lock)
            {
                Directory.CreateDirectory(_snapshotsDir);
                snapshot.ChecksumSha256 = ComputeChecksum(snapshot);
                string path = Path.Combine(_snapshotsDir, $"{snapshot.SnapshotId}.json");
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(snapshot, JsonOptions), new UTF8Encoding(false));
                File.Move(tmp, path, overwrite: true);
            }
        }

        public IReadOnlyList<SystemSnapshot> ListSnapshots()
        {
            lock (_lock)
            {
                if (!Directory.Exists(_snapshotsDir)) return Array.Empty<SystemSnapshot>();
                var list = new List<SystemSnapshot>();
                foreach (string file in Directory.GetFiles(_snapshotsDir, "*.json"))
                {
                    try
                    {
                        var snap = JsonSerializer.Deserialize<SystemSnapshot>(File.ReadAllText(file, Encoding.UTF8));
                        if (snap != null) list.Add(snap);
                    }
                    catch
                    {
                        // Skip malformed snapshot.
                    }
                }
                return list.OrderByDescending(s => s.CreatedUtc).ToList();
            }
        }

        public SystemSnapshot? LoadSnapshot(string snapshotId)
        {
            lock (_lock)
            {
                string path = Path.Combine(_snapshotsDir, $"{snapshotId}.json");
                if (!File.Exists(path)) return null;
                var snap = JsonSerializer.Deserialize<SystemSnapshot>(File.ReadAllText(path, Encoding.UTF8));
                if (snap == null) return null;
                string expected = ComputeChecksum(snap);
                if (!string.IsNullOrEmpty(snap.ChecksumSha256) &&
                    !string.Equals(snap.ChecksumSha256, expected, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"Snapshot '{snapshotId}' failed SHA-256 integrity verification.");
                }
                return snap;
            }
        }

        public SnapshotRestoreResult Restore(string snapshotId)
        {
            var snap = LoadSnapshot(snapshotId)
                ?? throw new FileNotFoundException($"Snapshot '{snapshotId}' was not found.");
            return Restore(snap);
        }

        public SnapshotRestoreResult Restore(SystemSnapshot snap)
        {
            int regRestored = 0;
            int regDeleted = 0;
            int svcRestored = 0;
            int tasksRestored = 0;
            var warnings = new List<string>();
            bool reboot = false;

            foreach (var entry in snap.RegistryEntries)
            {
                try
                {
                    if (!entry.ExistedBefore)
                    {
                        _registry.DeleteValue(entry.Hive, entry.SubKey, entry.ValueName);
                        regDeleted++;
                    }
                    else
                    {
                        if (!Enum.TryParse<RegistryValueKind>(entry.ValueKind, out var kind))
                        {
                            kind = RegistryValueKind.String;
                        }
                        object? val = DeserializeValue(kind, entry.SerializedValue);
                        if (val != null)
                        {
                            _registry.WriteValue(entry.Hive, entry.SubKey, entry.ValueName, kind, val);
                            regRestored++;
                        }
                    }
                    if (entry.Hive.Equals("HKLM", StringComparison.OrdinalIgnoreCase))
                    {
                        reboot = true;
                    }
                }
                catch (Exception ex)
                {
                    warnings.Add($"Registry {entry.Hive}\\{entry.SubKey}\\{entry.ValueName}: {ex.Message}");
                }
            }

            foreach (var svc in snap.ServiceEntries)
            {
                if (!svc.ExistedBefore) continue;
                try
                {
                    var mode = (ServiceStartMode)svc.StartTypeBefore;
                    if (ServicesManagerService.Instance.SetStartType(svc.ServiceName, mode, out string? err))
                    {
                        svcRestored++;
                        if (svc.WasRunning && mode != ServiceStartMode.Disabled)
                        {
                            ServicesManagerService.Instance.TryStartService(svc.ServiceName, out _);
                        }
                    }
                    else if (!string.IsNullOrEmpty(err))
                    {
                        warnings.Add($"Service {svc.ServiceName}: {err}");
                    }
                }
                catch (Exception ex)
                {
                    warnings.Add($"Service {svc.ServiceName}: {ex.Message}");
                }
            }

            foreach (var task in snap.ScheduledTaskEntries)
            {
                if (!task.ExistedBefore) continue;
                try
                {
                    if (ServicesManagerService.Instance.SetScheduledTaskEnabled(task.TaskPath, task.WasEnabled, out string? err))
                    {
                        tasksRestored++;
                    }
                    else if (!string.IsNullOrEmpty(err))
                    {
                        warnings.Add($"Task {task.TaskPath}: {err}");
                    }
                }
                catch (Exception ex)
                {
                    warnings.Add($"Task {task.TaskPath}: {ex.Message}");
                }
            }

            ActivityLogService.Instance.Log(
                "Snapshot",
                $"Restored snapshot '{snap.Label}' ({regRestored} written, {regDeleted} removed, {svcRestored} services, {tasksRestored} tasks).",
                warnings.Count == 0 ? ActivitySeverity.Success : ActivitySeverity.Warning);

            return new SnapshotRestoreResult
            {
                Success = warnings.Count == 0,
                RegistryRestored = regRestored,
                RegistryDeleted = regDeleted,
                ServicesRestored = svcRestored,
                TasksRestored = tasksRestored,
                RebootRecommended = reboot,
                Warnings = warnings
            };
        }

        public bool DeleteSnapshot(string snapshotId)
        {
            lock (_lock)
            {
                string path = Path.Combine(_snapshotsDir, $"{snapshotId}.json");
                if (!File.Exists(path)) return false;
                File.Delete(path);
                return true;
            }
        }

        public string ExportToRegFile(SystemSnapshot snapshot, string destinationPath)
        {
            string header = $"CryoTweaks Snapshot: {snapshot.Label} ({snapshot.SnapshotId})\r\n; Created UTC: {snapshot.CreatedUtc:O}";
            string content = BuildRegFileContent(header, snapshot.RegistryEntries);
            File.WriteAllText(destinationPath, content, new UnicodeEncoding(false, true));
            return destinationPath;
        }

        public static string BuildRegFileContent(string headerComment, IEnumerable<RegistrySnapshotEntry> entries)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Windows Registry Editor Version 5.00");
            if (!string.IsNullOrWhiteSpace(headerComment))
            {
                sb.AppendLine($"; {headerComment}");
            }
            sb.AppendLine();

            foreach (var group in entries.GroupBy(e => $"{NormalizeFullHive(e.Hive)}\\{e.SubKey}"))
            {
                sb.AppendLine($"[{group.Key}]");
                foreach (var entry in group)
                {
                    if (entry.ExistedBefore && string.Equals(entry.ValueKind, "None", StringComparison.OrdinalIgnoreCase) && entry.SerializedValue == null)
                    {
                        continue;
                    }

                    string valName = string.IsNullOrEmpty(entry.ValueName)
                        ? "@"
                        : $"\"{EscapeRegString(entry.ValueName)}\"";

                    if (!entry.ExistedBefore)
                    {
                        sb.AppendLine($"{valName}=-");
                        continue;
                    }

                    if (!Enum.TryParse<RegistryValueKind>(entry.ValueKind, out var kind) || kind == RegistryValueKind.None) continue;
                    string formatted = FormatRegExportValue(kind, entry.SerializedValue);
                    sb.AppendLine($"{valName}={formatted}");
                }
                sb.AppendLine();
            }

            return sb.ToString();
        }

        public static bool TryCreateSystemRestorePoint(string description, out string message)
        {
            try
            {
                using var scope = new ManagementClass(@"\\.\root\default", "SystemRestore", new ObjectGetOptions());
                using var inParams = scope.GetMethodParameters("CreateRestorePoint");
                inParams["Description"] = description;
                inParams["RestorePointType"] = 12; // MODIFY_SETTINGS
                inParams["EventType"] = 100;       // BEGIN_SYSTEM_CHANGE
                using var outParams = scope.InvokeMethod("CreateRestorePoint", inParams, null);
                uint ret = outParams != null && outParams["ReturnValue"] != null
                    ? Convert.ToUInt32(outParams["ReturnValue"], CultureInfo.InvariantCulture)
                    : 1;
                if (ret == 0)
                {
                    message = "System Restore Point created.";
                    return true;
                }
                message = $"System Restore returned code {ret} (Protection may be disabled on C: or blocked by 24h cooldown).";
                return false;
            }
            catch (Exception ex)
            {
                message = $"System Restore unavailable: {ex.Message}";
                return false;
            }
        }

        private static string ComputeChecksum(SystemSnapshot snap)
        {
            var clone = new SystemSnapshot
            {
                SnapshotId = snap.SnapshotId,
                CreatedUtc = snap.CreatedUtc,
                Label = snap.Label,
                TriggerSource = snap.TriggerSource,
                TweakOrPresetId = snap.TweakOrPresetId,
                OsBuild = snap.OsBuild,
                ChecksumSha256 = string.Empty,
                RegistryEntries = snap.RegistryEntries,
                ServiceEntries = snap.ServiceEntries,
                ScheduledTaskEntries = snap.ScheduledTaskEntries
            };
            byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(clone));
            return Convert.ToHexString(SHA256.HashData(bytes));
        }

        public static string? SerializeValue(RegistryValueKind kind, object? value)
        {
            if (value == null) return null;
            return kind switch
            {
                RegistryValueKind.DWord => Convert.ToInt32(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
                RegistryValueKind.QWord => Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
                RegistryValueKind.Binary when value is byte[] bytes => Convert.ToBase64String(bytes),
                RegistryValueKind.MultiString when value is string[] arr => JsonSerializer.Serialize(arr),
                _ => value.ToString()
            };
        }

        public static object? DeserializeValue(RegistryValueKind kind, string? serialized)
        {
            if (serialized == null) return null;
            return kind switch
            {
                RegistryValueKind.DWord => int.Parse(serialized, CultureInfo.InvariantCulture),
                RegistryValueKind.QWord => long.Parse(serialized, CultureInfo.InvariantCulture),
                RegistryValueKind.Binary => Convert.FromBase64String(serialized),
                RegistryValueKind.MultiString => JsonSerializer.Deserialize<string[]>(serialized) ?? Array.Empty<string>(),
                _ => serialized
            };
        }

        private static string NormalizeFullHive(string hive) => hive.Trim().ToUpperInvariant() switch
        {
            "HKCU" or "HKEY_CURRENT_USER" => "HKEY_CURRENT_USER",
            "HKCR" or "HKEY_CLASSES_ROOT" => "HKEY_CLASSES_ROOT",
            _ => "HKEY_LOCAL_MACHINE"
        };

        private static string EscapeRegString(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

        private static string FormatRegExportValue(RegistryValueKind kind, string? serialized)
        {
            if (serialized == null) return "\"\"";
            return kind switch
            {
                RegistryValueKind.DWord => $"dword:{unchecked((uint)int.Parse(serialized, CultureInfo.InvariantCulture)):x8}",
                RegistryValueKind.Binary => "hex:" + string.Join(",", Convert.FromBase64String(serialized).Select(b => b.ToString("x2", CultureInfo.InvariantCulture))),
                RegistryValueKind.QWord => "hex(b):" + string.Join(",", BitConverter.GetBytes(long.Parse(serialized, CultureInfo.InvariantCulture)).Select(b => b.ToString("x2", CultureInfo.InvariantCulture))),
                RegistryValueKind.ExpandString => "hex(2):" + string.Join(",", Encoding.Unicode.GetBytes(serialized + "\0").Select(b => b.ToString("x2", CultureInfo.InvariantCulture))),
                RegistryValueKind.MultiString => "hex(7):" + string.Join(",", Encoding.Unicode.GetBytes(string.Join("\0", JsonSerializer.Deserialize<string[]>(serialized) ?? Array.Empty<string>()) + "\0\0").Select(b => b.ToString("x2", CultureInfo.InvariantCulture))),
                _ => $"\"{EscapeRegString(serialized)}\""
            };
        }
    }
}
