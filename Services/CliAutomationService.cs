using System;
using System.IO;
using System.Linq;

namespace CryoTweaks.Services
{
    public enum CliCommandKind
    {
        None,
        Help,
        Preset,
        Tweak,
        UndoLast,
        ScanOrphans,
        AuditExport
    }

    public sealed class CliCommand
    {
        public CliCommandKind Kind { get; init; }
        public string TargetId { get; init; } = string.Empty;
        public string Action { get; init; } = "apply";
        public bool TryRestorePoint { get; init; }
        public string OutputPath { get; init; } = string.Empty;
    }

    /// <summary>
    /// Headless CLI automation parser & executor (/preset, /tweak, /undo-last, /scan-orphans, /audit-export, /help).
    /// Exit codes: 0 = success, 2 = invalid args/ID, 3 = runtime execution failure.
    /// </summary>
    public static class CliAutomationService
    {
        public static bool IsCliInvocation(string[]? args)
        {
            if (args == null || args.Length == 0) return false;
            return args.Any(a =>
                a.Equals("/help", StringComparison.OrdinalIgnoreCase) ||
                a.Equals("-h", StringComparison.OrdinalIgnoreCase) ||
                a.Equals("--help", StringComparison.OrdinalIgnoreCase) ||
                a.Equals("/preset", StringComparison.OrdinalIgnoreCase) ||
                a.Equals("/tweak", StringComparison.OrdinalIgnoreCase) ||
                a.Equals("/undo-last", StringComparison.OrdinalIgnoreCase) ||
                a.Equals("/scan-orphans", StringComparison.OrdinalIgnoreCase) ||
                a.Equals("/audit-export", StringComparison.OrdinalIgnoreCase));
        }

        public static bool TryParse(string[]? args, out CliCommand? command, out string? error)
        {
            command = null;
            error = null;
            if (args == null || args.Length == 0)
            {
                command = new CliCommand { Kind = CliCommandKind.None };
                return true;
            }

            string first = args[0].Trim();
            if (first.Equals("/help", StringComparison.OrdinalIgnoreCase) ||
                first.Equals("-h", StringComparison.OrdinalIgnoreCase) ||
                first.Equals("--help", StringComparison.OrdinalIgnoreCase))
            {
                command = new CliCommand { Kind = CliCommandKind.Help };
                return true;
            }

            if (first.Equals("/preset", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length < 2 || string.IsNullOrWhiteSpace(args[1]))
                {
                    error = "Usage: /preset <BalancedSafe|PrivacyShield|ProGamingLatency|ExtremeLowProcess> [/restore-point]";
                    return false;
                }
                bool rp = args.Skip(2).Any(a => a.Equals("/restore-point", StringComparison.OrdinalIgnoreCase) ||
                                               a.Equals("--restore-point", StringComparison.OrdinalIgnoreCase));
                command = new CliCommand { Kind = CliCommandKind.Preset, TargetId = args[1].Trim(), TryRestorePoint = rp };
                return true;
            }

            if (first.Equals("/tweak", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length < 2 || string.IsNullOrWhiteSpace(args[1]))
                {
                    error = "Usage: /tweak <tweakId> [apply|undo]";
                    return false;
                }
                string action = args.Length >= 3 ? args[2].Trim().ToLowerInvariant() : "apply";
                if (action != "apply" && action != "undo")
                {
                    error = $"Invalid tweak action '{action}'. Expected 'apply' or 'undo'.";
                    return false;
                }
                command = new CliCommand { Kind = CliCommandKind.Tweak, TargetId = args[1].Trim(), Action = action };
                return true;
            }

            if (first.Equals("/undo-last", StringComparison.OrdinalIgnoreCase))
            {
                command = new CliCommand { Kind = CliCommandKind.UndoLast };
                return true;
            }

            if (first.Equals("/scan-orphans", StringComparison.OrdinalIgnoreCase))
            {
                command = new CliCommand { Kind = CliCommandKind.ScanOrphans };
                return true;
            }

            if (first.Equals("/audit-export", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length < 2 || string.IsNullOrWhiteSpace(args[1]))
                {
                    error = "Usage: /audit-export <outputPath.md|outputPath.json>";
                    return false;
                }
                command = new CliCommand { Kind = CliCommandKind.AuditExport, OutputPath = args[1].Trim() };
                return true;
            }

            error = $"Unknown CLI flag '{first}'.";
            return false;
        }

        public static string GetUsageText() =>
            string.Join(Environment.NewLine, new[]
            {
                "CryoTweaks CLI Commands:",
                "  /preset <id> [/restore-point]   Apply BalancedSafe, PrivacyShield, ProGamingLatency, or ExtremeLowProcess",
                "  /tweak <id> [apply|undo]        Apply a single tweak (with snapshot) or undo from its latest snapshot",
                "  /undo-last                      Restore the most recent snapshot",
                "  /scan-orphans                   List installed program entries whose InstallLocation folder is missing",
                "  /audit-export <path>            Export live-probed tweak audit (.md or .json)",
                "  /test-unit | /test | /test-updates   Run automated verification suites",
                "  /help                           Show this help text"
            });

        public static int Execute(CliCommand cmd, TextWriter? output = null)
        {
            var outWriter = output ?? Console.Out;
            try
            {
                switch (cmd.Kind)
                {
                    case CliCommandKind.Help:
                        outWriter.WriteLine(GetUsageText());
                        return 0;

                    case CliCommandKind.Preset:
                    {
                        var preset = PresetsService.Instance.FindPreset(cmd.TargetId);
                        if (preset == null)
                        {
                            outWriter.WriteLine($"Unknown preset '{cmd.TargetId}'.");
                            return 2;
                        }
                        var res = PresetsService.Instance.ApplyPreset(preset, trySystemRestorePoint: cmd.TryRestorePoint);
                        outWriter.WriteLine($"Preset '{preset.Id}': Applied={res.AppliedCount}, Snapshot={res.SnapshotId}, Reboot={res.RebootRequired}");
                        if (res.Errors.Count > 0)
                        {
                            foreach (string e in res.Errors) outWriter.WriteLine($"Error: {e}");
                            return 3;
                        }
                        return 0;
                    }

                    case CliCommandKind.Tweak:
                    {
                        var def = TweakCatalogService.Instance.FindById(cmd.TargetId);
                        if (def == null)
                        {
                            outWriter.WriteLine($"Unknown tweak '{cmd.TargetId}'.");
                            return 2;
                        }
                        if (cmd.Action == "undo")
                        {
                            var undo = TweakExecutorService.Instance.UndoFromLatestSnapshot(def.Id);
                            outWriter.WriteLine($"Undo '{def.Id}': Success={undo.Success}, Restored={undo.RegistryRestored}, Deleted={undo.RegistryDeleted}");
                            return undo.Success ? 0 : 3;
                        }
                        var apply = TweakExecutorService.Instance.Apply(def);
                        outWriter.WriteLine($"Applied '{def.Id}': Snapshot={apply.SnapshotId}, Reboot={apply.RebootRequired}");
                        return apply.Success ? 0 : 3;
                    }

                    case CliCommandKind.UndoLast:
                    {
                        var latest = SnapshotService.Instance.ListSnapshots().FirstOrDefault();
                        if (latest == null)
                        {
                            outWriter.WriteLine("No snapshots available.");
                            return 3;
                        }
                        var res = SnapshotService.Instance.Restore(latest.SnapshotId);
                        outWriter.WriteLine($"Restored snapshot '{latest.SnapshotId}' ({latest.Label}): Reg={res.RegistryRestored}, Del={res.RegistryDeleted}, Svc={res.ServicesRestored}");
                        return res.Success ? 0 : 3;
                    }

                    case CliCommandKind.ScanOrphans:
                    {
                        var orphans = ProgramInventoryService.Instance.LoadInstalledPrograms(includeSystemComponents: false, includeAppx: false)
                            .Where(p => p.IsOrphanedEntry)
                            .ToList();
                        outWriter.WriteLine($"Orphaned entries found: {orphans.Count}");
                        foreach (var o in orphans)
                        {
                            outWriter.WriteLine($"- {o.DisplayName} | {o.InstallLocation} | {o.RegistryHive}\\{o.RegistryKeyPath}");
                        }
                        return 0;
                    }

                    case CliCommandKind.AuditExport:
                    {
                        string path = AuditExportService.ExportToFile(cmd.OutputPath);
                        outWriter.WriteLine($"Exported audit to '{path}'.");
                        return 0;
                    }

                    default:
                        return 2;
                }
            }
            catch (Exception ex)
            {
                outWriter.WriteLine($"Execution failed: {ex.Message}");
                return 3;
            }
        }
    }
}
