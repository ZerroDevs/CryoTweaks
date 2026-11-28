using System;
using System.Collections.Generic;
using Microsoft.Win32;

namespace CryoTweaks.Models
{
    public sealed class RegistrySnapshotEntry
    {
        public string Hive { get; set; } = "HKLM"; // HKLM | HKCU
        public string SubKey { get; set; } = string.Empty;
        public string? ValueName { get; set; }
        public bool ExistedBefore { get; set; }
        public string ValueKind { get; set; } = "None"; // DWord | QWord | String | ExpandString | MultiString | Binary | None
        public string? SerializedValue { get; set; }
    }

    public sealed class ServiceSnapshotEntry
    {
        public string ServiceName { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public bool ExistedBefore { get; set; }
        public int StartTypeBefore { get; set; } // ServiceStartMode as int
        public bool WasRunning { get; set; }
    }

    public sealed class ScheduledTaskSnapshotEntry
    {
        public string TaskPath { get; set; } = string.Empty;
        public bool ExistedBefore { get; set; }
        public bool WasEnabled { get; set; }
    }

    public sealed class SystemSnapshot
    {
        public string SnapshotId { get; set; } = Guid.NewGuid().ToString("N");
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
        public string Label { get; set; } = string.Empty;
        public string TriggerSource { get; set; } = "Manual"; // Manual | Preset | Tweak | Uninstall
        public string? TweakOrPresetId { get; set; }
        public string OsBuild { get; set; } = string.Empty;
        public string ChecksumSha256 { get; set; } = string.Empty;

        public List<RegistrySnapshotEntry> RegistryEntries { get; set; } = new();
        public List<ServiceSnapshotEntry> ServiceEntries { get; set; } = new();
        public List<ScheduledTaskSnapshotEntry> ScheduledTaskEntries { get; set; } = new();
    }

    public sealed class SnapshotRestoreResult
    {
        public bool Success { get; init; }
        public int RegistryRestored { get; init; }
        public int RegistryDeleted { get; init; }
        public int ServicesRestored { get; init; }
        public int TasksRestored { get; init; }
        public bool RebootRecommended { get; init; }
        public List<string> Warnings { get; init; } = new();
    }
}
