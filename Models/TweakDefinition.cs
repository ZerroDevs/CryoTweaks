using System;
using System.Collections.Generic;
using Microsoft.Win32;

namespace CryoTweaks.Models
{
    public enum TweakSafetyTier
    {
        Safe,
        Moderate,
        Advanced
    }

    public enum TweakCategory
    {
        ProcessReduction,
        TelemetryPrivacy,
        PerformanceLatency,
        ShellVisuals
    }

    public sealed class TweakRegistryMutation
    {
        public string Hive { get; init; } = "HKLM";
        public string SubKey { get; init; } = string.Empty;
        public string? ValueName { get; init; }
        public RegistryValueKind Kind { get; init; } = RegistryValueKind.DWord;
        public Func<object>? ApplyValueFactory { get; init; }
        public object? ApplyValue { get; init; }
        public bool DeleteOnApply { get; init; }

        public object? ResolveApplyValue() => ApplyValueFactory != null ? ApplyValueFactory() : ApplyValue;
    }

    public sealed class TweakServiceMutation
    {
        public string ServiceName { get; init; } = string.Empty;
        public int TargetStartType { get; init; } // ServiceStartMode
        public bool StopServiceIfRunning { get; init; }
    }

    public sealed class TweakDefinition
    {
        public string Id { get; init; } = string.Empty;
        public TweakCategory Category { get; init; }
        public TweakSafetyTier SafetyTier { get; init; }
        public string TitleEn { get; init; } = string.Empty;
        public string TitleAr { get; init; } = string.Empty;
        public string DescriptionEn { get; init; } = string.Empty;
        public string DescriptionAr { get; init; } = string.Empty;
        public string SideEffectEn { get; init; } = string.Empty;
        public string SideEffectAr { get; init; } = string.Empty;
        public bool RebootRequired { get; init; }
        public bool RequiresEnterpriseForFullEffect { get; init; }
        public string[] EditionCaveatNoteEn { get; init; } = Array.Empty<string>();
        public string[] EditionCaveatNoteAr { get; init; } = Array.Empty<string>();

        public List<TweakRegistryMutation> RegistryMutations { get; init; } = new();
        public List<TweakServiceMutation> ServiceMutations { get; init; } = new();
        public List<string> TelemetryTaskPathsToDisable { get; init; } = new();
    }

    public sealed class TweakLiveState
    {
        public TweakDefinition Definition { get; init; } = null!;
        public bool IsApplied { get; init; }
        public string CurrentValueSummary { get; init; } = string.Empty;
        public string TargetValueSummary { get; init; } = string.Empty;
        public bool CanUndoFromSnapshot { get; init; }
        public string? LatestSnapshotId { get; init; }
        public string? CaveatNotice { get; init; }
    }
}
