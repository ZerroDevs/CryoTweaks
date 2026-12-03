using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using CryoTweaks.Models;
using Microsoft.Win32;

namespace CryoTweaks.Services
{
    public sealed class QuarantineExecutionReport
    {
        public string? SessionId { get; init; }
        public int RemovedCount { get; init; }
        public int QuarantinedFiles { get; init; }
        public List<string> Errors { get; init; } = new();
    }

    /// <summary>
    /// Reversible Quarantine staging engine for deleted leftover files, folders, and Registry keys.
    /// </summary>
    public sealed class QuarantineService
    {
        public static QuarantineService Instance { get; } = new(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "CryoTweaks", "Quarantine"));

        private readonly string _quarantineRoot;
        private readonly object _lock = new();
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        public QuarantineService(string quarantineRoot)
        {
            _quarantineRoot = quarantineRoot;
            Directory.CreateDirectory(_quarantineRoot);
        }

        public string QuarantineRoot => _quarantineRoot;

        public QuarantineExecutionReport RemoveLeftovers(
            string programName,
            string publisher,
            IEnumerable<LeftoverItem> selectedItems,
            bool useQuarantine,
            SnapshotService? snapshotService = null)
        {
            var items = selectedItems.Where(i => i.IsSelected).ToList();
            if (items.Count == 0)
            {
                return new QuarantineExecutionReport();
            }

            string sessionId = DateTime.UtcNow.ToString("yyyyMMddHHmmss") + "_" + Guid.NewGuid().ToString("N")[..6];
            string sessionDir = Path.Combine(_quarantineRoot, sessionId);
            var session = new QuarantineSession
            {
                SessionId = sessionId,
                CreatedUtc = DateTime.UtcNow,
                ProgramName = programName,
                Publisher = publisher
            };

            if (useQuarantine)
            {
                Directory.CreateDirectory(sessionDir);
            }

            var errors = new List<string>();
            int removed = 0;
            int quarantinedCount = 0;
            var regAcc = (snapshotService ?? SnapshotService.Instance).RegistryAccessor;

            foreach (var item in items)
            {
                try
                {
                    if (item.Kind == LeftoverItemKind.Directory || item.Kind == LeftoverItemKind.File || item.Kind == LeftoverItemKind.Shortcut)
                    {
                        bool isDir = Directory.Exists(item.PathOrKey);
                        bool isFile = File.Exists(item.PathOrKey);
                        if (!isDir && !isFile) continue;

                        if (useQuarantine)
                        {
                            string safeName = $"{quarantinedCount:000}_{Path.GetFileName(item.PathOrKey.TrimEnd('\\'))}";
                            if (string.IsNullOrWhiteSpace(safeName)) safeName = $"item_{quarantinedCount:000}";
                            string dest = Path.Combine(sessionDir, safeName);

                            if (isDir)
                            {
                                MoveOrCopyDirectory(item.PathOrKey, dest);
                            }
                            else
                            {
                                File.Copy(item.PathOrKey, dest, overwrite: true);
                                File.Delete(item.PathOrKey);
                            }

                            session.Files.Add(new QuarantinedFileRecord
                            {
                                OriginalPath = item.PathOrKey,
                                StoredRelativePath = safeName,
                                WasDirectory = isDir,
                                SizeBytes = item.SizeBytes
                            });
                            session.TotalOriginalBytes += Math.Max(0, item.SizeBytes);
                            quarantinedCount++;
                        }
                        else
                        {
                            if (isDir) Directory.Delete(item.PathOrKey, recursive: true);
                            else File.Delete(item.PathOrKey);
                        }
                        removed++;
                    }
                    else if (item.Kind == LeftoverItemKind.RegistryKey &&
                             !string.IsNullOrWhiteSpace(item.RegistryHive) &&
                             !string.IsNullOrWhiteSpace(item.RegistrySubKey))
                    {
                        if (item.PathOrKey.Contains("::", StringComparison.Ordinal))
                        {
                            string valueName = item.PathOrKey.Split("::", 2)[1];
                            if (useQuarantine)
                            {
                                var (existed, kind, val) = regAcc.ReadValue(item.RegistryHive, item.RegistrySubKey, valueName);
                                if (existed)
                                {
                                    session.RegistryEntries.Add(new RegistrySnapshotEntry
                                    {
                                        Hive = item.RegistryHive,
                                        SubKey = item.RegistrySubKey,
                                        ValueName = valueName,
                                        ExistedBefore = true,
                                        ValueKind = kind.ToString(),
                                        SerializedValue = SnapshotService.SerializeValue(kind, val)
                                    });
                                }
                            }
                            regAcc.DeleteValue(item.RegistryHive, item.RegistrySubKey, valueName);
                        }
                        else
                        {
                            if (useQuarantine)
                            {
                                var captured = regAcc.EnumerateSubKeyTree(item.RegistryHive, item.RegistrySubKey);
                                session.DeletedSubKeyRoots.Add($"{item.RegistryHive}|{item.RegistrySubKey}");
                                foreach (var (subKey, valueName, kind, val) in captured)
                                {
                                    session.RegistryEntries.Add(new RegistrySnapshotEntry
                                    {
                                        Hive = item.RegistryHive,
                                        SubKey = subKey,
                                        ValueName = valueName,
                                        ExistedBefore = true,
                                        ValueKind = kind.ToString(),
                                        SerializedValue = SnapshotService.SerializeValue(kind, val)
                                    });
                                }
                            }
                            regAcc.DeleteSubKeyTree(item.RegistryHive, item.RegistrySubKey);
                        }
                        removed++;
                    }
                    else if (item.Kind == LeftoverItemKind.Service)
                    {
                        string svcName = !string.IsNullOrWhiteSpace(item.RegistrySubKey)
                            ? Path.GetFileName(item.RegistrySubKey.TrimEnd('\\'))
                            : Path.GetFileName(item.PathOrKey.TrimEnd('\\'));
                        if (string.IsNullOrWhiteSpace(svcName) || ServicesManagerService.Instance.IsProtectedCoreService(svcName))
                        {
                            continue;
                        }

                        var inspected = ServicesManagerService.Instance.InspectService(svcName);
                        if (inspected != null)
                        {
                            if (useQuarantine)
                            {
                                session.ServiceEntries.Add(new ServiceSnapshotEntry
                                {
                                    ServiceName = svcName,
                                    DisplayName = inspected.DisplayName,
                                    ExistedBefore = true,
                                    StartTypeBefore = (int)inspected.StartType,
                                    WasRunning = inspected.IsRunning
                                });
                            }
                            ServicesManagerService.Instance.TryStopService(svcName, out _);
                            ServicesManagerService.Instance.SetStartType(svcName, ServiceStartMode.Disabled, out _);
                            removed++;
                        }
                    }
                    else if (item.Kind == LeftoverItemKind.ScheduledTask)
                    {
                        var taskInfo = ServicesManagerService.Instance.InspectScheduledTask(item.PathOrKey);
                        if (taskInfo != null)
                        {
                            if (useQuarantine)
                            {
                                session.ScheduledTaskEntries.Add(new ScheduledTaskSnapshotEntry
                                {
                                    TaskPath = item.PathOrKey,
                                    ExistedBefore = true,
                                    WasEnabled = taskInfo.Enabled
                                });
                            }
                            if (ServicesManagerService.Instance.SetScheduledTaskEnabled(item.PathOrKey, false, out string? taskErr))
                            {
                                removed++;
                            }
                            else if (!string.IsNullOrWhiteSpace(taskErr))
                            {
                                errors.Add($"{item.PathOrKey}: {taskErr}");
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    errors.Add($"{item.PathOrKey}: {ex.Message}");
                }
            }

            bool hasAnyQuarantinedData = session.Files.Count > 0 ||
                                         session.RegistryEntries.Count > 0 ||
                                         session.DeletedSubKeyRoots.Count > 0 ||
                                         session.ServiceEntries.Count > 0 ||
                                         session.ScheduledTaskEntries.Count > 0;

            if (useQuarantine && hasAnyQuarantinedData)
            {
                if (session.RegistryEntries.Count > 0)
                {
                    string regContent = SnapshotService.BuildRegFileContent(
                        $"CryoTweaks Quarantine Registry Backup for {programName} ({sessionId})",
                        session.RegistryEntries);
                    string regFile = Path.Combine(sessionDir, "registry-backup.reg");
                    File.WriteAllText(regFile, regContent, new UnicodeEncoding(false, true));
                    session.RegistryBackupFile = "registry-backup.reg";
                }

                lock (_lock)
                {
                    string manifestPath = Path.Combine(sessionDir, "manifest.json");
                    File.WriteAllText(manifestPath, JsonSerializer.Serialize(session, JsonOptions), new UTF8Encoding(false));
                }
            }
            else if (useQuarantine && Directory.Exists(sessionDir) && Directory.GetFileSystemEntries(sessionDir).Length == 0)
            {
                Directory.Delete(sessionDir, recursive: true);
            }

            ActivityLogService.Instance.Log(
                "Uninstaller",
                $"Cleaned {removed} leftovers for '{programName}' (quarantined files: {quarantinedCount}, reg entries: {session.RegistryEntries.Count}).",
                errors.Count == 0 ? ActivitySeverity.Success : ActivitySeverity.Warning);

            return new QuarantineExecutionReport
            {
                SessionId = useQuarantine && hasAnyQuarantinedData ? sessionId : null,
                RemovedCount = removed,
                QuarantinedFiles = quarantinedCount,
                Errors = errors
            };
        }

        public IReadOnlyList<QuarantineSession> ListSessions()
        {
            lock (_lock)
            {
                if (!Directory.Exists(_quarantineRoot)) return Array.Empty<QuarantineSession>();
                var list = new List<QuarantineSession>();
                foreach (string dir in Directory.GetDirectories(_quarantineRoot))
                {
                    string manifest = Path.Combine(dir, "manifest.json");
                    if (!File.Exists(manifest)) continue;
                    try
                    {
                        var s = JsonSerializer.Deserialize<QuarantineSession>(File.ReadAllText(manifest, Encoding.UTF8));
                        if (s != null) list.Add(s);
                    }
                    catch { }
                }
                return list.OrderByDescending(s => s.CreatedUtc).ToList();
            }
        }

        public (int RestoredCount, List<string> Errors) RestoreSession(string sessionId, SnapshotService? snapshotService = null)
        {
            string sessionDir = Path.Combine(_quarantineRoot, sessionId);
            string manifestPath = Path.Combine(sessionDir, "manifest.json");
            if (!File.Exists(manifestPath))
            {
                return (0, new List<string> { "Quarantine session manifest missing." });
            }

            var session = JsonSerializer.Deserialize<QuarantineSession>(File.ReadAllText(manifestPath, Encoding.UTF8));
            if (session == null) return (0, new List<string> { "Invalid manifest." });

            int restored = 0;
            var errors = new List<string>();
            var regAcc = (snapshotService ?? SnapshotService.Instance).RegistryAccessor;

            foreach (var rec in session.Files)
            {
                try
                {
                    string stored = Path.Combine(sessionDir, rec.StoredRelativePath);
                    string? parent = Path.GetDirectoryName(rec.OriginalPath);
                    if (!string.IsNullOrWhiteSpace(parent)) Directory.CreateDirectory(parent);

                    if (rec.WasDirectory && Directory.Exists(stored))
                    {
                        CopyDirectory(stored, rec.OriginalPath);
                        Directory.Delete(stored, recursive: true);
                        restored++;
                    }
                    else if (!rec.WasDirectory && File.Exists(stored))
                    {
                        File.Copy(stored, rec.OriginalPath, overwrite: true);
                        File.Delete(stored);
                        restored++;
                    }
                }
                catch (Exception ex)
                {
                    errors.Add($"{rec.OriginalPath}: {ex.Message}");
                }
            }

            foreach (string rootSpec in session.DeletedSubKeyRoots)
            {
                try
                {
                    var parts = rootSpec.Split('|', 2);
                    if (parts.Length == 2)
                    {
                        regAcc.EnsureSubKey(parts[0], parts[1]);
                    }
                }
                catch (Exception ex)
                {
                    errors.Add($"{rootSpec}: {ex.Message}");
                }
            }

            foreach (var entry in session.RegistryEntries)
            {
                try
                {
                    regAcc.EnsureSubKey(entry.Hive, entry.SubKey);
                    if (string.Equals(entry.ValueKind, "None", StringComparison.OrdinalIgnoreCase) && entry.SerializedValue == null)
                    {
                        restored++;
                        continue;
                    }

                    if (!Enum.TryParse<RegistryValueKind>(entry.ValueKind, out var kind))
                    {
                        kind = RegistryValueKind.String;
                    }
                    object? val = SnapshotService.DeserializeValue(kind, entry.SerializedValue);
                    if (val != null)
                    {
                        regAcc.WriteValue(entry.Hive, entry.SubKey, entry.ValueName, kind, val);
                        restored++;
                    }
                }
                catch (Exception ex)
                {
                    errors.Add($@"{entry.Hive}\{entry.SubKey}\{entry.ValueName}: {ex.Message}");
                }
            }

            foreach (var svc in session.ServiceEntries)
            {
                if (!svc.ExistedBefore) continue;
                try
                {
                    var mode = (ServiceStartMode)svc.StartTypeBefore;
                    if (ServicesManagerService.Instance.SetStartType(svc.ServiceName, mode, out string? svcErr))
                    {
                        restored++;
                        if (svc.WasRunning && mode != ServiceStartMode.Disabled)
                        {
                            ServicesManagerService.Instance.TryStartService(svc.ServiceName, out _);
                        }
                    }
                    else if (!string.IsNullOrWhiteSpace(svcErr))
                    {
                        errors.Add($"Service {svc.ServiceName}: {svcErr}");
                    }
                }
                catch (Exception ex)
                {
                    errors.Add($"Service {svc.ServiceName}: {ex.Message}");
                }
            }

            foreach (var task in session.ScheduledTaskEntries)
            {
                if (!task.ExistedBefore) continue;
                try
                {
                    if (ServicesManagerService.Instance.SetScheduledTaskEnabled(task.TaskPath, task.WasEnabled, out string? taskErr))
                    {
                        restored++;
                    }
                    else if (!string.IsNullOrWhiteSpace(taskErr))
                    {
                        errors.Add($"Task {task.TaskPath}: {taskErr}");
                    }
                }
                catch (Exception ex)
                {
                    errors.Add($"Task {task.TaskPath}: {ex.Message}");
                }
            }

            if (errors.Count == 0 && Directory.Exists(sessionDir))
            {
                try { Directory.Delete(sessionDir, recursive: true); } catch { }
            }

            return (restored, errors);
        }

        public int PurgeExpiredSessions(int retentionDays)
        {
            if (retentionDays < 0) return 0;
            DateTime cutoff = DateTime.UtcNow.AddDays(-retentionDays);
            int purged = 0;
            foreach (var s in ListSessions())
            {
                if (s.CreatedUtc < cutoff)
                {
                    if (PurgeSession(s.SessionId)) purged++;
                }
            }
            return purged;
        }

        public bool PurgeSession(string sessionId)
        {
            string dir = Path.Combine(_quarantineRoot, sessionId);
            if (!Directory.Exists(dir)) return false;
            Directory.Delete(dir, recursive: true);
            return true;
        }

        private static void MoveOrCopyDirectory(string source, string dest)
        {
            if (string.Equals(Path.GetPathRoot(source), Path.GetPathRoot(dest), StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    Directory.Move(source, dest);
                    return;
                }
                catch
                {
                    // Fall back to copy+delete across junctions or locked leaves.
                }
            }

            CopyDirectory(source, dest);
            Directory.Delete(source, recursive: true);
        }

        private static void CopyDirectory(string source, string dest)
        {
            Directory.CreateDirectory(dest);
            foreach (string file in Directory.GetFiles(source))
            {
                File.Copy(file, Path.Combine(dest, Path.GetFileName(file)), overwrite: true);
            }
            foreach (string sub in Directory.GetDirectories(source))
            {
                CopyDirectory(sub, Path.Combine(dest, Path.GetFileName(sub)));
            }
        }
    }
}
