using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using CryoTweaks.Models;

namespace CryoTweaks.Services
{
    public sealed class AuditTweakRow
    {
        public string Id { get; init; } = string.Empty;
        public string Category { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string SafetyTier { get; init; } = string.Empty;
        public bool IsApplied { get; init; }
        public string CurrentValue { get; init; } = string.Empty;
        public string TargetValue { get; init; } = string.Empty;
        public bool RebootRequired { get; init; }
        public string? Caveat { get; init; }
    }

    public sealed class AuditReport
    {
        public int SchemaVersion { get; init; } = 1;
        public string AppVersion { get; init; } = UpdateService.CurrentVersion;
        public DateTime GeneratedUtc { get; init; } = DateTime.UtcNow;
        public string OsEdition { get; init; } = string.Empty;
        public string BuildNumber { get; init; } = string.Empty;
        public uint ProcessCount { get; init; }
        public uint ThreadCount { get; init; }
        public uint HandleCount { get; init; }
        public double PhysicalUsedMb { get; init; }
        public double PhysicalTotalMb { get; init; }
        public string SvcHostSplitThresholdInKB { get; init; } = "Default";
        public List<AuditTweakRow> Tweaks { get; init; } = new();
        public List<ScheduledTaskInspection> TelemetryTasks { get; init; } = new();
    }

    /// <summary>
    /// Captures and exports live-probed OS configuration audits to JSON or Markdown.
    /// </summary>
    public static class AuditExportService
    {
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        public static AuditReport CaptureAudit(TweakCatalogService? catalog = null, TweakExecutorService? executor = null)
        {
            var cat = catalog ?? TweakCatalogService.Instance;
            var exec = executor ?? TweakExecutorService.Instance;
            var metrics = SystemMetricsService.Capture();
            var (_, _, svcHostVal) = SnapshotService.Instance.RegistryAccessor.ReadValue(
                "HKLM", @"SYSTEM\CurrentControlSet\Control", "SvcHostSplitThresholdInKB");

            var tweaks = new List<AuditTweakRow>();
            foreach (var def in cat.AllTweaks)
            {
                var live = exec.EvaluateState(def, probeTasks: true);
                tweaks.Add(new AuditTweakRow
                {
                    Id = def.Id,
                    Category = def.Category.ToString(),
                    Title = def.TitleEn,
                    SafetyTier = def.SafetyTier.ToString(),
                    IsApplied = live.IsApplied,
                    CurrentValue = live.CurrentValueSummary,
                    TargetValue = live.TargetValueSummary,
                    RebootRequired = def.RebootRequired,
                    Caveat = live.CaveatNotice
                });
            }

            return new AuditReport
            {
                GeneratedUtc = DateTime.UtcNow,
                OsEdition = $"{metrics.ProductName} ({metrics.EditionId})",
                BuildNumber = metrics.BuildNumber.ToString(CultureInfo.InvariantCulture),
                ProcessCount = metrics.ProcessCount,
                ThreadCount = metrics.ThreadCount,
                HandleCount = metrics.HandleCount,
                PhysicalUsedMb = Math.Round(metrics.PhysicalUsedMb, 1),
                PhysicalTotalMb = Math.Round(metrics.PhysicalTotalMb, 1),
                SvcHostSplitThresholdInKB = svcHostVal?.ToString() ?? "Default",
                Tweaks = tweaks,
                TelemetryTasks = ServicesManagerService.Instance.ListKnownTelemetryTasks().ToList()
            };
        }

        public static string BuildAuditJson(AuditReport report) =>
            JsonSerializer.Serialize(report, JsonOptions);

        public static string BuildAuditMarkdown(AuditReport report)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"# CryoTweaks Configuration Audit (v{report.AppVersion})");
            sb.AppendLine();
            sb.AppendLine($"- **Generated (UTC)**: `{report.GeneratedUtc:O}`");
            sb.AppendLine($"- **OS**: {report.OsEdition} Build `{report.BuildNumber}`");
            sb.AppendLine($"- **Kernel Load**: {report.ProcessCount} processes, {report.ThreadCount} threads, {report.HandleCount} handles");
            sb.AppendLine($"- **Physical RAM**: {report.PhysicalUsedMb:0.0} / {report.PhysicalTotalMb:0.0} MB");
            sb.AppendLine($"- **SvcHostSplitThresholdInKB**: `{report.SvcHostSplitThresholdInKB}`");
            sb.AppendLine();
            sb.AppendLine($"## Live-Probed Tweaks ({report.Tweaks.Count(t => t.IsApplied)}/{report.Tweaks.Count} Applied)");
            sb.AppendLine();
            sb.AppendLine("| Category | Tweak ID | Status | Current | Target |");
            sb.AppendLine("|---|---|---|---|---|");
            foreach (var t in report.Tweaks)
            {
                string status = t.IsApplied ? "Applied" : "Default";
                sb.AppendLine($"| {EscapeMd(t.Category)} | `{t.Id}` | {status} | {EscapeMd(t.CurrentValue)} | {EscapeMd(t.TargetValue)} |");
            }

            if (report.TelemetryTasks.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("## Telemetry Scheduled Tasks");
                sb.AppendLine();
                sb.AppendLine("| Task Path | Enabled | State |");
                sb.AppendLine("|---|---|---|");
                foreach (var task in report.TelemetryTasks)
                {
                    sb.AppendLine($"| `{task.TaskPath}` | {(task.Enabled ? "Yes" : "No")} | {EscapeMd(task.State)} |");
                }
            }

            return sb.ToString();
        }

        public static string ExportToFile(string filePath, AuditReport? report = null)
        {
            var r = report ?? CaptureAudit();
            string? dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);

            bool isJson = string.Equals(Path.GetExtension(filePath), ".json", StringComparison.OrdinalIgnoreCase);
            string content = isJson ? BuildAuditJson(r) : BuildAuditMarkdown(r);
            File.WriteAllText(filePath, content, new UTF8Encoding(false));
            ActivityLogService.Instance.Log("Audit", $"Exported configuration audit to '{filePath}'.", ActivitySeverity.Info);
            return filePath;
        }

        private static string EscapeMd(string? text) =>
            string.IsNullOrEmpty(text) ? "" : text.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
    }
}
