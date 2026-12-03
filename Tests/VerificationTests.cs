using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Xml.Linq;
using CryoTweaks.Models;
using CryoTweaks.Services;
using CryoTweaks.Views;
using Microsoft.Win32;

namespace CryoTweaks.Tests
{
    internal sealed class InMemoryRegistryAccessor : IRegistryAccessor
    {
        private readonly Dictionary<string, (RegistryValueKind Kind, object Value)> _store = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _emptyKeys = new(StringComparer.OrdinalIgnoreCase);

        private static string KeyOf(string hive, string subKey, string? name) =>
            $"{hive.ToUpperInvariant()}\\{subKey}::{name ?? ""}";

        private static string SubKeyPrefix(string hive, string subKey) =>
            $"{hive.ToUpperInvariant()}\\{subKey.TrimEnd('\\')}";

        public (bool Existed, RegistryValueKind Kind, object? Value) ReadValue(string hive, string subKey, string? valueName)
        {
            return _store.TryGetValue(KeyOf(hive, subKey, valueName), out var item)
                ? (true, item.Kind, item.Value)
                : (false, RegistryValueKind.None, null);
        }

        public void WriteValue(string hive, string subKey, string? valueName, RegistryValueKind kind, object value)
        {
            _emptyKeys.Add(SubKeyPrefix(hive, subKey));
            _store[KeyOf(hive, subKey, valueName)] = (kind, value);
        }

        public void DeleteValue(string hive, string subKey, string? valueName) =>
            _store.Remove(KeyOf(hive, subKey, valueName));

        public void DeleteSubKeyTree(string hive, string subKey)
        {
            string prefix = SubKeyPrefix(hive, subKey);
            foreach (string k in _store.Keys.Where(k =>
                k.StartsWith(prefix + "::", StringComparison.OrdinalIgnoreCase) ||
                k.StartsWith(prefix + "\\", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                _store.Remove(k);
            }
            foreach (string ek in _emptyKeys.Where(k =>
                k.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                k.StartsWith(prefix + "\\", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                _emptyKeys.Remove(ek);
            }
        }

        public void EnsureSubKey(string hive, string subKey) =>
            _emptyKeys.Add(SubKeyPrefix(hive, subKey));

        public IReadOnlyList<(string SubKey, string? ValueName, RegistryValueKind Kind, object? Value)> EnumerateSubKeyTree(string hive, string subKey)
        {
            string normHive = hive.ToUpperInvariant();
            string prefix = SubKeyPrefix(hive, subKey);
            var list = new List<(string SubKey, string? ValueName, RegistryValueKind Kind, object? Value)>();
            var subKeysWithValues = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var kv in _store)
            {
                int sep = kv.Key.IndexOf("::", StringComparison.Ordinal);
                if (sep <= 0) continue;
                string fullSub = kv.Key[..sep];
                string valName = kv.Key[(sep + 2)..];
                if (!fullSub.Equals(prefix, StringComparison.OrdinalIgnoreCase) &&
                    !fullSub.StartsWith(prefix + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                string relSub = fullSub[(normHive.Length + 1)..];
                subKeysWithValues.Add(fullSub);
                list.Add((relSub, string.IsNullOrEmpty(valName) ? null : valName, kv.Value.Kind, kv.Value.Value));
            }

            foreach (string ek in _emptyKeys)
            {
                if ((ek.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                     ek.StartsWith(prefix + "\\", StringComparison.OrdinalIgnoreCase)) &&
                    !subKeysWithValues.Contains(ek))
                {
                    list.Add((ek[(normHive.Length + 1)..], null, RegistryValueKind.None, null));
                }
            }
            return list;
        }
    }

    public static class VerificationTests
    {
        public static int RunUnitTests() => RunSuite(includeUiTests: false);
        public static int RunAllTests() => RunSuite(includeUiTests: true);

        private static int RunSuite(bool includeUiTests)
        {
            var tests = new List<(string Name, Action Run)>
            {
                ("Settings default CloseToTray is false (0 MB idle exit)", TestSettingsDefaults),
                ("Snapshot capture + binary-safe restore + ExistedBefore deletion", TestSnapshotRoundTrip),
                ("Snapshot SHA-256 tamper protection & .reg v5 export", TestSnapshotIntegrityAndRegExport),
                ("Tweak catalog integrity & Preset ID resolution", TestCatalogAndPresetsIntegrity),
                ("Tweak executor live probe, apply, and 1-click Undo", TestTweakExecutorRoundTrip),
                ("SvcHostSplitThreshold & Core Service Guard", TestProcessReductionAndCoreGuard),
                ("Uninstaller command parsing (MSI + Quoted + Args)", TestUninstallerCommandParsing),
                ("Silent non-MSI command detection (Inno + NSIS + Squirrel)", TestSilentUninstallerResolution),
                ("DeepLeftoverScanner Sibling Publisher Guard", TestDeepScannerSiblingGuard),
                ("DeepLeftoverScanner InstallTrace merge & .lnk target resolution", TestScannerTraceMergeAndShortcutTargets),
                ("Cryo Quarantine stage + restore round-trip (files + Registry)", TestQuarantineRoundTrip),
                ("Install Tracer pre/post directory diff", TestInstallTracerDiff),
                ("ShellExtensionService safety guard & non-destructive toggle", TestShellMenuSafetyAndDisableRoundTrip),
                ("CLI parser & Configuration Audit JSON/Markdown export", TestCliParserAndAuditExport),
                ("AppX protection lock blocks Store removal", TestAppxProtectionLock),
                ("EN/AR Localization ResourceDictionary key parity", TestLocalizationKeyParity)
            };

            if (includeUiTests)
            {
                tests.Add(("SystemMetricsService kernel telemetry non-zero", TestLiveMetricsCapture));
                tests.Add(("MainWindow STA instantiation & centered startup", TestMainWindowStaInstantiation));
            }

            int passed = 0;
            int failed = 0;
            foreach (var (name, run) in tests)
            {
                try
                {
                    run();
                    Console.WriteLine($"[PASS] {name}");
                    passed++;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[FAIL] {name}: {ex.Message}");
                    failed++;
                }
            }

            Console.WriteLine($"CryoTweaks Verification: {passed}/{tests.Count} passed, {failed} failed.");
            return failed == 0 ? 0 : 1;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException(msg);
        }

        private static void TestSettingsDefaults()
        {
            var s = new AppSettings();
            Assert(s.CloseToTray == false, "CloseToTray must default to false.");
            Assert(s.QuarantineDeletedLeftovers, "QuarantineDeletedLeftovers must default to true.");
        }

        private static void TestSnapshotRoundTrip()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"ct_snap_{Guid.NewGuid():N}");
            try
            {
                var reg = new InMemoryRegistryAccessor();
                reg.WriteValue("HKCU", @"Software\TestApp", "ExistingVal", RegistryValueKind.DWord, 42);

                var svc = new SnapshotService(tempDir, reg);
                var snap = svc.Capture("UnitTest", "Tweak", new (string, string, string?)[]
                {
                    ("HKCU", @"Software\TestApp", "ExistingVal"),
                    ("HKCU", @"Software\TestApp", "NewVal")
                });

                reg.WriteValue("HKCU", @"Software\TestApp", "ExistingVal", RegistryValueKind.DWord, 999);
                reg.WriteValue("HKCU", @"Software\TestApp", "NewVal", RegistryValueKind.DWord, 1);

                var res = svc.Restore(snap.SnapshotId);
                Assert(res.RegistryRestored == 1 && res.RegistryDeleted == 1, $"Expected 1 restored & 1 deleted, got {res.RegistryRestored}/{res.RegistryDeleted}");

                var (ex1, _, v1) = reg.ReadValue("HKCU", @"Software\TestApp", "ExistingVal");
                var (ex2, _, _) = reg.ReadValue("HKCU", @"Software\TestApp", "NewVal");
                Assert(ex1 && Equals(v1, 42), "ExistingVal was not restored to 42.");
                Assert(!ex2, "NewVal was not deleted despite ExistedBefore=false.");
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        private static void TestSnapshotIntegrityAndRegExport()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"ct_snap2_{Guid.NewGuid():N}");
            try
            {
                var reg = new InMemoryRegistryAccessor();
                reg.WriteValue("HKLM", @"SOFTWARE\Test", "Mode", RegistryValueKind.DWord, 7);
                var svc = new SnapshotService(tempDir, reg);
                var snap = svc.Capture("ExportCheck", "Manual", new (string, string, string?)[] { ("HKLM", @"SOFTWARE\Test", "Mode") });

                string regPath = Path.Combine(tempDir, "out.reg");
                svc.ExportToRegFile(snap, regPath);
                string content = File.ReadAllText(regPath);
                Assert(content.Contains("Windows Registry Editor Version 5.00", StringComparison.Ordinal), "Missing .reg header.");
                Assert(content.Contains("dword:00000007", StringComparison.Ordinal), "Missing DWORD hex value in .reg export.");

                // Tamper test
                string jsonFile = Path.Combine(tempDir, $"{snap.SnapshotId}.json");
                File.WriteAllText(jsonFile, File.ReadAllText(jsonFile).Replace("ExportCheck", "TamperedLabel", StringComparison.Ordinal));
                bool threw = false;
                try { svc.LoadSnapshot(snap.SnapshotId); } catch (InvalidDataException) { threw = true; }
                Assert(threw, "Tampered snapshot should have thrown InvalidDataException.");
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        private static void TestCatalogAndPresetsIntegrity()
        {
            var all = TweakCatalogService.Instance.AllTweaks;
            Assert(all.Count >= 30, $"Expected >=30 curated tweaks, got {all.Count}");
            Assert(all.Select(t => t.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() == all.Count, "Duplicate Tweak ID detected.");
            foreach (var p in PresetsService.Instance.BuiltInPresets)
            {
                Assert(p.TweakIds.Length >= 10, $"Preset '{p.Id}' has too few tweaks.");
                foreach (string id in p.TweakIds)
                {
                    Assert(TweakCatalogService.Instance.FindById(id) != null, $"Preset '{p.Id}' references missing tweak '{id}'.");
                }
            }
        }

        private static void TestTweakExecutorRoundTrip()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"ct_exec_{Guid.NewGuid():N}");
            try
            {
                var reg = new InMemoryRegistryAccessor();
                var snapSvc = new SnapshotService(tempDir, reg);
                var exec = new TweakExecutorService(snapSvc, reg);
                var tweak = TweakCatalogService.Instance.FindById("shell.show_file_extensions")!;

                reg.WriteValue("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", RegistryValueKind.DWord, 1);
                Assert(!exec.EvaluateState(tweak).IsApplied, "Pre-apply state should be not applied.");

                var apply = exec.Apply(tweak);
                Assert(apply.Success, "Apply should succeed.");
                Assert(exec.EvaluateState(tweak).IsApplied, "Post-apply state should evaluate to Applied.");

                var undo = exec.UndoFromLatestSnapshot(tweak.Id);
                Assert(undo.Success, "Undo should succeed.");
                Assert(!exec.EvaluateState(tweak).IsApplied, "Post-undo state should revert back.");
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        private static void TestProcessReductionAndCoreGuard()
        {
            double kb = SystemMetricsService.RecommendedSvcHostThresholdKb(16384);
            Assert(kb >= 16384 * 1024d, $"SvcHost KB unexpected: {kb}");
            Assert(ServicesManagerService.Instance.IsProtectedCoreService("RpcSs"), "RpcSs must be core protected.");
            bool blocked = !ServicesManagerService.Instance.SetStartType("WinDefend", ServiceStartMode.Disabled, out string? err);
            Assert(blocked && !string.IsNullOrEmpty(err), "Core guard must reject disabling WinDefend.");
        }

        private static void TestUninstallerCommandParsing()
        {
            var (f1, a1) = UninstallerExecutionService.ParseCommand("\"C:\\Program Files\\Test App\\unins000.exe\" /SILENT");
            Assert(f1 == @"C:\Program Files\Test App\unins000.exe" && a1 == "/SILENT", $"Parsed wrong: {f1} | {a1}");

            string msi = UninstallerExecutionService.BuildMsiSilentArgs("MsiExec.exe /I{12345678-1234-1234-1234-1234567890AB}", preferSilent: true);
            Assert(msi.Contains("/X{12345678-1234-1234-1234-1234567890AB}", StringComparison.OrdinalIgnoreCase) && msi.Contains("/qn", StringComparison.OrdinalIgnoreCase), $"Bad MSI silent args: {msi}");
        }

        private static void TestDeepScannerSiblingGuard()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), $"ct_scan_{Guid.NewGuid():N}");
            try
            {
                string pubDir = Path.Combine(tempRoot, "Acme Corp");
                string targetAppDir = Path.Combine(pubDir, "Acme Audio Studio");
                string siblingAppDir = Path.Combine(pubDir, "Acme Video Editor");
                Directory.CreateDirectory(targetAppDir);
                Directory.CreateDirectory(siblingAppDir);
                File.WriteAllText(Path.Combine(targetAppDir, "a.tmp"), "123");

                var target = new InstalledProgramEntry
                {
                    DisplayName = "Acme Audio Studio",
                    Publisher = "Acme Corp",
                    InstallLocation = targetAppDir
                };
                var others = new[]
                {
                    new InstalledProgramEntry { DisplayName = "Acme Video Editor", Publisher = "Acme Corp", InstallLocation = siblingAppDir }
                };

                var result = DeepLeftoverScanner.Instance.Scan(target, LeftoverScanDepth.Moderate, others, new[] { tempRoot });
                Assert(result.Items.Any(i => i.PathOrKey.Equals(targetAppDir, StringComparison.OrdinalIgnoreCase)), "Target app folder missing.");
                Assert(!result.Items.Any(i => i.PathOrKey.Equals(pubDir, StringComparison.OrdinalIgnoreCase)), "Publisher root folder must NOT be flagged when sibling exists.");
                Assert(!result.Items.Any(i => i.PathOrKey.Equals(siblingAppDir, StringComparison.OrdinalIgnoreCase)), "Sibling app folder must NOT be flagged.");
                Assert(result.GuardNotes.Any(n => n.Contains("Sibling Publisher Guard", StringComparison.Ordinal)), "Guard note missing.");
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
            }
        }

        private static void TestQuarantineRoundTrip()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), $"ct_quar_{Guid.NewGuid():N}");
            string qVault = Path.Combine(tempRoot, "Vault");
            string sampleFolder = Path.Combine(tempRoot, "OldApp");
            try
            {
                Directory.CreateDirectory(sampleFolder);
                string sampleFile = Path.Combine(sampleFolder, "config.ini");
                File.WriteAllText(sampleFile, "hello=world");

                var qSvc = new QuarantineService(qVault);
                var items = new[]
                {
                    new LeftoverItem { Kind = LeftoverItemKind.Directory, PathOrKey = sampleFolder, IsSelected = true, SizeBytes = 11 }
                };

                var rep = qSvc.RemoveLeftovers("OldApp", "OldPub", items, useQuarantine: true);
                Assert(rep.RemovedCount == 1 && !string.IsNullOrEmpty(rep.SessionId), "Quarantine failed to stage.");
                Assert(!Directory.Exists(sampleFolder), "Original folder still exists after removal.");

                var (restored, errors) = qSvc.RestoreSession(rep.SessionId!);
                Assert(restored == 1 && errors.Count == 0, "Quarantine restore failed.");
                Assert(File.ReadAllText(sampleFile) == "hello=world", "Restored file content mismatch.");

                // Registry tree + value reversible Quarantine test
                var memReg = new InMemoryRegistryAccessor();
                var snapSvc = new SnapshotService(Path.Combine(tempRoot, "Snaps"), memReg);
                memReg.WriteValue("HKCU", @"Software\OldApp", "Mode", RegistryValueKind.DWord, 3);
                memReg.WriteValue("HKCU", @"Software\OldApp\Nested", "Path", RegistryValueKind.String, @"C:\OldApp");
                memReg.EnsureSubKey("HKCU", @"Software\OldApp\EmptyChild");

                var regItems = new[]
                {
                    new LeftoverItem
                    {
                        Kind = LeftoverItemKind.RegistryKey,
                        PathOrKey = @"HKCU\Software\OldApp",
                        RegistryHive = "HKCU",
                        RegistrySubKey = @"Software\OldApp",
                        IsSelected = true
                    }
                };
                var regRep = qSvc.RemoveLeftovers("OldApp", "OldPub", regItems, useQuarantine: true, snapSvc);
                Assert(regRep.RemovedCount == 1 && !string.IsNullOrEmpty(regRep.SessionId), "Registry quarantine failed to create session.");
                Assert(!memReg.ReadValue("HKCU", @"Software\OldApp", "Mode").Existed, "Registry key should be deleted.");
                string regBackup = Path.Combine(qVault, regRep.SessionId!, "registry-backup.reg");
                Assert(File.Exists(regBackup) && File.ReadAllText(regBackup).Contains("dword:00000003", StringComparison.Ordinal), "Real .reg backup missing DWORD value.");

                var (regRestored, regErrors) = qSvc.RestoreSession(regRep.SessionId!, snapSvc);
                Assert(regRestored >= 2 && regErrors.Count == 0, $"Registry restore failed: {string.Join("; ", regErrors)}");
                var (exMode, _, modeVal) = memReg.ReadValue("HKCU", @"Software\OldApp", "Mode");
                var (exNested, _, nestedVal) = memReg.ReadValue("HKCU", @"Software\OldApp\Nested", "Path");
                Assert(exMode && Equals(modeVal, 3), "Quarantine restore missed HKCU\\Software\\OldApp::Mode.");
                Assert(exNested && Equals(nestedVal, @"C:\OldApp"), "Quarantine restore missed nested Registry value.");
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
            }
        }

        private static void TestSilentUninstallerResolution()
        {
            var inno = new InstalledProgramEntry
            {
                DisplayName = "InnoDemo",
                UninstallString = "\"C:\\Apps\\InnoDemo\\unins000.exe\""
            };
            var rInno = UninstallerExecutionService.ResolveSilentCommand(inno, preferQuiet: true, _ => "Inno Setup");
            Assert(rInno.DetectedKind == "InnoSetup" && rInno.Arguments.Contains("/VERYSILENT", StringComparison.OrdinalIgnoreCase), $"Inno silent failed: {rInno.Arguments}");

            var nsis = new InstalledProgramEntry
            {
                DisplayName = "NsisDemo",
                UninstallString = "\"C:\\Apps\\NsisDemo\\uninstall.exe\""
            };
            var rNsis = UninstallerExecutionService.ResolveSilentCommand(nsis, preferQuiet: true, _ => "Nullsoft Install System");
            Assert(rNsis.DetectedKind == "NSIS" && rNsis.Arguments == "/S", $"NSIS silent failed: {rNsis.Arguments}");

            var squirrel = new InstalledProgramEntry
            {
                DisplayName = "SqDemo",
                UninstallString = "\"C:\\Users\\Demo\\AppData\\Local\\SqDemo\\Update.exe\" --uninstall"
            };
            var rSq = UninstallerExecutionService.ResolveSilentCommand(squirrel, preferQuiet: true, _ => string.Empty);
            Assert(rSq.DetectedKind == "Squirrel" && rSq.Arguments.Contains("-s", StringComparison.OrdinalIgnoreCase), $"Squirrel silent failed: {rSq.Arguments}");

            var explicitQuiet = new InstalledProgramEntry
            {
                DisplayName = "QuietDemo",
                UninstallString = "setup.exe",
                QuietUninstallString = "\"C:\\Apps\\QuietDemo\\setup.exe\" --quiet"
            };
            var rQ = UninstallerExecutionService.ResolveSilentCommand(explicitQuiet, preferQuiet: true);
            Assert(rQ.DetectedKind == "QuietRegistered" && rQ.Arguments == "--quiet", "QuietUninstallString should take priority.");
        }

        private static void TestScannerTraceMergeAndShortcutTargets()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), $"ct_trace_merge_{Guid.NewGuid():N}");
            try
            {
                string installDir = Path.Combine(tempRoot, "WidgetPro");
                string tracedCache = Path.Combine(tempRoot, "WidgetExtraData");
                string shortcutsDir = Path.Combine(tempRoot, "Shortcuts");
                string aliveTarget = Path.Combine(tempRoot, "AliveTool.exe");
                Directory.CreateDirectory(installDir);
                Directory.CreateDirectory(tracedCache);
                Directory.CreateDirectory(shortcutsDir);
                File.WriteAllText(aliveTarget, "ok");

                string deadLnk = Path.Combine(shortcutsDir, "Launch Tool.lnk");
                string aliveLnk = Path.Combine(shortcutsDir, "WidgetPro Live.lnk");
                File.WriteAllText(deadLnk, "lnk");
                File.WriteAllText(aliveLnk, "lnk");

                var target = new InstalledProgramEntry
                {
                    DisplayName = "WidgetPro",
                    InstallLocation = installDir
                };
                var trace = new InstallTraceRecord
                {
                    TraceId = "t1",
                    Label = "WidgetPro Setup",
                    CreatedDirectories = new List<string> { tracedCache }
                };

                var scan = DeepLeftoverScanner.Instance.Scan(target, LeftoverScanDepth.Moderate, customRoots: new[] { tempRoot }, installTrace: trace);
                Assert(scan.Items.Any(i => i.PathOrKey.Equals(tracedCache, StringComparison.OrdinalIgnoreCase) && i.ConfidenceScore == 99), "Traced directory not merged with score 99.");

                var lnkItems = DeepLeftoverScanner.ScanShortcutsForTest(target, new[] { shortcutsDir }, p =>
                    p.Equals(deadLnk, StringComparison.OrdinalIgnoreCase)
                        ? Path.Combine(installDir, "widget.exe")
                        : aliveTarget);

                Assert(lnkItems.Any(i => i.PathOrKey.Equals(deadLnk, StringComparison.OrdinalIgnoreCase) && i.Confidence == LeftoverConfidence.High), "Broken .lnk pointing into InstallLocation missed.");
                Assert(!lnkItems.Any(i => i.PathOrKey.Equals(aliveLnk, StringComparison.OrdinalIgnoreCase)), "Shortcut pointing to existing binary must not be flagged.");
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
            }
        }

        private static void TestShellMenuSafetyAndDisableRoundTrip()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"ct_shell_{Guid.NewGuid():N}");
            try
            {
                var reg = new InMemoryRegistryAccessor();
                var snapSvc = new SnapshotService(tempDir, reg);
                var shellSvc = new ShellExtensionService(snapSvc, reg);

                Assert(ShellExtensionService.IsSystemDll(@"C:\Windows\System32\shell32.dll"), "shell32.dll must classify as system protected.");

                var coreEntry = new ShellMenuEntry
                {
                    Id = "shellex:*:Open",
                    Name = "Open",
                    Kind = ShellMenuEntryKind.ShellEx,
                    Clsid = "{11111111-1111-1111-1111-111111111111}",
                    IsSystemProtected = true
                };
                var (coreOk, _) = shellSvc.SetEntryEnabled(coreEntry, enabled: false);
                Assert(!coreOk, "Core protected shell entry must refuse disable.");

                var thirdParty = new ShellMenuEntry
                {
                    Id = "shellex:*:7-Zip",
                    Name = "7-Zip",
                    Scope = "*",
                    Kind = ShellMenuEntryKind.ShellEx,
                    Clsid = "{23170F69-40C1-278A-1000-000100020000}",
                    IsSystemProtected = false
                };
                var (disOk, disErr) = shellSvc.SetEntryEnabled(thirdParty, enabled: false);
                Assert(disOk && disErr == null && thirdParty.IsDisabled, $"Third-party disable failed: {disErr}");
                Assert(reg.ReadValue("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked", thirdParty.Clsid).Existed, "Blocked CLSID value missing.");

                var restore = snapSvc.Restore(snapSvc.ListSnapshots()[0].SnapshotId);
                Assert(restore.Success && !reg.ReadValue("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked", thirdParty.Clsid).Existed, "Snapshot restore must re-enable shell handler.");
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        private static void TestCliParserAndAuditExport()
        {
            Assert(CliAutomationService.TryParse(new[] { "/preset", "BalancedSafe", "/restore-point" }, out var c1, out _) &&
                   c1 != null && c1.Kind == CliCommandKind.Preset && c1.TryRestorePoint, "CLI /preset parse failed.");
            Assert(CliAutomationService.TryParse(new[] { "/tweak", "shell.show_file_extensions", "undo" }, out var c2, out _) &&
                   c2 != null && c2.Kind == CliCommandKind.Tweak && c2.Action == "undo", "CLI /tweak parse failed.");
            Assert(!CliAutomationService.TryParse(new[] { "/preset" }, out _, out _), "CLI /preset without ID must fail.");

            var sampleReport = new AuditReport
            {
                OsEdition = "Windows 11 Pro (Professional)",
                BuildNumber = "26100",
                ProcessCount = 120,
                ThreadCount = 1500,
                HandleCount = 45000,
                PhysicalUsedMb = 4096,
                PhysicalTotalMb = 16384,
                Tweaks = new List<AuditTweakRow>
                {
                    new() { Id = "shell.show_file_extensions", Category = "ShellVisuals", IsApplied = true, CurrentValue = "HideFileExt=0", TargetValue = "HideFileExt=0" }
                }
            };
            string md = AuditExportService.BuildAuditMarkdown(sampleReport);
            string json = AuditExportService.BuildAuditJson(sampleReport);
            Assert(md.Contains("shell.show_file_extensions", StringComparison.Ordinal) && md.Contains("| ShellVisuals |", StringComparison.Ordinal), "Audit Markdown invalid.");
            Assert(json.Contains("\"SchemaVersion\": 1", StringComparison.Ordinal) && json.Contains("shell.show_file_extensions", StringComparison.Ordinal), "Audit JSON invalid.");
        }

        private static void TestInstallTracerDiff()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), $"ct_trace_{Guid.NewGuid():N}");
            string tracesDir = Path.Combine(tempRoot, "Traces");
            string monRoot = Path.Combine(tempRoot, "ProgRoot");
            try
            {
                Directory.CreateDirectory(monRoot);
                var tracer = new InstallTracerService(tracesDir);
                tracer.StartTrace("DemoInstaller", new[] { monRoot });
                string newlyInstalled = Path.Combine(monRoot, "NewTrackedApp");
                Directory.CreateDirectory(newlyInstalled);

                var diff = tracer.StopAndSaveDiff(includeRegistry: false);
                Assert(diff.CreatedDirectories.Contains(newlyInstalled, StringComparer.OrdinalIgnoreCase), "InstallTracer missed newly created directory.");
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
            }
        }

        private static void TestAppxProtectionLock()
        {
            Assert(AppxManagerService.Instance.Classify("Microsoft.WindowsStore") == AppxSafetyClass.SystemProtected, "Store must be SystemProtected.");
            Assert(AppxManagerService.Instance.Classify("Microsoft.BingWeather") == AppxSafetyClass.SafeBloat, "BingWeather must be SafeBloat.");
            bool refused = !AppxManagerService.Instance.RemovePackageAsync("Microsoft.WindowsStore_22401.1401.0.0_x64__8wekyb3d8bbwe", true).GetAwaiter().GetResult();
            Assert(refused, "SystemProtected package must refuse removal.");
        }

        private static void TestLocalizationKeyParity()
        {
            string baseDir = AppContext.BaseDirectory;
            string projectRoot = Path.GetFullPath(Path.Combine(baseDir, "..", "..", ".."));
            string enPath = File.Exists(Path.Combine(projectRoot, "Resources", "Strings.en.xaml"))
                ? Path.Combine(projectRoot, "Resources", "Strings.en.xaml")
                : Path.Combine(baseDir, "Resources", "Strings.en.xaml");
            string arPath = Path.ChangeExtension(enPath, null)!.Replace(".en", ".ar", StringComparison.Ordinal) + ".xaml";

            if (!File.Exists(enPath) || !File.Exists(arPath)) return;

            var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
            var enKeys = XDocument.Load(enPath).Descendants().Attributes(xNs + "Key").Select(a => a.Value).ToHashSet();
            var arKeys = XDocument.Load(arPath).Descendants().Attributes(xNs + "Key").Select(a => a.Value).ToHashSet();
            Assert(enKeys.SetEquals(arKeys), $"Key mismatch EN={enKeys.Count}, AR={arKeys.Count}");
        }

        private static void TestLiveMetricsCapture()
        {
            var m = SystemMetricsService.Capture();
            Assert(m.ProcessCount > 10 && m.ThreadCount > 20 && m.HandleCount > 100, "Kernel performance counters unavailable.");
            Assert(m.PhysicalTotalMb > 512, "Physical RAM counter invalid.");
        }

        private static void TestMainWindowStaInstantiation()
        {
            Exception? uiEx = null;
            var thread = new System.Threading.Thread(() =>
            {
                try
                {
                    var win = new MainWindow();
                    Assert(win.WindowStartupLocation == System.Windows.WindowStartupLocation.CenterScreen, "MainWindow must open centered.");
                    win.Close();

                    var batchWiz = new UninstallWizardWindow(new[]
                    {
                        (new InstalledProgramEntry { DisplayName = "AppA" }, new LeftoverScanResult { TargetName = "AppA", Depth = LeftoverScanDepth.Moderate }),
                        (new InstalledProgramEntry { DisplayName = "AppB" }, new LeftoverScanResult { TargetName = "AppB", Depth = LeftoverScanDepth.Moderate })
                    }, defaultQuarantine: true);
                    batchWiz.Close();

                    var tracesWin = new InstallTracesWindow();
                    tracesWin.Close();

                    var inspWin = new SnapshotInspectorWindow(new SystemSnapshot
                    {
                        SnapshotId = "test",
                        Label = "Test Snap",
                        TriggerSource = "Manual"
                    });
                    inspWin.Close();
                }
                catch (Exception ex) { uiEx = ex; }
            });
            thread.SetApartmentState(System.Threading.ApartmentState.STA);
            thread.Start();
            thread.Join(15000);
            if (uiEx != null) throw uiEx;
        }
    }
}
