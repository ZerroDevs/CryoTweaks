using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CryoTweaks.Models;
using Microsoft.Win32;

namespace CryoTweaks.Services
{
    public enum AppxSafetyClass
    {
        SafeBloat,
        OptionalFeature,
        SystemProtected
    }

    public sealed class AppxPackageEntry
    {
        public string Name { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string PackageFullName { get; set; } = string.Empty;
        public string PackageFamilyName { get; set; } = string.Empty;
        public string PublisherDisplayName { get; set; } = string.Empty;
        public string Version { get; set; } = string.Empty;
        public string InstallLocation { get; set; } = string.Empty;
        public AppxSafetyClass Classification { get; set; }
    }

    /// <summary>
    /// Fast Registry-indexed AppX inventory + SafeBloat/OptionalFeature/SystemProtected guard + removal & history tracking.
    /// </summary>
    public sealed class AppxManagerService
    {
        public static AppxManagerService Instance { get; } = new();

        private static readonly string[] SystemProtectedPrefixes =
        {
            "Microsoft.WindowsStore",
            "Microsoft.StorePurchaseApp",
            "Microsoft.DesktopAppInstaller",
            "Microsoft.VCLibs",
            "Microsoft.UI.Xaml",
            "Microsoft.NET.Native",
            "Microsoft.WindowsAppRuntime",
            "Microsoft.Windows.ShellExperienceHost",
            "Microsoft.Windows.StartMenuExperienceHost",
            "Microsoft.Windows.Search",
            "Microsoft.LockApp",
            "Microsoft.AAD.BrokerPlugin",
            "Microsoft.AccountsControl",
            "Microsoft.Windows.CloudExperienceHost",
            "Microsoft.SecHealthUI",
            "Microsoft.WindowsTerminal",
            "Microsoft.WindowsNotepad",
            "Microsoft.Paint",
            "Microsoft.Win32WebViewHost",
            "Microsoft.AsyncTextService",
            "Microsoft.BioEnrollment",
            "Microsoft.CredDialogHost",
            "Microsoft.ECApp",
            "Microsoft.MicrosoftEdgeDevToolsClient",
            "Microsoft.XboxGameCallableUI",
            "Microsoft.Windows.OOBENetwork",
            "Microsoft.Windows.PeopleExperienceHost",
            "Microsoft.Windows.PinningConfirmationDialog",
            "Microsoft.Windows.PrintQueueActionCenter",
            "Microsoft.Windows.CapturePicker",
            "Microsoft.Windows.CallingShellApp",
            "Microsoft.Windows.AssignedAccessLockApp",
            "Microsoft.Windows.ContentDeliveryManager",
            "Microsoft.Windows.ParentalControls",
            "Microsoft.Windows.NarratorQuickStart",
            "Microsoft.Windows.XGpuEjectDialog",
            "Microsoft.LanguageExperiencePack",
            "Microsoft.Services.Store.Engagement",
            "Microsoft.Advertising.Xaml",
            "Microsoft.VP9VideoExtensions",
            "Microsoft.WebMediaExtensions",
            "Microsoft.WebpImageExtension",
            "Microsoft.HEIFImageExtension",
            "Microsoft.HEVCVideoExtension",
            "Microsoft.RawImageExtension",
            "Microsoft.AV1VideoExtension",
            "Microsoft.MPEG2VideoExtension",
            "Microsoft.ApplicationCompatibilityEnhancements",
            "MicrosoftWindows.UndockedDevKit",
            "MicrosoftWindows.5",
            "MicrosoftWindows.LKG"
        };

        private static readonly string[] SafeBloatKeywords =
        {
            "BingNews", "BingWeather", "BingSports", "BingFinance", "BingSearch",
            "Clipchamp", "Copilot", "Disney", "Spotify", "TikTok", "Facebook", "Instagram",
            "Netflix", "PrimeVideo", "Solitaire", "Getstarted", "GetHelp",
            "WindowsFeedbackHub", "OfficeHub", "OutlookForWindows", "OneNote",
            "People", "SkypeApp", "Teams", "Todos", "Whiteboard", "ZuneMusic", "ZuneVideo",
            "YourPhone", "DevHome", "QuickAssist", "MixedReality", "3DBuilder", "Print3D",
            "XboxGamingOverlay", "XboxIdentityProvider", "GamingApp"
        };

        private AppxManagerService() { }

        public AppxSafetyClass Classify(string packageName)
        {
            if (SystemProtectedPrefixes.Any(p => packageName.StartsWith(p, StringComparison.OrdinalIgnoreCase)) ||
                packageName.StartsWith("MicrosoftWindows.Client", StringComparison.OrdinalIgnoreCase) ||
                packageName.StartsWith("windows.immersivecontrolpanel", StringComparison.OrdinalIgnoreCase) ||
                packageName.StartsWith("1527c705", StringComparison.OrdinalIgnoreCase) ||
                packageName.StartsWith("c5e2524a", StringComparison.OrdinalIgnoreCase) ||
                packageName.StartsWith("E2A4F912", StringComparison.OrdinalIgnoreCase) ||
                packageName.StartsWith("F46D4000", StringComparison.OrdinalIgnoreCase) ||
                IsOpaqueWindowsComponent(packageName))
            {
                return AppxSafetyClass.SystemProtected;
            }

            if (SafeBloatKeywords.Any(k => packageName.Contains(k, StringComparison.OrdinalIgnoreCase)))
            {
                return AppxSafetyClass.SafeBloat;
            }

            return AppxSafetyClass.OptionalFeature;
        }

        private static bool IsOpaqueWindowsComponent(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            // Filter numeric Store stub bundles (e.g. 61869720.Voiess) or raw hex GUID packages
            if (char.IsDigit(name[0]) && name.Contains('.', StringComparison.Ordinal)) return true;
            if (Guid.TryParse(name, out _)) return true;
            return false;
        }

        public IReadOnlyList<AppxPackageEntry> EnumerateInstalledPackages()
        {
            var results = new List<AppxPackageEntry>();
            var seenFullNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                using var packagesRoot = Registry.CurrentUser.OpenSubKey(
                    @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
                if (packagesRoot != null)
                {
                    foreach (string fullName in packagesRoot.GetSubKeyNames())
                    {
                        if (!seenFullNames.Add(fullName)) continue;
                        using var pkgKey = packagesRoot.OpenSubKey(fullName);
                        if (pkgKey == null) continue;

                        string packageName = ExtractPackageShortName(fullName);
                        string? rawDisplay = pkgKey.GetValue("DisplayName")?.ToString();
                        string friendly = CleanDisplayName(rawDisplay, packageName);
                        string? loc = pkgKey.GetValue("PackageRootFolder")?.ToString();
                        string family = ExtractFamilyName(fullName);

                        results.Add(new AppxPackageEntry
                        {
                            Name = packageName,
                            DisplayName = friendly,
                            PackageFullName = fullName,
                            PackageFamilyName = family,
                            PublisherDisplayName = fullName.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) ? "Microsoft" : "Store Publisher",
                            Version = ExtractVersion(fullName),
                            InstallLocation = loc ?? string.Empty,
                            Classification = Classify(packageName)
                        });
                    }
                }
            }
            catch
            {
                // Ignore registry access failure.
            }

            return results
                .OrderBy(p => p.Classification == AppxSafetyClass.SafeBloat ? 0 : p.Classification == AppxSafetyClass.OptionalFeature ? 1 : 2)
                .ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public async Task<bool> RemovePackageAsync(string packageFullName, bool deprovision, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(packageFullName)) return false;
            string shortName = ExtractPackageShortName(packageFullName);
            if (Classify(shortName) == AppxSafetyClass.SystemProtected)
            {
                return false;
            }

            string escapedFull = packageFullName.Replace("'", "''");
            string escapedShort = shortName.Replace("'", "''");
            var script = new StringBuilder();
            script.Append($"Remove-AppxPackage -Package '{escapedFull}' -ErrorAction SilentlyContinue; ");
            if (deprovision)
            {
                script.Append($"Get-AppxProvisionedPackage -Online | Where-Object {{ $_.DisplayName -eq '{escapedShort}' }} | Remove-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Out-Null; ");
            }

            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script.ToString()));
            try
            {
                using var proc = Process.Start(new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {encoded}",
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                if (proc == null) return false;
                await proc.WaitForExitAsync(ct);

                var s = SettingsService.Instance.Current;
                s.RemovedAppxHistory.RemoveAll(r => string.Equals(r.PackageName, shortName, StringComparison.OrdinalIgnoreCase));
                s.RemovedAppxHistory.Insert(0, new RemovedAppxRecord
                {
                    PackageName = shortName,
                    DisplayName = CleanDisplayName(null, shortName),
                    PackageFamilyName = ExtractFamilyName(packageFullName),
                    RemovedUtc = DateTime.UtcNow,
                    Deprovisioned = deprovision
                });
                if (s.RemovedAppxHistory.Count > 50) s.RemovedAppxHistory.RemoveRange(50, s.RemovedAppxHistory.Count - 50);
                SettingsService.Instance.Save();

                ActivityLogService.Instance.Log("AppX", $"Removed AppX package '{shortName}' (deprovisioned={deprovision}).", ActivitySeverity.Info);
                return proc.ExitCode == 0;
            }
            catch
            {
                return false;
            }
        }

        public string BuildReinstallStoreUri(string packageFamilyName) =>
            $"ms-windows-store://pdp/?PFN={Uri.EscapeDataString(packageFamilyName)}";

        private static string ExtractPackageShortName(string fullName)
        {
            int idx = fullName.IndexOf('_');
            return idx > 0 ? fullName[..idx] : fullName;
        }

        private static string ExtractVersion(string fullName)
        {
            var parts = fullName.Split('_');
            return parts.Length > 1 ? parts[1] : string.Empty;
        }

        private static string ExtractFamilyName(string fullName)
        {
            var parts = fullName.Split('_');
            return parts.Length >= 5 ? $"{parts[0]}_{parts[^1]}" : fullName;
        }

        private static string CleanDisplayName(string? raw, string fallbackShortName)
        {
            if (!string.IsNullOrWhiteSpace(raw) && !raw.StartsWith("@{", StringComparison.Ordinal) && !raw.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase))
            {
                return raw.Trim();
            }
            return fallbackShortName
                .Replace("MicrosoftWindows.", "", StringComparison.OrdinalIgnoreCase)
                .Replace("Microsoft.", "", StringComparison.OrdinalIgnoreCase)
                .Replace("Windows.", "", StringComparison.OrdinalIgnoreCase);
        }
    }
}
