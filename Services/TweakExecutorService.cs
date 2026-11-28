using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.ServiceProcess;
using CryoTweaks.Models;

namespace CryoTweaks.Services
{
    public sealed class TweakApplyResult
    {
        public bool Success { get; init; }
        public string TweakId { get; init; } = string.Empty;
        public string SnapshotId { get; init; } = string.Empty;
        public bool RebootRequired { get; init; }
        public List<string> Errors { get; init; } = new();
    }

    /// <summary>
    /// Live-probes OS state for any tweak, captures snapshot baselines, applies mutations, and performs 1-click Undo.
    /// </summary>
    public sealed class TweakExecutorService
    {
        public static TweakExecutorService Instance { get; } = new(
            SnapshotService.Instance,
            SnapshotService.Instance.RegistryAccessor);

        private readonly SnapshotService _snapshotService;
        private readonly IRegistryAccessor _registry;

        public TweakExecutorService(SnapshotService snapshotService, IRegistryAccessor registry)
        {
            _snapshotService = snapshotService;
            _registry = registry;
        }

        public TweakLiveState EvaluateState(TweakDefinition def, bool probeTasks = false)
        {
            bool allMatched = true;
            var currentParts = new List<string>();
            var targetParts = new List<string>();

            foreach (var reg in def.RegistryMutations)
            {
                var (existed, _, val) = _registry.ReadValue(reg.Hive, reg.SubKey, reg.ValueName);
                object? target = reg.ResolveApplyValue();
                string label = string.IsNullOrEmpty(reg.ValueName) ? "(Default)" : reg.ValueName;

                if (reg.DeleteOnApply)
                {
                    if (existed) allMatched = false;
                    currentParts.Add($"{label}: {(existed ? val : "Missing")}");
                    targetParts.Add($"{label}: Deleted");
                }
                else
                {
                    bool equal = existed && ValuesEqual(val, target);
                    if (!equal) allMatched = false;
                    currentParts.Add($"{label}={(existed ? FormatVal(val) : "Unset")}");
                    targetParts.Add($"{label}={FormatVal(target)}");
                }
            }

            foreach (var svc in def.ServiceMutations)
            {
                var inspected = ServicesManagerService.Instance.InspectService(svc.ServiceName);
                if (inspected == null)
                {
                    currentParts.Add($"{svc.ServiceName}: N/A");
                    targetParts.Add($"{svc.ServiceName}={(ServiceStartMode)svc.TargetStartType}");
                    continue;
                }

                bool matches = (int)inspected.StartType == svc.TargetStartType && (!svc.StopServiceIfRunning || !inspected.IsRunning);
                if (!matches) allMatched = false;
                currentParts.Add($"{svc.ServiceName}={inspected.StartType}");
                targetParts.Add($"{svc.ServiceName}={(ServiceStartMode)svc.TargetStartType}");
            }

            if (probeTasks && def.TelemetryTaskPathsToDisable.Count > 0)
            {
                int enabledCount = 0;
                foreach (string taskPath in def.TelemetryTaskPathsToDisable)
                {
                    var t = ServicesManagerService.Instance.InspectScheduledTask(taskPath);
                    if (t != null && t.Enabled) enabledCount++;
                }
                if (enabledCount > 0) allMatched = false;
                currentParts.Add($"Active telemetry tasks: {enabledCount}/{def.TelemetryTaskPathsToDisable.Count}");
                targetParts.Add("Active telemetry tasks: 0");
            }
            else if (def.TelemetryTaskPathsToDisable.Count > 0)
            {
                // Avoid COM calls per list refresh; check latest snapshot marker if available, else mark pending inspect.
                var lastSnap = _snapshotService.ListSnapshots()
                    .FirstOrDefault(s => string.Equals(s.TweakOrPresetId, def.Id, StringComparison.OrdinalIgnoreCase));
                currentParts.Add($"{def.TelemetryTaskPathsToDisable.Count} tasks tracked");
                targetParts.Add("Disabled");
                if (lastSnap == null) allMatched = false;
            }

            var matchingSnap = _snapshotService.ListSnapshots()
                .FirstOrDefault(s => string.Equals(s.TweakOrPresetId, def.Id, StringComparison.OrdinalIgnoreCase));

            string? caveat = null;
            if (def.RequiresEnterpriseForFullEffect)
            {
                var metrics = SystemMetricsService.Capture();
                if (!metrics.SupportsLowTelemetryPolicy)
                {
                    caveat = LocalizationService.IsArabic
                        ? (def.EditionCaveatNoteAr.FirstOrDefault() ?? "")
                        : (def.EditionCaveatNoteEn.FirstOrDefault() ?? "");
                }
            }

            return new TweakLiveState
            {
                Definition = def,
                IsApplied = allMatched,
                CurrentValueSummary = string.Join(" | ", currentParts.Take(3)),
                TargetValueSummary = string.Join(" | ", targetParts.Take(3)),
                CanUndoFromSnapshot = matchingSnap != null,
                LatestSnapshotId = matchingSnap?.SnapshotId,
                CaveatNotice = caveat
            };
        }

        public TweakApplyResult Apply(TweakDefinition def, bool createSnapshot = true)
        {
            var snap = createSnapshot
                ? CaptureForTweaks($"Before {def.TitleEn}", "Tweak", new[] { def }, def.Id)
                : new SystemSnapshot();

            var errors = ApplyMutationsWithoutSnapshot(def);
            ActivityLogService.Instance.Log(
                "Tweak",
                $"Applied tweak '{def.Id}' (snapshot {snap.SnapshotId}).",
                errors.Count == 0 ? ActivitySeverity.Success : ActivitySeverity.Warning);

            return new TweakApplyResult
            {
                Success = errors.Count == 0,
                TweakId = def.Id,
                SnapshotId = snap.SnapshotId,
                RebootRequired = def.RebootRequired,
                Errors = errors
            };
        }

        public SystemSnapshot CaptureForTweaks(string label, string triggerSource, IEnumerable<TweakDefinition> tweaks, string? id = null)
        {
            var list = tweaks.ToList();
            var regTargets = list.SelectMany(t => t.RegistryMutations.Select(r => (r.Hive, r.SubKey, r.ValueName)));
            var svcTargets = list.SelectMany(t => t.ServiceMutations.Select(s => s.ServiceName));
            var taskTargets = list.SelectMany(t => t.TelemetryTaskPathsToDisable);
            return _snapshotService.Capture(label, triggerSource, regTargets, svcTargets, taskTargets, id);
        }

        public List<string> ApplyMutationsWithoutSnapshot(TweakDefinition def)
        {
            var errors = new List<string>();
            foreach (var reg in def.RegistryMutations)
            {
                try
                {
                    if (reg.DeleteOnApply)
                    {
                        _registry.DeleteValue(reg.Hive, reg.SubKey, reg.ValueName);
                    }
                    else
                    {
                        object? value = reg.ResolveApplyValue();
                        if (value != null)
                        {
                            _registry.WriteValue(reg.Hive, reg.SubKey, reg.ValueName, reg.Kind, value);
                        }
                    }
                }
                catch (Exception ex)
                {
                    errors.Add($"Registry {reg.Hive}\\{reg.SubKey}\\{reg.ValueName}: {ex.Message}");
                }
            }

            foreach (var svc in def.ServiceMutations)
            {
                if (!ServicesManagerService.Instance.SetStartType(svc.ServiceName, (ServiceStartMode)svc.TargetStartType, out string? err))
                {
                    if (!string.IsNullOrEmpty(err) && !err.Contains("1060", StringComparison.Ordinal))
                    {
                        errors.Add($"Service {svc.ServiceName}: {err}");
                    }
                }
                else if (svc.StopServiceIfRunning)
                {
                    ServicesManagerService.Instance.TryStopService(svc.ServiceName, out _);
                }
            }

            foreach (string taskPath in def.TelemetryTaskPathsToDisable)
            {
                if (!ServicesManagerService.Instance.SetScheduledTaskEnabled(taskPath, false, out string? err) && !string.IsNullOrEmpty(err))
                {
                    errors.Add($"Task {taskPath}: {err}");
                }
            }

            return errors;
        }

        public SnapshotRestoreResult UndoFromLatestSnapshot(string tweakOrPresetId)
        {
            var snap = _snapshotService.ListSnapshots()
                .FirstOrDefault(s => string.Equals(s.TweakOrPresetId, tweakOrPresetId, StringComparison.OrdinalIgnoreCase));
            if (snap == null)
            {
                return new SnapshotRestoreResult
                {
                    Success = false,
                    Warnings = new List<string> { $"No snapshot found for '{tweakOrPresetId}'." }
                };
            }
            return _snapshotService.Restore(snap);
        }

        private static bool ValuesEqual(object? a, object? b)
        {
            if (a == null && b == null) return true;
            if (a == null || b == null) return false;
            if (a is int ia && b is int ib) return ia == ib;
            return string.Equals(a.ToString(), b.ToString(), StringComparison.Ordinal);
        }

        private static string FormatVal(object? v) => v switch
        {
            null => "null",
            int i when i > 0xFFFF => $"0x{unchecked((uint)i):X8}",
            int i => i.ToString(CultureInfo.InvariantCulture),
            _ => v.ToString() ?? string.Empty
        };
    }
}
