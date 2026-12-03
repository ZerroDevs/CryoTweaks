# FUNCTIONS

Shared services, contracts, and helpers in **CryoTweaks**. Always reuse these instead of duplicating Registry, SCM, icon, scanning, or updater logic.

## Core Platform & Telemetry Contracts

- `SettingsService.Instance` (`Load()`, `Save()`, `Reset()`, `WriteAtomicJson<T>()`, `Current`, `SettingsChanged`): single `%APPDATA%\CryoTweaks\settings.json` owner (`CloseToTray` defaults `false`, `QuarantineDeletedLeftovers` defaults `true`, `QuarantineRetentionDays = 7`, `DefaultScanDepth = "Moderate"`).
- `SystemMetricsService` (`Capture()`, `FormatMemoryMb(double)`, `RecommendedSvcHostThresholdKb(double)`): single Win32 `GetPerformanceInfo` + `GlobalMemoryStatusEx` + `RtlGetVersion` kernel telemetry and RAM-to-`SvcHostSplitThresholdInKB` formula owner.
- `MemoryTrimService.Instance` (`RequestTrim(int delayMs = 350, bool aggressiveGc = false)`, `Dispose()`): coalescing off-UI Gen2 GC + `EmptyWorkingSet` trimmer.
- `ActivityLogService.Instance` (`Log(...)`, `GetRecentEvents()`, `EventLogged`): capped (`100`) JSONL logger at `%APPDATA%\CryoTweaks\activity-log.jsonl` with 3-minute duplicate collapse.
- `ThemeService` (`Initialize(...)`, `Apply(...)`, `ApplyWindowTitleBar(Window)`): single Dark/Light/System palette + Accent (`CryoBlue`, `Cyan`, `Emerald`, `Violet`) + DWM immersive dark titlebar controller.
- `LocalizationService` (`ApplyLanguage(string?)`, `ApplyWindow(Window)`, `Get(string, string?)`, `Format(...)`): EN/AR `ResourceDictionary` switcher and RTL window `FlowDirection` owner.
- `TextScaleService.Apply(double)` & `AppIconService.GetProgramIcon(string?, string?)`: accessibility font scaling (`FontScale*` resources) and cached Win32 `SHGetFileInfoW` frozen `BitmapSource` extractor (`Desktop` apps).

## Snapshot, Process Reduction, Tweaks & Presets Contracts

- `SnapshotService.Instance` (`Capture(...)`, `Save(...)`, `ListSnapshots()`, `LoadSnapshot(string)`, `Restore(string | SystemSnapshot)`, `DeleteSnapshot(string)`, `ExportToRegFile(SystemSnapshot, string)`, `BuildRegFileContent(...)`, `TryCreateSystemRestorePoint(string, out string)`): sole `IRegistryAccessor`-backed (`ReadValue`, `WriteValue`, `DeleteValue`, `DeleteSubKeyTree`, `EnumerateSubKeyTree`, `EnsureSubKey`) pre-change baseline capture, SHA-256 verification, `.reg` v5.00 export, and `ExistedBefore`-aware rollback engine (`RegistryAccessor` exposed for tests/quarantine cleanup).
- `ShellExtensionService.Instance` (`EnumerateEntries()`, `SetEntryEnabled(ShellMenuEntry, bool)`, `IsSystemDll(string?)`): non-destructive `Shell Extensions\Blocked` and `LegacyDisable` context-menu manager with `SnapshotService` rollback and core-handler protection.
- `AuditExportService` (`CaptureAudit(...)`, `BuildAuditJson(AuditReport)`, `BuildAuditMarkdown(AuditReport)`, `ExportToFile(string, AuditReport?)`): live-probed 51-tweak + telemetry-task JSON/Markdown audit exporter.
- `CliAutomationService` (`IsCliInvocation(string[])`, `TryParse(...)`, `Execute(...)`, `GetUsageText()`): headless elevated CLI parser and runner (`/preset`, `/tweak`, `/undo-last`, `/scan-orphans`, `/audit-export`, `/help`).
- `ServicesManagerService.Instance` (`ListServices()`, `InspectService(string)`, `GetActiveDependents(string)`, `IsProtectedCoreService(string)`, `SetStartType(string, ServiceStartMode, out string?)`, `TryStopService`, `TryStartService`, `ListKnownTelemetryTasks()`, `InspectScheduledTask`, `SetScheduledTaskEnabled`): sole SCM P/Invoke + dependent-service + `Schedule.Service` COM manager.
- `TweakCatalogService.Instance` (`AllTweaks`, `FindById(string)`): central catalog of all `51` live-probed tweaks.
- `TweakExecutorService.Instance` (`EvaluateState(TweakDefinition, bool)`, `Apply(TweakDefinition, bool)`, `CaptureForTweaks(...)`, `ApplyMutationsWithoutSnapshot`, `UndoFromLatestSnapshot(string)`): sole tweak probe/apply/undo executor.
- `PresetsService.Instance` (`BuiltInPresets`, `FindPreset(string)`, `BuildDiffPreview(...)`, `ApplyPreset(...)`, `ExportCustomProfile`, `ImportCustomProfile`): owns the 4 optimization presets (`BalancedSafe`, `PrivacyShield`, `ProGamingLatency`, `ExtremeLowProcess`) and diff preview builder.

## CryoUninstaller & AppX Studio Contracts

- `ProgramInventoryService.Instance.LoadInstalledPrograms(bool includeSystemComponents = false, bool includeAppx = true)`: unified Win32 64/32 + HKCU + AppX inventory reader (computing capped AppX directory sizes via `DeepLeftoverScanner.CalculateDirectorySizeCapped`).
- `UninstallerExecutionService.Instance` (`UninstallAndScanAsync(...)`, `ResolveSilentCommand(InstalledProgramEntry, bool, Func<string, string?>?)`, `ParseCommand(string)`, `BuildMsiSilentArgs(string?, bool)`): handles MSI `/X{...} /qn /norestart`, Inno/NSIS/Squirrel silent flag injection, registered quiet/native uninstallers, Force Uninstall process termination, AppX deprovision propagation, and post-uninstall scanning.
- `DeepLeftoverScanner.Instance.Scan(InstalledProgramEntry, LeftoverScanDepth, IReadOnlyList<InstalledProgramEntry>?, IEnumerable<string>?, InstallTraceRecord?, Func<string, string>?)` & `ScanShortcutsForTest(...)`: confidence-scored leftover scanner enforcing Sibling Publisher Guard, `WOW6432Node`/`RunOnce`/`AppData\LocalLow` checks, `IShellLinkW` `.lnk` target resolution (`NativeMethods.ResolveShortcutTarget`), Scheduled Task & app-owned Service matching, `InstallTraceRecord` merge, and `ProtectedFolderNames`.
- `QuarantineService.Instance` (`RemoveLeftovers(...)`, `ListSessions()`, `RestoreSession(string, SnapshotService?)`, `PurgeSession(string)`, `PurgeExpiredSessions(int)`): reversible deleted leftover staging under `%ProgramData%\CryoTweaks\Quarantine` for files, folders, Registry values/nested subkey trees (`registry-backup.reg`), Services, and Scheduled Tasks.
- `InstallTracerService.Instance` (`StartTrace(...)`, `StopAndSaveDiff(bool)`, `ListTraces()`, `DeleteTrace(string)`, `FindMatchingTrace(InstalledProgramEntry, ...)`): pre/post setup folder and 64/32-bit Uninstall/Software Registry delta tracer.
- `WindowHunterService` (`InspectWindowAtCursor(...)`, `MatchProgram(...)`, `TerminateProcess(uint)`): cursor-target `WindowFromPoint` -> `GA_ROOT` -> PID -> EXE -> ARP matcher.
- `AppxManagerService.Instance` (`Classify(string)`, `EnumerateInstalledPackages()`, `RemovePackageAsync(string, bool)`, `BuildReinstallStoreUri(string)`): fast Registry AppModel enumeration, `SafeBloat`/`OptionalFeature`/`SystemProtected` classifier (locks Core + opaque numeric/GUID bundles), and Store PFN reinstall link generator.

## Window, Tray & Hardened Updater Contracts

- `App` (`ShowOrActivateMainWindow()`, `SyncTrayOption()`, `ExitApplicationCompletely()`), `MainWindow.PrepareForFastClose()`, & `TrayIconManager`: centered workbench lifecycle with fast non-reentrant close (`0 MB` idle by default) and opt-in tray mode.
- `UpdateService.Instance` (`CurrentVersion`, `GetLatestReleaseAsync`, `DownloadAndVerifyAsync`, `LaunchPreparedUpdate`, `IsUpdateAvailable`, `IsAllowedDownloadUrl`, `SafeExtractZip`, `TryCreateRelease`, `SelectReleaseForChannel`): hardened `ZerroDevs/CryoTweaks` GitHub Releases updater.
- `UpdateStorage`, `UpdateBackupService`, `UpdateInstallationService`, `UpdateCompletionService`, `UpdateStatusService`, `RollbackReadinessService`, & `AuthenticodeVerifier`: ACL-hardened staging under `%ProgramData%\CryoTweaks`, rollback archive hashing, Inno uninstall marker detection, and WinVerifyTrust digest checks.
