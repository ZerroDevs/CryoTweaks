using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using CryoTweaks.Models;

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
            var regBackupBuilder = new StringBuilder();
            regBackupBuilder.AppendLine("Windows Registry Editor Version 5.00");
            regBackupBuilder.AppendLine($"; CryoTweaks Pre-Cleanup Backup for {programName}");
            regBackupBuilder.AppendLine();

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
                        var regAcc = (snapshotService ?? SnapshotService.Instance).RegistryAccessor;
                        if (item.PathOrKey.Contains("::", StringComparison.Ordinal))
                        {
                            string valueName = item.PathOrKey.Split("::", 2)[1];
                            regBackupBuilder.AppendLine($"; Deleted value {item.RegistryHive}\\{item.RegistrySubKey}\\{valueName}");
                            regAcc.DeleteValue(item.RegistryHive, item.RegistrySubKey, valueName);
                        }
                        else
                        {
                            regBackupBuilder.AppendLine($"; Deleted key {item.RegistryHive}\\{item.RegistrySubKey}");
                            regAcc.DeleteSubKeyTree(item.RegistryHive, item.RegistrySubKey);
                        }
                        removed++;
                    }
                }
                catch (Exception ex)
                {
                    errors.Add($"{item.PathOrKey}: {ex.Message}");
                }
            }

            if (useQuarantine && (session.Files.Count > 0 || regBackupBuilder.Length > 100))
            {
                string regFile = Path.Combine(sessionDir, "registry-notes.reg");
                File.WriteAllText(regFile, regBackupBuilder.ToString(), new UnicodeEncoding(false, true));
                session.RegistryBackupFile = "registry-notes.reg";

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
                $"Cleaned {removed} leftovers for '{programName}' (quarantined: {quarantinedCount}).",
                errors.Count == 0 ? ActivitySeverity.Success : ActivitySeverity.Warning);

            return new QuarantineExecutionReport
            {
                SessionId = useQuarantine && quarantinedCount > 0 ? sessionId : null,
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

        public (int RestoredCount, List<string> Errors) RestoreSession(string sessionId)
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
