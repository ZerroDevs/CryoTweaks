using System;
using System.Collections.Generic;

namespace CryoTweaks.Models
{
    public enum ProgramSourceKind
    {
        Win32Registry,
        MsiProduct,
        MicrosoftStoreAppx
    }

    public enum LeftoverScanDepth
    {
        Safe,
        Moderate,
        Advanced
    }

    public enum LeftoverConfidence
    {
        High,
        Moderate,
        Low
    }

    public enum LeftoverItemKind
    {
        Directory,
        File,
        RegistryKey,
        ScheduledTask,
        Shortcut,
        Service
    }

    public sealed class InstalledProgramEntry
    {
        public string Id { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string Publisher { get; set; } = string.Empty;
        public string DisplayVersion { get; set; } = string.Empty;
        public string InstallLocation { get; set; } = string.Empty;
        public string DisplayIconPath { get; set; } = string.Empty;
        public string InstallDate { get; set; } = string.Empty;
        public long EstimatedSizeKb { get; set; }
        public string? UninstallString { get; set; }
        public string? QuietUninstallString { get; set; }
        public string RegistryHive { get; set; } = "HKLM";
        public string RegistryKeyPath { get; set; } = string.Empty;
        public bool IsSystemComponent { get; set; }
        public bool IsWindowsInstaller { get; set; }
        public ProgramSourceKind SourceKind { get; set; }
        public string? PackageFullName { get; set; }
        public string? PackageFamilyName { get; set; }
        public bool IsOrphanedEntry { get; set; }

        public string DisplaySizeFormatted =>
            EstimatedSizeKb <= 0
                ? "—"
                : EstimatedSizeKb >= 1024
                    ? $"{EstimatedSizeKb / 1024.0:0.0} MB"
                    : $"{EstimatedSizeKb} KB";
    }

    public sealed class LeftoverItem
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
        public LeftoverItemKind Kind { get; set; }
        public LeftoverConfidence Confidence { get; set; }
        public int ConfidenceScore { get; set; }
        public string PathOrKey { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
        public long SizeBytes { get; set; }
        public bool IsSelected { get; set; }
        public string? RegistryHive { get; set; }
        public string? RegistrySubKey { get; set; }
        public string? SourceProgramName { get; set; }
        public string? SourcePublisher { get; set; }
        public string? TargetExecutablePath { get; set; }
    }

    public sealed class LeftoverScanResult
    {
        public string TargetName { get; init; } = string.Empty;
        public LeftoverScanDepth Depth { get; init; }
        public List<LeftoverItem> Items { get; init; } = new();
        public List<string> GuardNotes { get; init; } = new();
        public long TotalSizeBytes { get; init; }
    }

    public sealed class QuarantineSession
    {
        public string SessionId { get; set; } = string.Empty;
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
        public string ProgramName { get; set; } = string.Empty;
        public string Publisher { get; set; } = string.Empty;
        public string? RegistryBackupFile { get; set; }
        public List<QuarantinedFileRecord> Files { get; set; } = new();
        public List<RegistrySnapshotEntry> RegistryEntries { get; set; } = new();
        public List<string> DeletedSubKeyRoots { get; set; } = new();
        public List<ServiceSnapshotEntry> ServiceEntries { get; set; } = new();
        public List<ScheduledTaskSnapshotEntry> ScheduledTaskEntries { get; set; } = new();
        public long TotalOriginalBytes { get; set; }
    }

    public sealed class QuarantinedFileRecord
    {
        public string OriginalPath { get; set; } = string.Empty;
        public string StoredRelativePath { get; set; } = string.Empty;
        public bool WasDirectory { get; set; }
        public long SizeBytes { get; set; }
    }
}
