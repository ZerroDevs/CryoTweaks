# CryoTweaks

**CryoTweaks** is a standalone `.NET 10 WPF` Windows optimization, process-reduction, and deep uninstallation workbench in the **Cryo-Family** ecosystem (`ZerroDevs/CryoTweaks`).

## Core Architecture
- **True Diff-Snapshot & Rollback Engine**: Captures exact pre-change values (`ExistedBefore`, `ValueKind`, binary-exact values, Service `StartType`, Scheduled Task state) with SHA-256 verification, 1-click Undo, and `.reg` v5.00 export.
- **Process & Background Reduction**: Real-time `Processes / Threads / Handles` telemetry (`GetPerformanceInfo`), `SvcHostSplitThresholdInKB` consolidation, Service & Dependency inspector, CEIP task controls, and 4 curated optimization presets (`BalancedSafe`, `PrivacyShield`, `ProGamingLatency`, `ExtremeLowProcess`) gated by pre-apply Diff Preview.
- **CryoUninstaller Engine**: Win32/MSI/Store AppX inventory, 3-tier Confidence Leftover Scanner with Dangling Binary & Sibling Publisher Guards, reversible **Cryo Quarantine**, Pre/Post **Install Tracer**, and **Window Hunter** crosshair.
- **Zero Idle Memory Footprint**: Exits cleanly to `0 MB` RAM when closed (`CloseToTray` is opt-in and disabled by default).
- **Hardened Elevated Updater**: Targets `ZerroDevs/CryoTweaks` with ACL-protected `%ProgramData%\CryoTweaks` staging, SHA-256 verification, rollback backup readiness, and Full/Lite Inno Setup installers.

## Build & Verify
```powershell
dotnet build CryoTweaks.csproj -c Release
.\bin\x64\Release\net10.0-windows\CryoTweaks.exe /test-unit
.\bin\x64\Release\net10.0-windows\CryoTweaks.exe /test
.\bin\x64\Release\net10.0-windows\CryoTweaks.exe /test-updates
```
