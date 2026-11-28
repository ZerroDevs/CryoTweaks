using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace CryoTweaks.Services
{
    public sealed class UpdateBackupInfo
    {
        public string Version { get; set; } = "";
        public string Path { get; set; } = "";
        public DateTime CreatedUtc { get; set; }
        public Dictionary<string, string> Files { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public static class UpdateBackupService
    {
        private static string RollbackRoot => UpdateStorage.RollbackRoot;
        private static string ManifestPath => Path.Combine(RollbackRoot, "backup.json");

        public static void CreateBackup(string version)
        {
            UpdateStorage.EnsureRollbackRoot();
            string safeVersion = new string(version.Where(c => char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_').ToArray());
            if (string.IsNullOrWhiteSpace(safeVersion)) safeVersion = "backup";
            string backupPath = Path.Combine(RollbackRoot, $"{safeVersion}-{Guid.NewGuid():N}");

            try
            {
                UpdateStorage.SecureDirectory(backupPath);
                CopyDirectory(AppContext.BaseDirectory, backupPath);

                var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string file in Directory.EnumerateFiles(backupPath, "*", SearchOption.AllDirectories))
                {
                    string rel = Path.GetRelativePath(backupPath, file);
                    files[rel] = ComputeHash(file);
                }

                var info = new UpdateBackupInfo
                {
                    Version = version,
                    Path = backupPath,
                    CreatedUtc = DateTime.UtcNow,
                    Files = files
                };

                string tmp = ManifestPath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(info));
                File.Move(tmp, ManifestPath, true);

                foreach (string dir in Directory.GetDirectories(RollbackRoot))
                {
                    if (!string.Equals(Path.GetFullPath(dir), Path.GetFullPath(backupPath), StringComparison.OrdinalIgnoreCase))
                    {
                        try { Directory.Delete(dir, true); } catch { }
                    }
                }
            }
            catch
            {
                try { if (Directory.Exists(backupPath)) Directory.Delete(backupPath, true); } catch { }
                throw;
            }
        }

        public static UpdateBackupInfo? GetCurrent()
        {
            try
            {
                UpdateStorage.EnsureRollbackRoot();
                if (!File.Exists(ManifestPath)) return null;
                var info = JsonSerializer.Deserialize<UpdateBackupInfo>(File.ReadAllText(ManifestPath));
                if (info == null || string.IsNullOrWhiteSpace(info.Version) || string.IsNullOrWhiteSpace(info.Path) ||
                    !Directory.Exists(info.Path) || info.Files == null)
                {
                    return null;
                }
                string rootFull = Path.GetFullPath(RollbackRoot).TrimEnd('\\') + "\\";
                if (!Path.GetFullPath(info.Path).StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) return null;
                if (info.Files.Keys.Any(k => Path.IsPathRooted(k) || k.Contains("..", StringComparison.Ordinal))) return null;
                return info;
            }
            catch { return null; }
        }

        public static bool VerifyBackup(UpdateBackupInfo info)
        {
            if (info.Files.Count == 0) return false;
            foreach (var kv in info.Files)
            {
                string full = Path.Combine(info.Path, kv.Key);
                if (!File.Exists(full)) return false;
                if (!string.Equals(ComputeHash(full), kv.Value, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }

        public static long GetSizeBytes(UpdateBackupInfo info)
        {
            long sum = 0;
            foreach (var key in info.Files.Keys)
            {
                string full = Path.Combine(info.Path, key);
                if (File.Exists(full)) sum += new FileInfo(full).Length;
            }
            return sum;
        }

        public static void ClearBackup()
        {
            try
            {
                if (File.Exists(ManifestPath)) File.Delete(ManifestPath);
                if (Directory.Exists(RollbackRoot))
                {
                    foreach (string dir in Directory.GetDirectories(RollbackRoot))
                    {
                        try { Directory.Delete(dir, true); } catch { }
                    }
                }
            }
            catch { }
        }

        internal static string ComputeHash(string filePath)
        {
            using var stream = File.OpenRead(filePath);
            return Convert.ToHexString(SHA256.HashData(stream));
        }

        private static void CopyDirectory(string source, string dest)
        {
            Directory.CreateDirectory(dest);
            foreach (string f in Directory.GetFiles(source))
            {
                File.Copy(f, Path.Combine(dest, Path.GetFileName(f)), true);
            }
            foreach (string d in Directory.GetDirectories(source))
            {
                CopyDirectory(d, Path.Combine(dest, Path.GetFileName(d)));
            }
        }
    }
}
