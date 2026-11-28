using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using CryoTweaks.Services;

namespace CryoTweaks.Tests
{
    public static class UpdateVerificationTests
    {
        public static int RunAllTests()
        {
            var tests = new List<(string Name, Action Run)>
            {
                ("Allowed HTTPS GitHub release URLs", TestAllowedUrls),
                ("Release parser prefers Setup for installed and ZIP for portable", TestReleaseParserSelection),
                ("Preview channel vs Stable channel filtering", TestChannelFiltering),
                ("Version comparison semantic ordering", TestVersionOrdering),
                ("ZipSlip extraction guard blocks directory traversal", TestZipSlipGuard),
                ("Protected UpdateRoot + RollbackReadiness verification", TestRollbackReadinessFlow)
            };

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

            Console.WriteLine($"CryoTweaks Updater Verification: {passed}/{tests.Count} passed, {failed} failed.");
            return failed == 0 ? 0 : 1;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException(msg);
        }

        private static void TestAllowedUrls()
        {
            Assert(UpdateService.IsAllowedDownloadUrl("https://github.com/ZerroDevs/CryoTweaks/releases/download/v1.0.0/CryoTweaks-Setup-1.0.0.exe"), "GitHub HTTPS URL rejected.");
            Assert(!UpdateService.IsAllowedDownloadUrl("http://github.com/ZerroDevs/CryoTweaks/releases/download/v1.0.0/a.exe"), "Insecure HTTP must be rejected.");
            Assert(!UpdateService.IsAllowedDownloadUrl("https://evil.example.com/CryoTweaks-Setup-1.0.0.exe"), "Non-GitHub host must be rejected.");
        }

        private static void TestReleaseParserSelection()
        {
            string json = @"{
              ""tag_name"": ""v0.2.0"",
              ""prerelease"": false,
              ""body"": ""Release notes"",
              ""assets"": [
                { ""name"": ""CryoTweaks-Setup-0.2.0.exe"", ""browser_download_url"": ""https://github.com/ZerroDevs/CryoTweaks/releases/download/v0.2.0/CryoTweaks-Setup-0.2.0.exe"", ""digest"": ""sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"" },
                { ""name"": ""CryoTweaks-Update-0.2.0.zip"", ""browser_download_url"": ""https://github.com/ZerroDevs/CryoTweaks/releases/download/v0.2.0/CryoTweaks-Update-0.2.0.zip"" }
              ]
            }";

            using var doc = JsonDocument.Parse(json);
            var setupRel = UpdateService.TryCreateRelease(doc.RootElement, preferSetup: true);
            var zipRel = UpdateService.TryCreateRelease(doc.RootElement, preferSetup: false);
            Assert(setupRel?.AssetKind == UpdateAssetKind.SetupExecutable, "Installed copy should prefer Setup executable.");
            Assert(zipRel?.AssetKind == UpdateAssetKind.UpdateArchive, "Portable copy should prefer Update ZIP.");
        }

        private static void TestChannelFiltering()
        {
            string json = @"[
              { ""tag_name"": ""v0.3.0-preview.1"", ""prerelease"": true, ""assets"": [{ ""name"": ""CryoTweaks-Update-0.3.0.zip"", ""browser_download_url"": ""https://github.com/ZerroDevs/CryoTweaks/releases/download/v0.3.0-preview.1/CryoTweaks-Update-0.3.0.zip"" }] },
              { ""tag_name"": ""v0.2.0"", ""prerelease"": false, ""assets"": [{ ""name"": ""CryoTweaks-Update-0.2.0.zip"", ""browser_download_url"": ""https://github.com/ZerroDevs/CryoTweaks/releases/download/v0.2.0/CryoTweaks-Update-0.2.0.zip"" }] }
            ]";

            using var doc = JsonDocument.Parse(json);
            var stable = UpdateService.SelectReleaseForChannel(doc.RootElement, "Stable", installed: false);
            var preview = UpdateService.SelectReleaseForChannel(doc.RootElement, "Preview", installed: false);
            Assert(stable?.Version == "0.2.0", "Stable channel must skip prereleases.");
            Assert(preview?.Version == "0.3.0" && preview.IsPrerelease, "Preview channel should select prerelease.");
        }

        private static void TestVersionOrdering()
        {
            Assert(UpdateService.IsUpdateAvailable("0.0.101", "0.0.100"), "0.0.101 > 0.0.100");
            Assert(!UpdateService.IsUpdateAvailable("0.0.100", "0.0.100"), "Same version not newer.");
            Assert(!UpdateService.IsUpdateAvailable("0.0.99", "0.0.100"), "Older version not newer.");
        }

        private static void TestZipSlipGuard()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"ct_zip_{Guid.NewGuid():N}");
            string zipPath = Path.Combine(tempDir, "evil.zip");
            string extractDir = Path.Combine(tempDir, "out");
            try
            {
                Directory.CreateDirectory(tempDir);
                using (var arch = ZipFile.Open(zipPath, ZipArchiveMode.Create))
                {
                    var e = arch.CreateEntry(@"..\..\escape.txt");
                    using var sw = new StreamWriter(e.Open());
                    sw.Write("bad");
                }

                bool threw = false;
                try { UpdateService.SafeExtractZip(zipPath, extractDir); } catch (InvalidOperationException) { threw = true; }
                Assert(threw, "ZipSlip entry must throw InvalidOperationException.");
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        private static void TestRollbackReadinessFlow()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), $"ct_upd_test_{Guid.NewGuid():N}");
            try
            {
                UpdateStorage.SetTestRoot(tempRoot);
                UpdateStorage.EnsureUpdateRoot();
                UpdateBackupService.CreateBackup("0.0.100");
                var readiness = RollbackReadinessService.VerifyForTest();
                Assert(readiness.Ready, $"Expected rollback readiness true, got error key: {readiness.ErrorKey}");
                Assert(readiness.FileCount > 0 && readiness.SizeBytes > 0, "Backup counts invalid.");
            }
            finally
            {
                UpdateStorage.SetTestRoot(null);
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
            }
        }
    }
}
