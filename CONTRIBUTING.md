# Contributing to CryoTweaks

1. Every tweak in `Services/TweakCatalogService.cs` must be live-probed and reversible via `SnapshotService` — never add placebo or blind one-way tweaks.
2. Any UI addition must support both `Resources/Strings.en.xaml` and `Resources/Strings.ar.xaml` with matching keys and RTL safety.
3. Run all verification suites (`CryoTweaks.exe /test-unit`, `/test`, `/test-updates`) with 0 warnings before opening a PR.
