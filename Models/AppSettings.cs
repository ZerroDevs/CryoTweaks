using System;
using System.Collections.Generic;

namespace CryoTweaks.Models
{
    public sealed class AppSettings
    {
        public string Language { get; set; } = "English";
        public string Theme { get; set; } = "Dark";
        public string AccentPreset { get; set; } = "CryoBlue";
        public double TextScaleFactor { get; set; } = 1.0;

        // Exit behavior: off by default so closing exits CryoTweaks completely (0 MB idle).
        public bool CloseToTray { get; set; } = false;

        // Tweaks & Safety preferences
        public bool AutoCaptureSnapshotOnPreset { get; set; } = true;
        public bool TryRestorePointOnMajorPreset { get; set; } = false;
        public bool ShowAdvancedTweaks { get; set; } = true;

        // Deep Uninstaller preferences
        public string DefaultScanDepth { get; set; } = "Moderate"; // Safe | Moderate | Advanced
        public bool QuarantineDeletedLeftovers { get; set; } = true;
        public int QuarantineRetentionDays { get; set; } = 7;
        public bool ShowSystemComponentsInUninstaller { get; set; } = false;
        public bool QuietUninstallWhenAvailable { get; set; } = true;

        // Window persistence (centered by default on first open)
        public double? WindowWidth { get; set; }
        public double? WindowHeight { get; set; }

        // Updates (matches CryoTray hardened update metadata)
        public bool AutomaticUpdateChecks { get; set; } = true;
        public bool SaveRollbackOnUpdate { get; set; } = true;
        public string UpdateChannel { get; set; } = "Stable";
        public DateTime? LastUpdateCheckUtc { get; set; }
        public string LastUpdateOutcome { get; set; } = "";
        public string LastUpdateVersion { get; set; } = "";
        public string LastUpdateDetail { get; set; } = "";
        public string LastNotifiedUpdateVersion { get; set; } = "";
        public string DismissedUpdateVersion { get; set; } = "";
        public string UpdateSnoozedVersion { get; set; } = "";
        public DateTime? UpdateSnoozedUntilUtc { get; set; }

        // History of removed AppX packages with store/winget restoration hints
        public List<RemovedAppxRecord> RemovedAppxHistory { get; set; } = new();
    }

    public sealed class RemovedAppxRecord
    {
        public string PackageName { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string PackageFamilyName { get; set; } = "";
        public DateTime RemovedUtc { get; set; }
        public bool Deprovisioned { get; set; }
    }
}
