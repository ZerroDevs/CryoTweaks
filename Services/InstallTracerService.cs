using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using CryoTweaks.Models;
using Microsoft.Win32;

namespace CryoTweaks.Services
{
    public sealed class InstallTraceBaseline
    {
        public DateTime StartedUtc { get; init; } = DateTime.UtcNow;
        public string Label { get; init; } = string.Empty;
        public string[] MonitoredRoots { get; init; } = Array.Empty<string>();
        public HashSet<string> PreDirectories { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> PreHkcuUninstall { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> PreHklmUninstall { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> PreHklm32Uninstall { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> PreHkcuSoftware { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> PreHklmSoftware { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> PreHklm32Software { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class InstallTraceRecord
    {
        public string TraceId { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public DateTime CapturedUtc { get; set; } = DateTime.UtcNow;
        public List<string> CreatedDirectories { get; set; } = new();
        public List<string> CreatedRegistryKeys { get; set; } = new();
    }

    /// <summary>
    /// Pre/Post installer tracer recording exact new folders and Software/Uninstall Registry keys created during setup.
    /// </summary>
    public sealed class InstallTracerService
    {
        public static InstallTracerService Instance { get; } = new(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "CryoTweaks", "InstallTraces"));

        private readonly string _tracesDir;
        private InstallTraceBaseline? _activeBaseline;

        public InstallTracerService(string tracesDir)
        {
            _tracesDir = tracesDir;
            Directory.CreateDirectory(_tracesDir);
        }

        public bool IsTracing => _activeBaseline != null;

        public InstallTraceBaseline StartTrace(string label, IEnumerable<string>? customRoots = null)
        {
            string[] roots = (customRoots ?? new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
            }).Where(p => !string.IsNullOrWhiteSpace(p) && Directory.Exists(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

            bool trackDefaultRegistry = customRoots == null;
            var baseline = new InstallTraceBaseline
            {
                StartedUtc = DateTime.UtcNow,
                Label = string.IsNullOrWhiteSpace(label) ? $"Trace_{DateTime.Now:HHmmss}" : label.Trim(),
                MonitoredRoots = roots,
                PreDirectories = CaptureTopLevelDirs(roots),
                PreHkcuUninstall = trackDefaultRegistry ? CaptureSubKeys(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall") : new(StringComparer.OrdinalIgnoreCase),
                PreHklmUninstall = trackDefaultRegistry ? CaptureSubKeys(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall") : new(StringComparer.OrdinalIgnoreCase),
                PreHklm32Uninstall = trackDefaultRegistry ? CaptureSubKeys(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall") : new(StringComparer.OrdinalIgnoreCase),
                PreHkcuSoftware = trackDefaultRegistry ? CaptureSubKeys(RegistryHive.CurrentUser, "Software") : new(StringComparer.OrdinalIgnoreCase),
                PreHklmSoftware = trackDefaultRegistry ? CaptureSubKeys(RegistryHive.LocalMachine, "SOFTWARE") : new(StringComparer.OrdinalIgnoreCase),
                PreHklm32Software = trackDefaultRegistry ? CaptureSubKeys(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node") : new(StringComparer.OrdinalIgnoreCase)
            };

            _activeBaseline = baseline;
            return baseline;
        }

        public InstallTraceRecord StopAndSaveDiff(bool includeRegistry = true)
        {
            var pre = _activeBaseline ?? throw new InvalidOperationException("No active install trace.");
            _activeBaseline = null;

            var postDirs = CaptureTopLevelDirs(pre.MonitoredRoots);
            var createdDirs = postDirs.Except(pre.PreDirectories, StringComparer.OrdinalIgnoreCase)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var createdKeys = new List<string>();
            if (includeRegistry)
            {
                foreach (string k in CaptureSubKeys(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall").Except(pre.PreHkcuUninstall))
                {
                    createdKeys.Add($@"HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\{k}");
                }
                foreach (string k in CaptureSubKeys(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall").Except(pre.PreHklmUninstall))
                {
                    createdKeys.Add($@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{k}");
                }
                foreach (string k in CaptureSubKeys(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall").Except(pre.PreHklm32Uninstall))
                {
                    createdKeys.Add($@"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\{k}");
                }
                foreach (string k in CaptureSubKeys(RegistryHive.CurrentUser, "Software").Except(pre.PreHkcuSoftware))
                {
                    createdKeys.Add($@"HKCU\Software\{k}");
                }
                foreach (string k in CaptureSubKeys(RegistryHive.LocalMachine, "SOFTWARE").Except(pre.PreHklmSoftware))
                {
                    createdKeys.Add($@"HKLM\SOFTWARE\{k}");
                }
                foreach (string k in CaptureSubKeys(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node").Except(pre.PreHklm32Software))
                {
                    createdKeys.Add($@"HKLM\SOFTWARE\WOW6432Node\{k}");
                }
            }

            var rec = new InstallTraceRecord
            {
                TraceId = DateTime.UtcNow.ToString("yyyyMMddHHmmss") + "_" + Guid.NewGuid().ToString("N")[..6],
                Label = pre.Label,
                CapturedUtc = DateTime.UtcNow,
                CreatedDirectories = createdDirs,
                CreatedRegistryKeys = createdKeys
            };

            string path = Path.Combine(_tracesDir, $"{rec.TraceId}.json");
            File.WriteAllText(path, JsonSerializer.Serialize(rec, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
            ActivityLogService.Instance.Log("Tracer", $"Captured install trace '{rec.Label}' (+{createdDirs.Count} dirs, +{createdKeys.Count} keys).", ActivitySeverity.Success);
            return rec;
        }

        public IReadOnlyList<InstallTraceRecord> ListTraces()
        {
            if (!Directory.Exists(_tracesDir)) return Array.Empty<InstallTraceRecord>();
            var list = new List<InstallTraceRecord>();
            foreach (string f in Directory.GetFiles(_tracesDir, "*.json"))
            {
                try
                {
                    var rec = JsonSerializer.Deserialize<InstallTraceRecord>(File.ReadAllText(f, Encoding.UTF8));
                    if (rec != null) list.Add(rec);
                }
                catch { }
            }
            return list.OrderByDescending(r => r.CapturedUtc).ToList();
        }

        public bool DeleteTrace(string traceId)
        {
            if (string.IsNullOrWhiteSpace(traceId)) return false;
            string path = Path.Combine(_tracesDir, $"{traceId}.json");
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }

        public InstallTraceRecord? FindMatchingTrace(InstalledProgramEntry target, IReadOnlyList<InstallTraceRecord>? traces = null)
        {
            var pool = traces ?? ListTraces();
            if (pool.Count == 0) return null;

            if (!string.IsNullOrWhiteSpace(target.InstallLocation))
            {
                string normLoc = target.InstallLocation.TrimEnd('\\');
                var byDir = pool.FirstOrDefault(t => t.CreatedDirectories.Any(d =>
                    d.TrimEnd('\\').Equals(normLoc, StringComparison.OrdinalIgnoreCase) ||
                    normLoc.StartsWith(d.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)));
                if (byDir != null) return byDir;
            }

            if (!string.IsNullOrWhiteSpace(target.RegistryKeyPath))
            {
                string regFull = $@"{target.RegistryHive}\{target.RegistryKeyPath}";
                var byKey = pool.FirstOrDefault(t => t.CreatedRegistryKeys.Any(k =>
                    k.Equals(regFull, StringComparison.OrdinalIgnoreCase)));
                if (byKey != null) return byKey;
            }

            string normApp = DeepLeftoverScanner.NormalizeToken(target.DisplayName);
            if (normApp.Length >= 4)
            {
                return pool.FirstOrDefault(t =>
                {
                    string normLabel = DeepLeftoverScanner.NormalizeToken(t.Label);
                    return normLabel.Length >= 4 &&
                           (normLabel.Contains(normApp, StringComparison.OrdinalIgnoreCase) ||
                            normApp.Contains(normLabel, StringComparison.OrdinalIgnoreCase));
                });
            }

            return null;
        }

        private static HashSet<string> CaptureTopLevelDirs(string[] roots)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string root in roots)
            {
                try
                {
                    foreach (string dir in Directory.GetDirectories(root))
                    {
                        set.Add(dir);
                    }
                }
                catch { }
            }
            return set;
        }

        private static HashSet<string> CaptureSubKeys(RegistryHive hive, string path)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                using var sub = baseKey.OpenSubKey(path, writable: false);
                if (sub != null)
                {
                    foreach (string name in sub.GetSubKeyNames()) set.Add(name);
                }
            }
            catch { }
            return set;
        }
    }
}
