using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CryoTweaks.Models;
using Microsoft.Win32;

namespace CryoTweaks.Services
{
    public enum ShellMenuEntryKind
    {
        ShellEx,
        Verb
    }

    public sealed class ShellMenuEntry
    {
        public string Id { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string Scope { get; init; } = string.Empty;
        public ShellMenuEntryKind Kind { get; init; }
        public string RegistrySubKey { get; init; } = string.Empty;
        public string Clsid { get; init; } = string.Empty;
        public string DllPath { get; init; } = string.Empty;
        public bool IsSystemProtected { get; init; }
        public bool IsDisabled { get; set; }
        public string StateLabel => IsDisabled ? "Disabled" : (IsSystemProtected ? "Protected" : "Active");
    }

    /// <summary>
    /// Non-destructive Shell Context-Menu & Extension Cleaner using Shell Extensions\Blocked and LegacyDisable with Snapshot rollback.
    /// </summary>
    public sealed class ShellExtensionService
    {
        public static ShellExtensionService Instance { get; } = new(
            SnapshotService.Instance,
            SnapshotService.Instance.RegistryAccessor);

        private const string BlockedSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked";

        private static readonly (string Scope, string SubKey)[] ShellExRoots =
        {
            ("*", @"*\shellex\ContextMenuHandlers"),
            ("Directory", @"Directory\shellex\ContextMenuHandlers"),
            ("Directory\\Background", @"Directory\Background\shellex\ContextMenuHandlers"),
            ("Folder", @"Folder\shellex\ContextMenuHandlers"),
            ("Drive", @"Drive\shellex\ContextMenuHandlers")
        };

        private static readonly (string Scope, string SubKey)[] VerbRoots =
        {
            ("*", @"*\shell"),
            ("Directory", @"Directory\shell"),
            ("Directory\\Background", @"Directory\Background\shell")
        };

        private static readonly HashSet<string> ProtectedVerbNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "open", "opennewprocess", "opennewtab", "explore", "find", "print", "printto",
            "properties", "runas", "runasuser", "edit", "cmd", "powershell", "Windows.PowerShell"
        };

        private readonly SnapshotService _snapshotService;
        private readonly IRegistryAccessor _registry;

        public ShellExtensionService(SnapshotService snapshotService, IRegistryAccessor registry)
        {
            _snapshotService = snapshotService;
            _registry = registry;
        }

        public IReadOnlyList<ShellMenuEntry> EnumerateEntries()
        {
            var results = new List<ShellMenuEntry>();
            var blockedClsids = ReadBlockedClsids();

            foreach (var (scope, subKey) in ShellExRoots)
            {
                try
                {
                    using var root = Registry.ClassesRoot.OpenSubKey(subKey, writable: false);
                    if (root == null) continue;
                    foreach (string name in root.GetSubKeyNames())
                    {
                        try
                        {
                            using var handlerKey = root.OpenSubKey(name, writable: false);
                            string clsid = (handlerKey?.GetValue(null)?.ToString() ?? string.Empty).Trim();
                            if (!clsid.StartsWith('{') && name.StartsWith('{')) clsid = name;
                            string dllPath = ResolveClsidDllPath(clsid);
                            bool isCore = IsSystemDll(dllPath) || name.StartsWith("WorkFolders", StringComparison.OrdinalIgnoreCase);
                            bool disabled = !string.IsNullOrWhiteSpace(clsid) && blockedClsids.Contains(clsid);

                            results.Add(new ShellMenuEntry
                            {
                                Id = $"shellex:{scope}:{name}",
                                Name = name,
                                Scope = scope,
                                Kind = ShellMenuEntryKind.ShellEx,
                                RegistrySubKey = $@"{subKey}\{name}",
                                Clsid = clsid,
                                DllPath = string.IsNullOrWhiteSpace(dllPath) ? "—" : dllPath,
                                IsSystemProtected = isCore,
                                IsDisabled = disabled
                            });
                        }
                        catch { }
                    }
                }
                catch { }
            }

            foreach (var (scope, subKey) in VerbRoots)
            {
                try
                {
                    using var root = Registry.ClassesRoot.OpenSubKey(subKey, writable: false);
                    if (root == null) continue;
                    foreach (string verbName in root.GetSubKeyNames())
                    {
                        try
                        {
                            using var verbKey = root.OpenSubKey(verbName, writable: false);
                            if (verbKey == null) continue;
                            string muiTitle = verbKey.GetValue(null)?.ToString() ?? string.Empty;
                            string display = !string.IsNullOrWhiteSpace(muiTitle) && !muiTitle.StartsWith('@')
                                ? $"{verbName} ({muiTitle})"
                                : verbName;
                            string cmd = string.Empty;
                            using (var cmdKey = verbKey.OpenSubKey("command", writable: false))
                            {
                                cmd = cmdKey?.GetValue(null)?.ToString() ?? string.Empty;
                            }

                            bool disabled = verbKey.GetValueNames().Any(v => v.Equals("LegacyDisable", StringComparison.OrdinalIgnoreCase));
                            bool isCore = ProtectedVerbNames.Contains(verbName) || IsSystemDll(cmd);

                            results.Add(new ShellMenuEntry
                            {
                                Id = $"verb:{scope}:{verbName}",
                                Name = display,
                                Scope = scope,
                                Kind = ShellMenuEntryKind.Verb,
                                RegistrySubKey = $@"{subKey}\{verbName}",
                                Clsid = string.Empty,
                                DllPath = string.IsNullOrWhiteSpace(cmd) ? "—" : cmd,
                                IsSystemProtected = isCore,
                                IsDisabled = disabled
                            });
                        }
                        catch { }
                    }
                }
                catch { }
            }

            return results
                .OrderBy(e => e.IsSystemProtected ? 1 : 0)
                .ThenBy(e => e.Scope, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public (bool Success, string? Error) SetEntryEnabled(ShellMenuEntry entry, bool enabled)
        {
            if (entry == null) return (false, "No entry selected.");
            if (entry.IsSystemProtected && !enabled)
            {
                return (false, $"'{entry.Name}' is protected to keep Windows Explorer shell functional.");
            }

            try
            {
                if (entry.Kind == ShellMenuEntryKind.ShellEx)
                {
                    if (string.IsNullOrWhiteSpace(entry.Clsid) || !entry.Clsid.StartsWith('{'))
                    {
                        return (false, $"Entry '{entry.Name}' has no valid CLSID to toggle safely via Shell Extensions\\Blocked.");
                    }

                    _snapshotService.Capture(
                        $"ShellEx {(enabled ? "Enable" : "Disable")}: {entry.Name}",
                        "ShellMenu",
                        new (string, string, string?)[]
                        {
                            ("HKLM", BlockedSubKey, entry.Clsid),
                            ("HKCU", BlockedSubKey, entry.Clsid)
                        },
                        tweakOrPresetId: entry.Id);

                    if (enabled)
                    {
                        _registry.DeleteValue("HKLM", BlockedSubKey, entry.Clsid);
                        _registry.DeleteValue("HKCU", BlockedSubKey, entry.Clsid);
                    }
                    else
                    {
                        _registry.WriteValue("HKLM", BlockedSubKey, entry.Clsid, RegistryValueKind.String, "Disabled by CryoTweaks");
                    }
                }
                else
                {
                    _snapshotService.Capture(
                        $"Shell Verb {(enabled ? "Enable" : "Disable")}: {entry.Name}",
                        "ShellMenu",
                        new (string, string, string?)[] { ("HKCR", entry.RegistrySubKey, "LegacyDisable") },
                        tweakOrPresetId: entry.Id);

                    if (enabled)
                    {
                        _registry.DeleteValue("HKCR", entry.RegistrySubKey, "LegacyDisable");
                    }
                    else
                    {
                        _registry.WriteValue("HKCR", entry.RegistrySubKey, "LegacyDisable", RegistryValueKind.String, string.Empty);
                    }
                }

                entry.IsDisabled = !enabled;
                ActivityLogService.Instance.Log(
                    "ShellMenu",
                    $"{(enabled ? "Enabled" : "Disabled")} shell entry '{entry.Name}' ({entry.Scope}).",
                    ActivitySeverity.Info);
                return (true, null);
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        public static bool IsSystemDll(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            string expanded = Environment.ExpandEnvironmentVariables(path);
            return expanded.Contains(@"\Windows\System32\", StringComparison.OrdinalIgnoreCase) ||
                   expanded.Contains(@"\Windows\SysWOW64\", StringComparison.OrdinalIgnoreCase) ||
                   expanded.Contains(@"\Windows\WinSxS\", StringComparison.OrdinalIgnoreCase) ||
                   expanded.Contains("shell32.dll", StringComparison.OrdinalIgnoreCase) ||
                   expanded.Contains("windows.storage.dll", StringComparison.OrdinalIgnoreCase) ||
                   expanded.Contains("explorerframe.dll", StringComparison.OrdinalIgnoreCase);
        }

        private static HashSet<string> ReadBlockedClsids()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                    using var key = baseKey.OpenSubKey(BlockedSubKey, writable: false);
                    if (key == null) continue;
                    foreach (string name in key.GetValueNames())
                    {
                        if (!string.IsNullOrWhiteSpace(name)) set.Add(name.Trim());
                    }
                }
                catch { }
            }
            return set;
        }

        private static string ResolveClsidDllPath(string clsid)
        {
            if (string.IsNullOrWhiteSpace(clsid) || !clsid.StartsWith('{')) return string.Empty;
            try
            {
                using var k = Registry.ClassesRoot.OpenSubKey($@"CLSID\{clsid}\InprocServer32", writable: false);
                string? raw = k?.GetValue(null)?.ToString();
                return string.IsNullOrWhiteSpace(raw) ? string.Empty : Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'));
            }
            catch
            {
                return string.Empty;
            }
        }
    }
}
