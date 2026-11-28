using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CryoTweaks.Services
{
    public enum UpdateAssetKind
    {
        SetupExecutable,
        UpdateArchive
    }

    public sealed record ReleaseInfo(
        string Version,
        string Tag,
        string Notes,
        string DownloadUrl,
        string FileName,
        UpdateAssetKind AssetKind,
        string? ExpectedSha256,
        string? Sha256AssetUrl,
        bool IsPrerelease = false,
        string? HtmlUrl = null);

    public sealed record PreparedUpdate(
        ReleaseInfo Release,
        string PackagePath,
        string LaunchTargetPath,
        string Sha256,
        string? ExtractedDirectory = null);

    public sealed record UpdateDownloadProgress(
        long BytesReceived,
        long? TotalBytes,
        double BytesPerSecond,
        int Percent,
        TimeSpan? Remaining);

    /// <summary>
    /// GitHub Releases updater for ZerroDevs/CryoTweaks with SHA-256 + HTTPS + ACL hardening.
    /// </summary>
    public sealed class UpdateService
    {
        private const string RepoSlug = "ZerroDevs/CryoTweaks";
        private const string LatestReleaseApi = "https://api.github.com/repos/" + RepoSlug + "/releases/latest";
        private const string ReleasesApi = "https://api.github.com/repos/" + RepoSlug + "/releases?per_page=20";
        private const long MaxDownloadBytes = 512L * 1024 * 1024;
        private const int MaxReleaseNotesLength = 2400;
        private static readonly Regex VersionPattern = new(@"(?<![\d.])(\d+)\.(\d+)\.(\d+)(?![\d.])", RegexOptions.Compiled);
        private static readonly Regex HtmlTagPattern = new(@"<[^>]+>", RegexOptions.Compiled);
        private static readonly HttpClient Http = CreateHttpClient();
        private static string? _currentVersion;
        private static readonly Dictionary<string, (string? ETag, ReleaseInfo? Release)> ChannelCaches = new(StringComparer.OrdinalIgnoreCase);

        public static UpdateService Instance { get; } = new();
        public static string CurrentVersion => _currentVersion ??= ReadInstalledVersion();

        public async Task<ReleaseInfo?> GetLatestReleaseAsync(CancellationToken ct = default)
        {
            string channel = NormalizeChannel(SettingsService.Instance.Current.UpdateChannel);
            string api = channel == "Preview" ? ReleasesApi : LatestReleaseApi;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(20));

            using var req = new HttpRequestMessage(HttpMethod.Get, api);
            req.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
            lock (ChannelCaches)
            {
                if (ChannelCaches.TryGetValue(channel, out var cached) && !string.IsNullOrWhiteSpace(cached.ETag))
                {
                    req.Headers.TryAddWithoutValidation("If-None-Match", cached.ETag);
                }
            }

            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.NotModified)
            {
                lock (ChannelCaches)
                {
                    if (ChannelCaches.TryGetValue(channel, out var cached) && cached.Release != null) return cached.Release;
                }
            }

            if (resp.StatusCode == HttpStatusCode.NotFound) return null;
            resp.EnsureSuccessStatusCode();

            await using var stream = await resp.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeoutCts.Token).ConfigureAwait(false);

            bool installed = UpdateInstallationService.IsInstalled();
            ReleaseInfo? release = SelectReleaseForChannel(doc.RootElement, channel, installed);

            lock (ChannelCaches)
            {
                ChannelCaches[channel] = (resp.Headers.ETag?.Tag, release);
            }
            return release;
        }

        public static bool IsUpdateAvailable(string latestVersion, string currentVersion)
        {
            if (!TryParseVersion(latestVersion, out var latest)) return false;
            if (!TryParseVersion(currentVersion, out var current)) return true;
            return latest > current;
        }

        public static bool TryParseVersion(string? raw, out Version version)
        {
            version = new Version(0, 0, 0);
            if (string.IsNullOrWhiteSpace(raw)) return false;
            var match = VersionPattern.Match(raw);
            if (!match.Success) return false;
            return Version.TryParse($"{match.Groups[1].Value}.{match.Groups[2].Value}.{match.Groups[3].Value}", out version!);
        }

        internal static string NormalizeChannel(string? ch) =>
            string.Equals(ch, "Preview", StringComparison.OrdinalIgnoreCase) ? "Preview" : "Stable";

        internal static ReleaseInfo? SelectReleaseForChannel(JsonElement root, string channel, bool installed)
        {
            if (root.ValueKind != JsonValueKind.Array)
            {
                var single = TryCreateRelease(root, installed);
                return single is { IsPrerelease: false } || channel == "Preview" ? single : null;
            }

            foreach (var elem in root.EnumerateArray())
            {
                if (elem.TryGetProperty("draft", out var dr) && dr.ValueKind == JsonValueKind.True) continue;
                bool isPre = elem.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True;
                if (channel == "Stable" && isPre) continue;
                var candidate = TryCreateRelease(elem, installed);
                if (candidate != null) return candidate;
            }
            return null;
        }

        internal static ReleaseInfo? TryCreateRelease(JsonElement root, bool preferSetup)
        {
            if (root.ValueKind != JsonValueKind.Object) return null;
            string tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            if (!TryParseVersion(tag, out var parsedVer)) return null;
            string version = $"{parsedVer.Major}.{parsedVer.Minor}.{parsedVer.Build}";
            bool isPre = root.TryGetProperty("prerelease", out var pr) && pr.ValueKind == JsonValueKind.True;
            string notes = NormalizeReleaseNotes(root.TryGetProperty("body", out var bd) ? bd.GetString() : null);
            string? htmlUrl = root.TryGetProperty("html_url", out var hu) ? hu.GetString() : null;

            if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;

            JsonElement? setupAsset = null;
            JsonElement? liteSetupAsset = null;
            JsonElement? zipAsset = null;
            var shaAssets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var a in assets.EnumerateArray())
            {
                string name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                string url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() ?? "" : "";
                if (!IsAllowedDownloadUrl(url)) continue;

                if (name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase))
                {
                    shaAssets[name[..^7]] = url;
                }
                else if (name.StartsWith("CryoTweaks-Setup-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    setupAsset = a;
                }
                else if (name.StartsWith("CryoTweaks-Lite-Setup-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    liteSetupAsset = a;
                }
                else if (name.StartsWith("CryoTweaks-Update-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    zipAsset = a;
                }
            }

            JsonElement? chosen = preferSetup ? (setupAsset ?? liteSetupAsset ?? zipAsset) : (zipAsset ?? setupAsset ?? liteSetupAsset);
            if (chosen == null) return null;

            string fileName = chosen.Value.GetProperty("name").GetString()!;
            string dlUrl = chosen.Value.GetProperty("browser_download_url").GetString()!;
            UpdateAssetKind kind = fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                ? UpdateAssetKind.UpdateArchive
                : UpdateAssetKind.SetupExecutable;

            string? expectedSha = null;
            if (chosen.Value.TryGetProperty("digest", out var dig) && dig.GetString() is string ds &&
                ds.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                expectedSha = ds[7..].Trim();
            }

            shaAssets.TryGetValue(fileName, out string? shaUrl);

            return new ReleaseInfo(version, tag, notes, dlUrl, fileName, kind, expectedSha, shaUrl, isPre, htmlUrl);
        }

        public async Task<PreparedUpdate> DownloadAndVerifyAsync(
            ReleaseInfo release,
            IProgress<UpdateDownloadProgress>? progress = null,
            CancellationToken ct = default)
        {
            if (!IsAllowedDownloadUrl(release.DownloadUrl))
            {
                throw new InvalidOperationException("Download URL rejected by security allowlist.");
            }

            UpdateStorage.EnsureUpdateRoot();
            string pkgPath = Path.Combine(UpdateStorage.DownloadsRoot, Path.GetFileName(release.FileName));
            if (File.Exists(pkgPath)) File.Delete(pkgPath);

            using (var resp = await Http.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                long? total = resp.Content.Headers.ContentLength;
                if (total > MaxDownloadBytes) throw new InvalidOperationException("Asset exceeds 512 MB cap.");

                await using var net = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var fs = new FileStream(pkgPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                byte[] buf = new byte[81920];
                long received = 0;
                var sw = Stopwatch.StartNew();
                int read;
                while ((read = await net.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                {
                    received += read;
                    if (received > MaxDownloadBytes) throw new InvalidOperationException("Downloaded bytes exceeded limit.");
                    await fs.WriteAsync(buf.AsMemory(0, read), ct).ConfigureAwait(false);

                    double bps = sw.Elapsed.TotalSeconds > 0.1 ? received / sw.Elapsed.TotalSeconds : 0;
                    int pct = total.HasValue && total.Value > 0 ? (int)Math.Clamp(received * 100L / total.Value, 0, 100) : 0;
                    progress?.Report(new UpdateDownloadProgress(received, total, bps, pct, null));
                }
            }

            string? expectedSha = release.ExpectedSha256;
            if (string.IsNullOrWhiteSpace(expectedSha) && !string.IsNullOrWhiteSpace(release.Sha256AssetUrl))
            {
                expectedSha = await FetchExpectedSha256Async(release.Sha256AssetUrl, release.FileName, ct).ConfigureAwait(false);
            }

            string actualSha = UpdateBackupService.ComputeHash(pkgPath);
            if (!string.IsNullOrWhiteSpace(expectedSha) &&
                !string.Equals(actualSha, expectedSha.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(pkgPath);
                throw new InvalidOperationException("SHA-256 verification failed for downloaded update.");
            }

            if (release.AssetKind == UpdateAssetKind.SetupExecutable)
            {
                AuthenticodeVerifier.VerifyOrAllowUnsigned(pkgPath);
                return new PreparedUpdate(release, pkgPath, pkgPath, actualSha);
            }

            string extractDir = Path.Combine(UpdateStorage.DownloadsRoot, $"extract-{release.Version}");
            if (Directory.Exists(extractDir)) Directory.Delete(extractDir, true);
            SafeExtractZip(pkgPath, extractDir);

            string exe = Path.Combine(extractDir, "CryoTweaks.exe");
            if (!File.Exists(exe)) throw new InvalidOperationException("CryoTweaks.exe missing inside update archive.");
            AuthenticodeVerifier.VerifyOrAllowUnsigned(exe);
            return new PreparedUpdate(release, pkgPath, exe, actualSha, extractDir);
        }

        public void LaunchPreparedUpdate(PreparedUpdate update)
        {
            if (SettingsService.Instance.Current.SaveRollbackOnUpdate)
            {
                UpdateBackupService.CreateBackup(CurrentVersion);
            }

            string? updateId = UpdateCompletionService.RecordPending(CurrentVersion, update.Release.Version);

            if (update.Release.AssetKind == UpdateAssetKind.SetupExecutable)
            {
                if (!string.IsNullOrEmpty(updateId)) UpdateCompletionService.MarkApplied(updateId);
                Process.Start(new ProcessStartInfo
                {
                    FileName = update.PackagePath,
                    Arguments = "/SILENT /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS",
                    UseShellExecute = true,
                    Verb = "runas"
                });
                return;
            }

            // Zip swap via PowerShell script
            string scriptPath = Path.Combine(UpdateStorage.UpdateRoot, $"apply-update-{Guid.NewGuid():N}.ps1");
            string appDir = AppContext.BaseDirectory.TrimEnd('\\');
            int pid = Environment.ProcessId;
            string script = $@"
$ErrorActionPreference = 'Stop'
try {{ Wait-Process -Id {pid} -Timeout 25 -ErrorAction SilentlyContinue }} catch {{}}
Start-Sleep -Milliseconds 400
Copy-Item -Path '{update.ExtractedDirectory!.Replace("'", "''")}\*' -Destination '{appDir.Replace("'", "''")}' -Recurse -Force
Start-Process -FilePath '{Path.Combine(appDir, "CryoTweaks.exe").Replace("'", "''")}'
Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue
";
            File.WriteAllText(scriptPath, script, Encoding.UTF8);
            if (!string.IsNullOrEmpty(updateId)) UpdateCompletionService.MarkApplied(updateId);
            Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        }

        public static bool IsAllowedDownloadUrl(string? url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
            return uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
                   uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
                   uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase);
        }

        internal static void SafeExtractZip(string zipPath, string destinationDir)
        {
            Directory.CreateDirectory(destinationDir);
            string destRoot = Path.GetFullPath(destinationDir).TrimEnd('\\') + "\\";
            using var archive = ZipFile.OpenRead(zipPath);
            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                string full = Path.GetFullPath(Path.Combine(destRoot, entry.FullName));
                if (!full.StartsWith(destRoot, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("Zip entry escapes target folder (ZipSlip rejected).");
                }
                string? dir = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                entry.ExtractToFile(full, overwrite: true);
            }
        }

        private async Task<string?> FetchExpectedSha256Async(string shaUrl, string targetFileName, CancellationToken ct)
        {
            if (!IsAllowedDownloadUrl(shaUrl)) return null;
            string text = await Http.GetStringAsync(shaUrl, ct).ConfigureAwait(false);
            foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string t = line.Trim();
                if (t.Contains(targetFileName, StringComparison.OrdinalIgnoreCase) || !t.Contains(' '))
                {
                    string hex = t.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
                    if (hex.Length == 64 && hex.All(Uri.IsHexDigit)) return hex;
                }
            }
            return null;
        }

        private static string ReadInstalledVersion()
        {
            try
            {
                string vf = Path.Combine(AppContext.BaseDirectory, "VERSION");
                if (File.Exists(vf))
                {
                    string v = File.ReadAllText(vf).Trim();
                    if (TryParseVersion(v, out _)) return v;
                }
            }
            catch { }
            var asmVer = Assembly.GetExecutingAssembly().GetName().Version;
            return asmVer != null ? $"{asmVer.Major}.{asmVer.Minor}.{asmVer.Build}" : "0.0.100";
        }

        private static string NormalizeReleaseNotes(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string clean = HtmlTagPattern.Replace(raw, " ").Trim();
            return clean.Length > MaxReleaseNotesLength ? clean[..MaxReleaseNotesLength] + "..." : clean;
        }

        private static HttpClient CreateHttpClient()
        {
            var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CryoTweaks", "1.0"));
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            return client;
        }
    }
}
