using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CryoTweaks.Models;
using Microsoft.Win32;

namespace CryoTweaks.Services
{
    /// <summary>
    /// Confidence-scored leftover scanner with Dangling Binary verification and Sibling Publisher Protection.
    /// </summary>
    public sealed class DeepLeftoverScanner
    {
        public static DeepLeftoverScanner Instance { get; } = new();

        private static readonly HashSet<string> GenericTokens = new(StringComparer.OrdinalIgnoreCase)
        {
            "app", "apps", "application", "program", "software", "client", "desktop", "launcher",
            "installer", "uninstaller", "setup", "update", "updater", "runtime", "helper", "service",
            "windows", "microsoft", "system", "tools", "utility", "inc", "llc", "ltd", "corp", "gmbh",
            "co", "the", "for", "x64", "x86", "win64", "win32", "v1", "v2", "v3", "beta", "pro", "free"
        };

        private static readonly HashSet<string> ProtectedFolderNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "Windows", "System32", "SysWOW64", "Program Files", "Program Files (x86)", "ProgramData",
            "Users", "AppData", "Local", "Roaming", "LocalLow", "Temp", "Microsoft", "Common Files",
            "Desktop", "Documents", "Start Menu", "Programs", "CryoTweaks", "CryoTray", "CryoUtils"
        };

        private DeepLeftoverScanner() { }

        public LeftoverScanResult Scan(
            InstalledProgramEntry target,
            LeftoverScanDepth depth,
            IReadOnlyList<InstalledProgramEntry>? otherInstalledPrograms = null,
            IEnumerable<string>? customRoots = null,
            InstallTraceRecord? installTrace = null,
            Func<string, string>? shortcutTargetResolver = null)
        {
            var items = new List<LeftoverItem>();
            var guardNotes = new List<string>();
            var siblings = BuildSiblingTokenSet(target, otherInstalledPrograms);

            string normAppName = NormalizeToken(target.DisplayName);
            string[] appTokens = ExtractMeaningfulTokens(target.DisplayName);
            string normPub = NormalizeToken(target.Publisher);

            // 0. Exact Install Trace findings (if trace exists for this installation)
            if (installTrace != null)
            {
                CollectTracedLeftovers(installTrace, items, guardNotes);
            }

            // 1. Exact InstallLocation leftover check
            if (!string.IsNullOrWhiteSpace(target.InstallLocation) &&
                Directory.Exists(target.InstallLocation) &&
                !IsDangerousRootPath(target.InstallLocation))
            {
                long size = CalculateDirectorySizeCapped(target.InstallLocation);
                items.Add(new LeftoverItem
                {
                    Kind = LeftoverItemKind.Directory,
                    Confidence = LeftoverConfidence.High,
                    ConfidenceScore = 98,
                    PathOrKey = target.InstallLocation,
                    Reason = LocalizationService.Get("Scan_Reason_ExactInstallDir", "Exact InstallLocation directory still exists after uninstall"),
                    SizeBytes = size,
                    IsSelected = true
                });
            }

            // 2. Program Files, ProgramData, AppData Local/LocalLow/Roaming directory scan
            foreach (string root in ResolveSearchRoots(customRoots))
            {
                if (!Directory.Exists(root)) continue;
                ScanDirectoryRoot(root, normAppName, appTokens, normPub, target.Publisher, siblings, depth, items, guardNotes);
            }

            // 3. Shortcut & Start Menu links pointing to dead binaries (Dangling Binary Check)
            if (depth >= LeftoverScanDepth.Moderate)
            {
                ScanBrokenShortcuts(normAppName, appTokens, target.InstallLocation, items, shortcutTargetResolver);
            }

            // 4. Registry, Scheduled Tasks & app-owned Services scan (skipped on isolated custom directory root tests)
            if (customRoots == null)
            {
                ScanRegistryLeftovers(target, normAppName, appTokens, normPub, siblings, depth, items, guardNotes);
                if (depth >= LeftoverScanDepth.Moderate)
                {
                    ScanScheduledTasksLeftovers(normAppName, appTokens, target.InstallLocation, items);
                    ScanServiceLeftovers(target.InstallLocation, items);
                }
            }

            // Deduplicate by PathOrKey and stamp source program metadata for single or merged batch reviews
            var deduped = items
                .GroupBy(i => i.PathOrKey, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.OrderByDescending(x => x.ConfidenceScore).First())
                .OrderByDescending(x => x.ConfidenceScore)
                .ThenBy(x => x.PathOrKey, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var it in deduped)
            {
                it.SourceProgramName = target.DisplayName;
                it.SourcePublisher = target.Publisher;
            }

            return new LeftoverScanResult
            {
                TargetName = target.DisplayName,
                Depth = depth,
                Items = deduped,
                GuardNotes = guardNotes.Distinct().ToList(),
                TotalSizeBytes = deduped.Sum(i => Math.Max(0, i.SizeBytes))
            };
        }

        private static void CollectTracedLeftovers(InstallTraceRecord trace, List<LeftoverItem> items, List<string> guardNotes)
        {
            foreach (string dir in trace.CreatedDirectories)
            {
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir) || IsDangerousRootPath(dir)) continue;
                items.Add(new LeftoverItem
                {
                    Kind = LeftoverItemKind.Directory,
                    Confidence = LeftoverConfidence.High,
                    ConfidenceScore = 99,
                    PathOrKey = dir,
                    Reason = LocalizationService.FormatFallback("Scan_Reason_TracedDir", "Recorded during Install Trace '{0}'", trace.Label),
                    SizeBytes = CalculateDirectorySizeCapped(dir),
                    IsSelected = true
                });
            }

            foreach (string regFull in trace.CreatedRegistryKeys)
            {
                if (string.IsNullOrWhiteSpace(regFull)) continue;
                int sep = regFull.IndexOf('\\');
                if (sep <= 0) continue;
                string hiveStr = regFull[..sep];
                string subKey = regFull[(sep + 1)..];
                if (string.IsNullOrWhiteSpace(subKey)) continue;

                string leaf = Path.GetFileName(subKey.TrimEnd('\\'));
                if (ProtectedFolderNames.Contains(leaf)) continue;

                RegistryHive hive = hiveStr.Equals("HKCU", StringComparison.OrdinalIgnoreCase)
                    ? RegistryHive.CurrentUser
                    : RegistryHive.LocalMachine;
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                    using var check = baseKey.OpenSubKey(subKey, writable: false);
                    if (check == null) continue;
                    items.Add(new LeftoverItem
                    {
                        Kind = LeftoverItemKind.RegistryKey,
                        Confidence = LeftoverConfidence.High,
                        ConfidenceScore = 97,
                        PathOrKey = regFull,
                        RegistryHive = hive == RegistryHive.CurrentUser ? "HKCU" : "HKLM",
                        RegistrySubKey = subKey,
                        Reason = LocalizationService.FormatFallback("Scan_Reason_TracedReg", "Registry key created during Install Trace '{0}'", trace.Label),
                        IsSelected = true
                    });
                }
                catch { }
            }

            guardNotes.Add(LocalizationService.FormatFallback("Scan_Guard_TraceApplied", "Install Trace '{0}' applied ({1} dirs, {2} keys checked).", trace.Label, trace.CreatedDirectories.Count, trace.CreatedRegistryKeys.Count));
        }

        private static IEnumerable<string> ResolveSearchRoots(IEnumerable<string>? customRoots)
        {
            if (customRoots != null) return customRoots;
            return new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                NativeMethods.GetLocalAppDataLowFolder(),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
            }.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase);
        }

        private static void ScanDirectoryRoot(
            string root,
            string normAppName,
            string[] appTokens,
            string normPub,
            string rawPublisher,
            HashSet<string> siblingAppNames,
            LeftoverScanDepth depth,
            List<LeftoverItem> items,
            List<string> guardNotes)
        {
            try
            {
                foreach (string dir in Directory.GetDirectories(root))
                {
                    string folderName = Path.GetFileName(dir);
                    if (ProtectedFolderNames.Contains(folderName)) continue;

                    string normFolder = NormalizeToken(folderName);
                    if (normFolder.Length < 4) continue;

                    // Exact folder == app name or stripped version
                    if (normAppName.Length >= 4 &&
                        (string.Equals(normFolder, normAppName, StringComparison.OrdinalIgnoreCase) ||
                         (normFolder.StartsWith(normAppName, StringComparison.OrdinalIgnoreCase) && normAppName.Length >= 5)))
                    {
                        items.Add(new LeftoverItem
                        {
                            Kind = LeftoverItemKind.Directory,
                            Confidence = LeftoverConfidence.High,
                            ConfidenceScore = 92,
                            PathOrKey = dir,
                            Reason = LocalizationService.FormatFallback("Scan_Reason_ExactFolder", "Exact app folder match in {0}", Path.GetFileName(root)),
                            SizeBytes = CalculateDirectorySizeCapped(dir),
                            IsSelected = true
                        });
                        continue;
                    }

                    // Publisher root folder: DO NOT delete publisher parent; inspect one level inside!
                    if (normPub.Length >= 4 && string.Equals(normFolder, normPub, StringComparison.OrdinalIgnoreCase))
                    {
                        bool hasSiblings = siblingAppNames.Count > 0;
                        foreach (string sub in SafeGetDirectories(dir))
                        {
                            string subName = Path.GetFileName(sub);
                            string normSub = NormalizeToken(subName);
                            if (normSub.Length >= 4 && normAppName.Contains(normSub, StringComparison.OrdinalIgnoreCase) ||
                                (normAppName.Length >= 4 && normSub.Contains(normAppName, StringComparison.OrdinalIgnoreCase)))
                            {
                                items.Add(new LeftoverItem
                                {
                                    Kind = LeftoverItemKind.Directory,
                                    Confidence = LeftoverConfidence.High,
                                    ConfidenceScore = 90,
                                    PathOrKey = sub,
                                    Reason = LocalizationService.FormatFallback("Scan_Reason_PublisherSubfolder", "App subfolder under publisher '{0}'", rawPublisher),
                                    SizeBytes = CalculateDirectorySizeCapped(sub),
                                    IsSelected = true
                                });
                            }
                        }

                        if (hasSiblings)
                        {
                            guardNotes.Add(LocalizationService.FormatFallback("Scan_Guard_SiblingPublisher", "Sibling Publisher Guard: preserved root '{0}' because other {1} apps are installed.", dir, rawPublisher));
                        }
                        continue;
                    }

                    if (depth == LeftoverScanDepth.Safe) continue;

                    // Moderate / Advanced fuzzy matching (guarded against sibling collision)
                    bool tokenHit = appTokens.Any(t => t.Length >= 5 && normFolder.Equals(t, StringComparison.OrdinalIgnoreCase));
                    bool partialHit = depth == LeftoverScanDepth.Advanced &&
                                      appTokens.Any(t => t.Length >= 6 && normFolder.Contains(t, StringComparison.OrdinalIgnoreCase));

                    if (tokenHit || partialHit)
                    {
                        if (siblingAppNames.Any(s => normFolder.Contains(s, StringComparison.OrdinalIgnoreCase)))
                        {
                            guardNotes.Add(LocalizationService.FormatFallback("Scan_Guard_SiblingSkipped", "Skipped '{0}' — matches another installed program token.", dir));
                            continue;
                        }

                        bool isHighMed = tokenHit && !partialHit;
                        items.Add(new LeftoverItem
                        {
                            Kind = LeftoverItemKind.Directory,
                            Confidence = isHighMed ? LeftoverConfidence.Moderate : LeftoverConfidence.Low,
                            ConfidenceScore = isHighMed ? 74 : 52,
                            PathOrKey = dir,
                            Reason = isHighMed
                                ? LocalizationService.Get("Scan_Reason_ProductToken", "Folder matches product token (review recommended)")
                                : LocalizationService.Get("Scan_Reason_FuzzyPartial", "Fuzzy partial name match (Advanced)"),
                            SizeBytes = CalculateDirectorySizeCapped(dir),
                            IsSelected = false
                        });
                    }
                }
            }
            catch
            {
                // Access denied on restricted folder.
            }
        }

        private static void ScanBrokenShortcuts(
            string normAppName,
            string[] appTokens,
            string installLoc,
            List<LeftoverItem> items,
            Func<string, string>? shortcutTargetResolver = null,
            IEnumerable<string>? customShortcutRoots = null)
        {
            string[] startMenuRoots = customShortcutRoots?.ToArray() ?? new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            };

            string normInstallLoc = string.IsNullOrWhiteSpace(installLoc)
                ? string.Empty
                : installLoc.TrimEnd('\\') + "\\";
            var resolver = shortcutTargetResolver ?? NativeMethods.ResolveShortcutTarget;

            foreach (string root in startMenuRoots.Where(Directory.Exists))
            {
                try
                {
                    foreach (string lnk in Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories))
                    {
                        string name = NormalizeToken(Path.GetFileNameWithoutExtension(lnk));
                        bool nameMatch = name.Length >= 4 &&
                                         ((normAppName.Length >= 4 && name.Contains(normAppName, StringComparison.OrdinalIgnoreCase)) ||
                                          appTokens.Any(t => t.Length >= 5 && name.Contains(t, StringComparison.OrdinalIgnoreCase)));

                        string targetExe = resolver(lnk);
                        bool targetInInstallLoc = !string.IsNullOrWhiteSpace(normInstallLoc) &&
                                                  !string.IsNullOrWhiteSpace(targetExe) &&
                                                  targetExe.StartsWith(normInstallLoc, StringComparison.OrdinalIgnoreCase);
                        bool targetMissing = !string.IsNullOrWhiteSpace(targetExe) && !File.Exists(targetExe);

                        if (targetInInstallLoc && targetMissing)
                        {
                            items.Add(new LeftoverItem
                            {
                                Kind = LeftoverItemKind.Shortcut,
                                Confidence = LeftoverConfidence.High,
                                ConfidenceScore = 93,
                                PathOrKey = lnk,
                                TargetExecutablePath = targetExe,
                                Reason = LocalizationService.FormatFallback("Scan_Reason_ShortcutTargetMissing", "Shortcut targets missing binary: {0}", targetExe),
                                SizeBytes = new FileInfo(lnk).Length,
                                IsSelected = true
                            });
                        }
                        else if (nameMatch && (string.IsNullOrWhiteSpace(targetExe) || targetMissing))
                        {
                            items.Add(new LeftoverItem
                            {
                                Kind = LeftoverItemKind.Shortcut,
                                Confidence = LeftoverConfidence.Moderate,
                                ConfidenceScore = 80,
                                PathOrKey = lnk,
                                TargetExecutablePath = targetExe,
                                Reason = LocalizationService.Get("Scan_Reason_OrphanedShortcut", "Orphaned shortcut matching removed application"),
                                SizeBytes = new FileInfo(lnk).Length,
                                IsSelected = true
                            });
                        }
                    }
                }
                catch { }
            }
        }

        public static IReadOnlyList<LeftoverItem> ScanShortcutsForTest(
            InstalledProgramEntry target,
            IEnumerable<string> shortcutRoots,
            Func<string, string> targetResolver)
        {
            var items = new List<LeftoverItem>();
            ScanBrokenShortcuts(
                NormalizeToken(target.DisplayName),
                ExtractMeaningfulTokens(target.DisplayName),
                target.InstallLocation,
                items,
                targetResolver,
                shortcutRoots);
            return items;
        }

        private static void ScanRegistryLeftovers(
            InstalledProgramEntry target,
            string normAppName,
            string[] appTokens,
            string normPub,
            HashSet<string> siblings,
            LeftoverScanDepth depth,
            List<LeftoverItem> items,
            List<string> guardNotes)
        {
            // Software keys (64-bit HKCU, 64-bit HKLM, 32-bit WOW6432Node)
            ScanSoftwareRegHive(RegistryHive.CurrentUser, "HKCU", "Software", normAppName, appTokens, normPub, siblings, depth, items, guardNotes);
            ScanSoftwareRegHive(RegistryHive.LocalMachine, "HKLM", "SOFTWARE", normAppName, appTokens, normPub, siblings, depth, items, guardNotes);
            ScanSoftwareRegHive(RegistryHive.LocalMachine, "HKLM", @"SOFTWARE\WOW6432Node", normAppName, appTokens, normPub, siblings, depth, items, guardNotes);

            // Auto-Run & RunOnce dangling binary check (64-bit + WOW6432Node)
            if (depth >= LeftoverScanDepth.Moderate)
            {
                ScanDanglingRunEntries(RegistryHive.CurrentUser, "HKCU", @"Software\Microsoft\Windows\CurrentVersion\Run", normAppName, appTokens, target.InstallLocation, items);
                ScanDanglingRunEntries(RegistryHive.CurrentUser, "HKCU", @"Software\Microsoft\Windows\CurrentVersion\RunOnce", normAppName, appTokens, target.InstallLocation, items);
                ScanDanglingRunEntries(RegistryHive.LocalMachine, "HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", normAppName, appTokens, target.InstallLocation, items);
                ScanDanglingRunEntries(RegistryHive.LocalMachine, "HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", normAppName, appTokens, target.InstallLocation, items);
                ScanDanglingRunEntries(RegistryHive.LocalMachine, "HKLM", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", normAppName, appTokens, target.InstallLocation, items);
                ScanDanglingRunEntries(RegistryHive.LocalMachine, "HKLM", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce", normAppName, appTokens, target.InstallLocation, items);
            }

            // Uninstall key itself if still lingering after uninstaller
            if (!string.IsNullOrWhiteSpace(target.RegistryKeyPath))
            {
                RegistryHive h = target.RegistryHive == "HKCU" ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
                RegistryView view = target.Id.StartsWith("HKLM32:", StringComparison.OrdinalIgnoreCase)
                    ? RegistryView.Registry32
                    : RegistryView.Registry64;
                using var baseKey = RegistryKey.OpenBaseKey(h, view);
                using var check = baseKey.OpenSubKey(target.RegistryKeyPath);
                if (check != null)
                {
                    string normalizedSubKey = view == RegistryView.Registry32 &&
                                              target.RegistryKeyPath.StartsWith(@"SOFTWARE\WOW6432Node\", StringComparison.OrdinalIgnoreCase)
                        ? target.RegistryKeyPath
                        : (view == RegistryView.Registry32 && target.RegistryKeyPath.StartsWith(@"SOFTWARE\", StringComparison.OrdinalIgnoreCase)
                            ? @"SOFTWARE\WOW6432Node\" + target.RegistryKeyPath[@"SOFTWARE\".Length..]
                            : target.RegistryKeyPath);
                    items.Add(new LeftoverItem
                    {
                        Kind = LeftoverItemKind.RegistryKey,
                        Confidence = LeftoverConfidence.High,
                        ConfidenceScore = 96,
                        PathOrKey = $@"{target.RegistryHive}\{normalizedSubKey}",
                        RegistryHive = target.RegistryHive,
                        RegistrySubKey = normalizedSubKey,
                        Reason = LocalizationService.Get("Scan_Reason_LingeringUninstall", "Lingering Uninstall registration key"),
                        IsSelected = true
                    });
                }
            }
        }

        private static void ScanSoftwareRegHive(
            RegistryHive hive,
            string hiveLabel,
            string basePath,
            string normAppName,
            string[] appTokens,
            string normPub,
            HashSet<string> siblings,
            LeftoverScanDepth depth,
            List<LeftoverItem> items,
            List<string> guardNotes)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                using var soft = baseKey.OpenSubKey(basePath, writable: false);
                if (soft == null) return;

                foreach (string keyName in soft.GetSubKeyNames())
                {
                    if (keyName.Equals("WOW6432Node", StringComparison.OrdinalIgnoreCase) ||
                        ProtectedFolderNames.Contains(keyName) ||
                        keyName.Equals("Policies", StringComparison.OrdinalIgnoreCase) ||
                        keyName.Equals("Classes", StringComparison.OrdinalIgnoreCase) ||
                        keyName.Equals("Clients", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string normKey = NormalizeToken(keyName);
                    if (normKey.Length < 4) continue;

                    if (normAppName.Length >= 4 && normKey.Equals(normAppName, StringComparison.OrdinalIgnoreCase))
                    {
                        string sub = $@"{basePath}\{keyName}";
                        items.Add(new LeftoverItem
                        {
                            Kind = LeftoverItemKind.RegistryKey,
                            Confidence = LeftoverConfidence.High,
                            ConfidenceScore = 91,
                            PathOrKey = $@"{hiveLabel}\{sub}",
                            RegistryHive = hiveLabel,
                            RegistrySubKey = sub,
                            Reason = LocalizationService.FormatFallback("Scan_Reason_ExactRegKey", "Exact application Registry key in {0}\\{1}", hiveLabel, basePath),
                            IsSelected = true
                        });
                        continue;
                    }

                    if (normPub.Length >= 4 && normKey.Equals(normPub, StringComparison.OrdinalIgnoreCase))
                    {
                        using var pubKey = soft.OpenSubKey(keyName, writable: false);
                        if (pubKey != null)
                        {
                            foreach (string child in pubKey.GetSubKeyNames())
                            {
                                string normChild = NormalizeToken(child);
                                if (normChild.Length >= 4 &&
                                    (normChild.Equals(normAppName, StringComparison.OrdinalIgnoreCase) ||
                                     (normAppName.Length >= 5 && normChild.Contains(normAppName, StringComparison.OrdinalIgnoreCase))))
                                {
                                    string sub = $@"{basePath}\{keyName}\{child}";
                                    items.Add(new LeftoverItem
                                    {
                                        Kind = LeftoverItemKind.RegistryKey,
                                        Confidence = LeftoverConfidence.High,
                                        ConfidenceScore = 90,
                                        PathOrKey = $@"{hiveLabel}\{sub}",
                                        RegistryHive = hiveLabel,
                                        RegistrySubKey = sub,
                                        Reason = LocalizationService.Get("Scan_Reason_PublisherRegKey", "Application key under publisher branch"),
                                        IsSelected = true
                                    });
                                }
                            }
                        }
                        continue;
                    }

                    if (depth == LeftoverScanDepth.Advanced &&
                        appTokens.Any(t => t.Length >= 6 && normKey.Equals(t, StringComparison.OrdinalIgnoreCase)))
                    {
                        if (siblings.Any(s => normKey.Contains(s, StringComparison.OrdinalIgnoreCase)))
                        {
                            guardNotes.Add(LocalizationService.FormatFallback("Scan_Guard_SiblingReg", "Protected Registry key '{0}\\{1}\\{2}' (sibling software match).", hiveLabel, basePath, keyName));
                            continue;
                        }

                        string sub = $@"{basePath}\{keyName}";
                        items.Add(new LeftoverItem
                        {
                            Kind = LeftoverItemKind.RegistryKey,
                            Confidence = LeftoverConfidence.Low,
                            ConfidenceScore = 55,
                            PathOrKey = $@"{hiveLabel}\{sub}",
                            RegistryHive = hiveLabel,
                            RegistrySubKey = sub,
                            Reason = LocalizationService.Get("Scan_Reason_TokenRegKey", "Product token Registry key match (Advanced — verify before deleting)"),
                            IsSelected = false
                        });
                    }
                }
            }
            catch { }
        }

        private static void ScanDanglingRunEntries(
            RegistryHive hive,
            string hiveLabel,
            string runSubKey,
            string normAppName,
            string[] appTokens,
            string installLocation,
            List<LeftoverItem> items)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                using var run = baseKey.OpenSubKey(runSubKey, writable: false);
                if (run == null) return;

                foreach (string valName in run.GetValueNames())
                {
                    string val = run.GetValue(valName)?.ToString() ?? string.Empty;
                    string exe = ExtractExecutablePath(val);
                    bool missingExe = !string.IsNullOrWhiteSpace(exe) && !File.Exists(exe);
                    string normName = NormalizeToken(valName);
                    string normVal = NormalizeToken(val);

                    bool identityMatch = (normAppName.Length >= 4 && (normName.Contains(normAppName, StringComparison.OrdinalIgnoreCase) || normVal.Contains(normAppName, StringComparison.OrdinalIgnoreCase)))
                        || appTokens.Any(t => t.Length >= 5 && (normName.Contains(t, StringComparison.OrdinalIgnoreCase) || normVal.Contains(t, StringComparison.OrdinalIgnoreCase)))
                        || (!string.IsNullOrWhiteSpace(installLocation) && val.Contains(installLocation, StringComparison.OrdinalIgnoreCase));

                    if (identityMatch && missingExe)
                    {
                        items.Add(new LeftoverItem
                        {
                            Kind = LeftoverItemKind.RegistryKey,
                            Confidence = LeftoverConfidence.High,
                            ConfidenceScore = 95,
                            PathOrKey = $@"{hiveLabel}\{runSubKey}::{valName}",
                            RegistryHive = hiveLabel,
                            RegistrySubKey = runSubKey,
                            TargetExecutablePath = exe,
                            Reason = LocalizationService.FormatFallback("Scan_Reason_DanglingRun", "Dangling startup entry pointing to missing executable: {0}", exe),
                            IsSelected = true
                        });
                    }
                }
            }
            catch { }
        }

        private static void ScanScheduledTasksLeftovers(
            string normAppName,
            string[] appTokens,
            string installLocation,
            List<LeftoverItem> items)
        {
            string normInstallLoc = string.IsNullOrWhiteSpace(installLocation)
                ? string.Empty
                : installLocation.TrimEnd('\\') + "\\";

            try
            {
                var taskServiceType = Type.GetTypeFromProgID("Schedule.Service");
                if (taskServiceType == null) return;
                dynamic service = Activator.CreateInstance(taskServiceType)!;
                service.Connect();
                dynamic root = service.GetFolder(@"\");
                ScanTaskFolderRecursive(root, normAppName, appTokens, normInstallLoc, items);
            }
            catch { }
        }

        private static void ScanTaskFolderRecursive(
            dynamic folder,
            string normAppName,
            string[] appTokens,
            string normInstallLoc,
            List<LeftoverItem> items)
        {
            string folderPath;
            try { folderPath = (string)folder.Path; }
            catch { return; }

            if (folderPath.StartsWith(@"\Microsoft\Windows", StringComparison.OrdinalIgnoreCase)) return;

            try
            {
                dynamic tasks = folder.GetTasks(1); // TASK_ENUM_HIDDEN
                foreach (dynamic task in tasks)
                {
                    try
                    {
                        string taskPath = (string)task.Path;
                        string taskName = (string)task.Name;
                        if (taskPath.Contains("CryoTweaks", StringComparison.OrdinalIgnoreCase) ||
                            taskPath.Contains("CryoTray", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        string actionExe = string.Empty;
                        try
                        {
                            foreach (dynamic act in task.Definition.Actions)
                            {
                                string? rawPath = act.Path as string;
                                if (!string.IsNullOrWhiteSpace(rawPath))
                                {
                                    actionExe = ExtractExecutablePath(rawPath);
                                    break;
                                }
                            }
                        }
                        catch { }

                        bool exeInInstall = !string.IsNullOrWhiteSpace(normInstallLoc) &&
                                            !string.IsNullOrWhiteSpace(actionExe) &&
                                            actionExe.StartsWith(normInstallLoc, StringComparison.OrdinalIgnoreCase);
                        bool missingExe = !string.IsNullOrWhiteSpace(actionExe) && !File.Exists(actionExe);
                        string normTask = NormalizeToken(taskName);
                        bool nameMatch = normTask.Length >= 4 &&
                                         ((normAppName.Length >= 4 && normTask.Contains(normAppName, StringComparison.OrdinalIgnoreCase)) ||
                                          appTokens.Any(t => t.Length >= 5 && normTask.Contains(t, StringComparison.OrdinalIgnoreCase)));

                        if ((exeInInstall && missingExe) || (nameMatch && missingExe))
                        {
                            items.Add(new LeftoverItem
                            {
                                Kind = LeftoverItemKind.ScheduledTask,
                                Confidence = exeInInstall ? LeftoverConfidence.High : LeftoverConfidence.Moderate,
                                ConfidenceScore = exeInInstall ? 91 : 79,
                                PathOrKey = taskPath,
                                TargetExecutablePath = actionExe,
                                Reason = LocalizationService.FormatFallback("Scan_Reason_OrphanedTask", "Scheduled task pointing to missing binary: {0}", actionExe),
                                IsSelected = true
                            });
                        }
                    }
                    catch { }
                }

                dynamic subFolders = folder.GetFolders(0);
                foreach (dynamic sub in subFolders)
                {
                    ScanTaskFolderRecursive(sub, normAppName, appTokens, normInstallLoc, items);
                }
            }
            catch { }
        }

        private static void ScanServiceLeftovers(string installLocation, List<LeftoverItem> items)
        {
            if (string.IsNullOrWhiteSpace(installLocation)) return;
            string normInstallLoc = installLocation.TrimEnd('\\') + "\\";

            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var svcs = baseKey.OpenSubKey(@"SYSTEM\CurrentControlSet\Services", writable: false);
                if (svcs == null) return;

                foreach (string svcName in svcs.GetSubKeyNames())
                {
                    if (ServicesManagerService.Instance.IsProtectedCoreService(svcName)) continue;
                    try
                    {
                        using var svcKey = svcs.OpenSubKey(svcName, writable: false);
                        string? imgPath = svcKey?.GetValue("ImagePath")?.ToString();
                        if (string.IsNullOrWhiteSpace(imgPath)) continue;

                        string exe = ExtractExecutablePath(imgPath);
                        if (string.IsNullOrWhiteSpace(exe) || !exe.StartsWith(normInstallLoc, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        bool missingExe = !File.Exists(exe);
                        items.Add(new LeftoverItem
                        {
                            Kind = LeftoverItemKind.Service,
                            Confidence = missingExe ? LeftoverConfidence.High : LeftoverConfidence.Moderate,
                            ConfidenceScore = missingExe ? 94 : 76,
                            PathOrKey = $@"HKLM\SYSTEM\CurrentControlSet\Services\{svcName}",
                            RegistryHive = "HKLM",
                            RegistrySubKey = $@"SYSTEM\CurrentControlSet\Services\{svcName}",
                            TargetExecutablePath = exe,
                            Reason = missingExe
                                ? LocalizationService.FormatFallback("Scan_Reason_ServiceMissing", "Orphaned Windows service targeting missing binary: {0}", exe)
                                : LocalizationService.FormatFallback("Scan_Reason_ServiceInDir", "App-owned Windows service inside install folder: {0}", svcName),
                            IsSelected = missingExe
                        });
                    }
                    catch { }
                }
            }
            catch { }
        }

        public static string ExtractExecutablePath(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return string.Empty;
            string s = Environment.ExpandEnvironmentVariables(command.Trim());
            if (s.StartsWith('"'))
            {
                int endQuote = s.IndexOf('"', 1);
                if (endQuote > 1) return s[1..endQuote];
            }
            int exeIdx = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIdx > 0) return s[..(exeIdx + 4)];
            int sp = s.IndexOf(' ');
            return sp > 0 ? s[..sp] : s;
        }

        private static HashSet<string> BuildSiblingTokenSet(InstalledProgramEntry target, IReadOnlyList<InstalledProgramEntry>? others)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (others == null || string.IsNullOrWhiteSpace(target.Publisher)) return set;

            string normPub = NormalizeToken(target.Publisher);
            if (normPub.Length < 4) return set;

            foreach (var p in others)
            {
                if (string.Equals(p.DisplayName, target.DisplayName, StringComparison.OrdinalIgnoreCase)) continue;
                if (NormalizeToken(p.Publisher).Equals(normPub, StringComparison.OrdinalIgnoreCase))
                {
                    foreach (string t in ExtractMeaningfulTokens(p.DisplayName))
                    {
                        if (t.Length >= 4) set.Add(t);
                    }
                }
            }
            return set;
        }

        public static string NormalizeToken(string? input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;
            return new string(input.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        }

        public static string[] ExtractMeaningfulTokens(string? input)
        {
            if (string.IsNullOrWhiteSpace(input)) return Array.Empty<string>();
            return input
                .Split(new[] { ' ', '-', '_', '.', '(', ')', '[', ']', '/', '\\' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.Trim().ToLowerInvariant())
                .Where(t => t.Length >= 4 && !GenericTokens.Contains(t) && !double.TryParse(t, out _))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static bool IsDangerousRootPath(string path)
        {
            string full = Path.GetFullPath(path).TrimEnd('\\');
            if (full.Length <= 3) return true; // Drive root like C:
            string name = Path.GetFileName(full);
            return ProtectedFolderNames.Contains(name);
        }

        private static IEnumerable<string> SafeGetDirectories(string dir)
        {
            try { return Directory.GetDirectories(dir); }
            catch { return Array.Empty<string>(); }
        }

        internal static long CalculateDirectorySizeCapped(string dir)
        {
            long total = 0;
            int filesScanned = 0;
            try
            {
                foreach (string file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    total += new FileInfo(file).Length;
                    filesScanned++;
                    if (filesScanned >= 4000) break;
                }
            }
            catch { }
            return total;
        }
    }
}
