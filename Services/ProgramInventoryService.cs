using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CryoTweaks.Models;
using Microsoft.Win32;

namespace CryoTweaks.Services
{
    /// <summary>
    /// Enumerates installed Win32/MSI/Store programs across 64-bit, 32-bit WOW64, HKCU, and WinRT PackageManager.
    /// </summary>
    public sealed class ProgramInventoryService
    {
        public static ProgramInventoryService Instance { get; } = new();

        private ProgramInventoryService() { }

        public IReadOnlyList<InstalledProgramEntry> LoadInstalledPrograms(bool includeSystemComponents = false, bool includeAppx = true)
        {
            var results = new List<InstalledProgramEntry>();
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            ReadUninstallRoot(RegistryHive.LocalMachine, RegistryView.Registry64, "HKLM64", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", includeSystemComponents, results, seenKeys);
            ReadUninstallRoot(RegistryHive.LocalMachine, RegistryView.Registry32, "HKLM32", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", includeSystemComponents, results, seenKeys);
            ReadUninstallRoot(RegistryHive.CurrentUser, RegistryView.Registry64, "HKCU", @"Software\Microsoft\Windows\CurrentVersion\Uninstall", includeSystemComponents, results, seenKeys);

            if (includeAppx)
            {
                try
                {
                    foreach (var pkg in AppxManagerService.Instance.EnumerateInstalledPackages())
                    {
                        if (!includeSystemComponents && pkg.Classification == AppxSafetyClass.SystemProtected)
                        {
                            continue;
                        }

                        long appxSizeKb = !string.IsNullOrWhiteSpace(pkg.InstallLocation) && Directory.Exists(pkg.InstallLocation)
                            ? DeepLeftoverScanner.CalculateDirectorySizeCapped(pkg.InstallLocation) / 1024
                            : 0;

                        results.Add(new InstalledProgramEntry
                        {
                            Id = $"appx:{pkg.PackageFullName}",
                            DisplayName = pkg.DisplayName,
                            Publisher = pkg.PublisherDisplayName,
                            DisplayVersion = pkg.Version,
                            InstallLocation = pkg.InstallLocation,
                            EstimatedSizeKb = appxSizeKb,
                            SourceKind = ProgramSourceKind.MicrosoftStoreAppx,
                            PackageFullName = pkg.PackageFullName,
                            PackageFamilyName = pkg.PackageFamilyName,
                            IsSystemComponent = pkg.Classification == AppxSafetyClass.SystemProtected
                        });
                    }
                }
                catch
                {
                    // AppX enumeration failure should not block Win32 list.
                }
            }

            return results
                .OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static void ReadUninstallRoot(
            RegistryHive hive,
            RegistryView view,
            string hiveLabel,
            string subKeyPath,
            bool includeSystemComponents,
            List<InstalledProgramEntry> sink,
            HashSet<string> seenKeys)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var root = baseKey.OpenSubKey(subKeyPath, writable: false);
                if (root == null) return;

                foreach (string subName in root.GetSubKeyNames())
                {
                    try
                    {
                        using var appKey = root.OpenSubKey(subName, writable: false);
                        if (appKey == null) continue;

                        string? displayName = appKey.GetValue("DisplayName")?.ToString()?.Trim();
                        if (string.IsNullOrWhiteSpace(displayName)) continue;

                        bool isSys = ToInt(appKey.GetValue("SystemComponent")) == 1
                            || !string.IsNullOrWhiteSpace(appKey.GetValue("ParentKeyName")?.ToString());
                        if (!includeSystemComponents && isSys) continue;

                        string? uninstall = appKey.GetValue("UninstallString")?.ToString()?.Trim();
                        string? quiet = appKey.GetValue("QuietUninstallString")?.ToString()?.Trim();
                        if (string.IsNullOrWhiteSpace(uninstall) && string.IsNullOrWhiteSpace(quiet)) continue;

                        string dedupe = $"{displayName}|{appKey.GetValue("DisplayVersion")}|{hiveLabel}";
                        if (!seenKeys.Add(dedupe)) continue;

                        string installLoc = appKey.GetValue("InstallLocation")?.ToString()?.Trim() ?? string.Empty;
                        string displayIcon = appKey.GetValue("DisplayIcon")?.ToString()?.Trim() ?? string.Empty;
                        bool windowsInstaller = ToInt(appKey.GetValue("WindowsInstaller")) == 1
                            || (uninstall?.Contains("msiexec", StringComparison.OrdinalIgnoreCase) ?? false);

                        sink.Add(new InstalledProgramEntry
                        {
                            Id = $"{hiveLabel}:{subName}",
                            DisplayName = displayName,
                            Publisher = appKey.GetValue("Publisher")?.ToString()?.Trim() ?? string.Empty,
                            DisplayVersion = appKey.GetValue("DisplayVersion")?.ToString()?.Trim() ?? string.Empty,
                            InstallLocation = NormalizePath(installLoc),
                            DisplayIconPath = displayIcon,
                            InstallDate = appKey.GetValue("InstallDate")?.ToString()?.Trim() ?? string.Empty,
                            EstimatedSizeKb = ToLong(appKey.GetValue("EstimatedSize")),
                            UninstallString = uninstall,
                            QuietUninstallString = quiet,
                            RegistryHive = hive == RegistryHive.CurrentUser ? "HKCU" : "HKLM",
                            RegistryKeyPath = $@"{subKeyPath}\{subName}",
                            IsSystemComponent = isSys,
                            IsWindowsInstaller = windowsInstaller,
                            SourceKind = windowsInstaller ? ProgramSourceKind.MsiProduct : ProgramSourceKind.Win32Registry,
                            IsOrphanedEntry = !string.IsNullOrWhiteSpace(installLoc) && !Directory.Exists(NormalizePath(installLoc))
                        });
                    }
                    catch
                    {
                        // Ignore unreadable subkey.
                    }
                }
            }
            catch
            {
                // Ignore root failure.
            }
        }

        private static string NormalizePath(string path) => path.Trim().Trim('"');

        private static int ToInt(object? v)
        {
            if (v == null) return 0;
            try { return Convert.ToInt32(v, CultureInfo.InvariantCulture); }
            catch { return 0; }
        }

        private static long ToLong(object? v)
        {
            if (v == null) return 0;
            try { return Convert.ToInt64(v, CultureInfo.InvariantCulture); }
            catch { return 0; }
        }
    }
}
