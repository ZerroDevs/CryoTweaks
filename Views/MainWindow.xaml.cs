using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CryoTweaks.Models;
using CryoTweaks.Services;
using Microsoft.Win32;

namespace CryoTweaks.Views
{
    public sealed class ProgramRowVm : INotifyPropertyChanged
    {
        private bool _isQueued;
        public InstalledProgramEntry Model { get; init; } = null!;
        public ImageSource? Icon { get; init; }
        public Visibility FallbackIconVisibility => Icon == null ? Visibility.Visible : Visibility.Collapsed;
        public string DisplayName => Model.DisplayName;
        public string Publisher => string.IsNullOrWhiteSpace(Model.Publisher) ? "—" : Model.Publisher;
        public string DisplayVersion => string.IsNullOrWhiteSpace(Model.DisplayVersion) ? "—" : Model.DisplayVersion;
        public string DisplaySizeFormatted => Model.DisplaySizeFormatted;
        public string InstallDateFormatted
        {
            get
            {
                string raw = Model.InstallDate;
                if (raw.Length == 8 && int.TryParse(raw, out _))
                {
                    return $"{raw[0..4]}-{raw[4..6]}-{raw[6..8]}";
                }
                return string.IsNullOrWhiteSpace(raw) ? "—" : raw;
            }
        }
        public string SourceLabel
        {
            get
            {
                string kind = Model.SourceKind switch
                {
                    ProgramSourceKind.MicrosoftStoreAppx => "Store App",
                    ProgramSourceKind.MsiProduct => "MSI",
                    _ => "Win32"
                };
                return Model.IsOrphanedEntry ? $"{kind} [Orphaned]" : kind;
            }
        }

        public bool IsQueued
        {
            get => _isQueued;
            set
            {
                if (_isQueued != value)
                {
                    _isQueued = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsQueued)));
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public sealed class TweakCardVm
    {
        public string Id { get; init; } = "";
        public string Title { get; init; } = "";
        public string Description { get; init; } = "";
        public string SafetyLabel { get; init; } = "";
        public string StatusText { get; init; } = "";
        public Brush StatusBadgeBg { get; init; } = Brushes.Gray;
        public Brush StatusBadgeFg { get; init; } = Brushes.White;
        public string LiveValuesLine { get; init; } = "";
        public string SideEffectLine { get; init; } = "";
        public string Caveat { get; init; } = "";
        public Visibility CaveatVisibility => string.IsNullOrWhiteSpace(Caveat) ? Visibility.Collapsed : Visibility.Visible;
        public bool CanUndo { get; init; }
        public bool IsApplied { get; init; }
        public TweakCategory Category { get; init; }
    }

    public partial class MainWindow : Window
    {
        private readonly DispatcherTimer _metricsTimer;
        private List<ProgramRowVm> _allPrograms = new();
        private List<ServiceInspection> _allServices = new();
        private List<ScheduledTaskInspection> _telemetryTasks = new();
        private List<TweakCardVm> _allTweakCards = new();
        private List<ShellMenuEntry> _allShellEntries = new();
        private List<AppxPackageEntry> _allAppx = new();
        private string _programSourceFilter = "Desktop"; // Desktop | Store | All | Orphaned
        private string _serviceFilter = "Safe";          // Safe | All | Core
        private string _shellFilter = "ThirdParty";      // ThirdParty | All | Disabled
        private bool _suppressSettingsSync;

        private EventHandler<CryoTweaks.Services.ActivityEvent>? _activityHandler;

        public MainWindow()
        {
            InitializeComponent();
            LocalizationService.ApplyWindow(this);
            Loaded += OnMainWindowLoaded;

            _metricsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _metricsTimer.Tick += (_, _) => UpdateMetricsHeader();
        }

        public void PrepareForFastClose()
        {
            _metricsTimer.Stop();
            if (_activityHandler != null)
            {
                ActivityLogService.Instance.EventLogged -= _activityHandler;
                _activityHandler = null;
            }
        }

        private void OnMainWindowLoaded(object sender, RoutedEventArgs e)
        {
            ThemeService.ApplyWindowTitleBar(this);
            VersionChipText.Text = $"v{UpdateService.CurrentVersion}";

            LoadSettingsIntoUi();
            BuildPresetCards();
            UpdateMetricsHeader();
            UpdatePillHighlights();
            RefreshActivityFeed();
            RefreshSnapshotsAndQuarantine();
            RefreshTraceCountBadge();
            _metricsTimer.Start();

            _activityHandler = (_, _) =>
            {
                if (!Dispatcher.HasShutdownStarted)
                {
                    Dispatcher.BeginInvoke(RefreshActivityFeed);
                }
            };
            ActivityLogService.Instance.EventLogged += _activityHandler;
        }

        public void SelectSection(int index)
        {
            if (index >= 0 && index < NavList.Items.Count)
            {
                NavList.SelectedIndex = index;
            }
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control &&
                (e.Key == Key.K || e.Key == Key.F))
            {
                GlobalSearchBox.Focus();
                GlobalSearchBox.SelectAll();
                e.Handled = true;
            }
        }

        private async void OnNavSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (PageOverview == null) return;
            int idx = NavList.SelectedIndex;
            PageOverview.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;
            PageUninstaller.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
            PageProcesses.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
            PageTweaks.Visibility = idx == 3 ? Visibility.Visible : Visibility.Collapsed;
            PageShellMenu.Visibility = idx == 4 ? Visibility.Visible : Visibility.Collapsed;
            PageAppx.Visibility = idx == 5 ? Visibility.Visible : Visibility.Collapsed;
            PageSnapshots.Visibility = idx == 6 ? Visibility.Visible : Visibility.Collapsed;

            switch (idx)
            {
                case 0:
                    BuildPresetCards();
                    RefreshActivityFeed();
                    break;
                case 1 when _allPrograms.Count == 0:
                    await LoadProgramsAsync();
                    break;
                case 2 when _allServices.Count == 0:
                    await LoadProcessesAndServicesAsync();
                    break;
                case 3:
                    await LoadTweaksAsync();
                    break;
                case 4 when _allShellEntries.Count == 0:
                    await LoadShellMenuAsync();
                    break;
                case 5 when _allAppx.Count == 0:
                    await LoadAppxAsync();
                    break;
                case 6:
                    RefreshSnapshotsAndQuarantine();
                    break;
            }
        }

        private void UpdateMetricsHeader()
        {
            var m = SystemMetricsService.Capture();
            OsEditionText.Text = $"{m.ProductName} • Build {m.BuildNumber}";
            KpiProcessesText.Text = m.ProcessCount.ToString();
            KpiThreadsText.Text = m.ThreadCount.ToString();
            KpiHandlesText.Text = $"{m.HandleCount / 1000.0:0.0}K";
            KpiMemoryText.Text = $"{m.PhysicalUsedPercent:0}% ({SystemMetricsService.FormatMemoryMb(m.PhysicalUsedMb)})";

            DashProcVal.Text = m.ProcessCount.ToString();
            DashThreadVal.Text = m.ThreadCount.ToString("N0");
            DashHandleVal.Text = m.HandleCount.ToString("N0");
            DashRamVal.Text = $"{m.PhysicalUsedPercent:0}%";
            DashCommitSub.Text = $"{SystemMetricsService.FormatMemoryMb(m.PhysicalUsedMb)} / {SystemMetricsService.FormatMemoryMb(m.PhysicalTotalMb)}";
        }

        private void OnGlobalSearchChanged(object sender, TextChangedEventArgs e)
        {
            SearchPlaceholderText.Visibility = string.IsNullOrEmpty(GlobalSearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            ApplySearchFilters();
        }

        private void ApplySearchFilters()
        {
            string q = GlobalSearchBox.Text?.Trim() ?? string.Empty;

            if (PageUninstaller.Visibility == Visibility.Visible)
            {
                FilterProgramsUi(q);
            }
            else if (PageProcesses.Visibility == Visibility.Visible)
            {
                FilterServicesUi(q);
            }
            else if (PageTweaks.Visibility == Visibility.Visible)
            {
                FilterTweaksUi();
            }
            else if (PageShellMenu.Visibility == Visibility.Visible)
            {
                FilterShellMenuUi(q);
            }
            else if (PageAppx.Visibility == Visibility.Visible)
            {
                FilterAppxUi(q);
            }
        }

        // ==================== OVERVIEW & PRESETS ====================

        private void BuildPresetCards()
        {
            PresetsGrid.Children.Clear();
            bool ar = LocalizationService.IsArabic;

            foreach (var preset in PresetsService.Instance.BuiltInPresets)
            {
                Brush stripeBrush = preset.Id switch
                {
                    "BalancedSafe" => (Brush)FindResource("SuccessTextBrush"),
                    "PrivacyShield" => (Brush)FindResource("AccentBrush"),
                    "ProGamingLatency" => (Brush)FindResource("WarningTextBrush"),
                    _ => (Brush)FindResource("DangerTextBrush")
                };

                var card = new Border
                {
                    Background = (Brush)FindResource("PanelBackgroundBrush"),
                    BorderBrush = (Brush)FindResource("BorderBrush"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Margin = new Thickness(0, 0, 10, 10),
                    ClipToBounds = true
                };

                var outerGrid = new Grid();
                outerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
                outerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var stripe = new Border { Background = stripeBrush };
                Grid.SetColumn(stripe, 0);
                outerGrid.Children.Add(stripe);

                var sp = new StackPanel { Margin = new Thickness(14, 12, 14, 12) };
                Grid.SetColumn(sp, 1);

                var headerDock = new DockPanel();
                var title = new TextBlock
                {
                    Text = ar ? preset.NameAr : preset.NameEn,
                    FontSize = (double)FindResource("FontScaleSubtitle"),
                    FontWeight = FontWeights.SemiBold
                };
                var badge = new Border
                {
                    Background = (Brush)FindResource("InsetBackgroundBrush"),
                    BorderBrush = (Brush)FindResource("BorderSubtleBrush"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(8, 2, 8, 2),
                    Child = new TextBlock
                    {
                        Text = $"{preset.BadgeText} • {preset.TweakIds.Length} tweaks",
                        FontSize = 11,
                        Foreground = stripeBrush,
                        FontWeight = FontWeights.SemiBold
                    }
                };
                DockPanel.SetDock(badge, Dock.Right);
                headerDock.Children.Add(badge);
                headerDock.Children.Add(title);

                var desc = new TextBlock
                {
                    Text = ar ? preset.SummaryAr : preset.SummaryEn,
                    Foreground = (Brush)FindResource("TextSecondaryBrush"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 6, 0, 10)
                };

                var btn = new Button
                {
                    Content = LocalizationService.Get("Overview_ApplyDiff", "Preview Diff & Apply"),
                    Style = (Style)FindResource("CryoPrimaryButton"),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Tag = preset.Id
                };
                btn.Click += OnPresetCardClick;

                sp.Children.Add(headerDock);
                sp.Children.Add(desc);
                sp.Children.Add(btn);
                outerGrid.Children.Add(sp);
                card.Child = outerGrid;
                PresetsGrid.Children.Add(card);
            }
        }

        private void OnPresetCardClick(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string presetId) return;
            var preset = PresetsService.Instance.FindPreset(presetId);
            if (preset == null) return;

            var diff = PresetsService.Instance.BuildDiffPreview(preset);
            var dlg = new PresetDiffWindow(preset, diff, SettingsService.Instance.Current.TryRestorePointOnMajorPreset)
            {
                Owner = this
            };
            if (dlg.ShowDialog() != true || dlg.ApprovedTweakIds.Length == 0) return;

            var res = PresetsService.Instance.ApplyPreset(preset, dlg.ApprovedTweakIds, dlg.TryRestorePoint);
            if (res.RebootRequired) RebootNoticeText.Visibility = Visibility.Visible;
            StatusFooterText.Text = $"Preset '{preset.NameEn}' applied ({res.AppliedCount} tweaks, Snapshot {res.SnapshotId}).";
            RefreshSnapshotsAndQuarantine();
            UpdateMetricsHeader();
        }

        private void OnUndoLastPresetClick(object sender, RoutedEventArgs e)
        {
            var latestPresetSnap = SnapshotService.Instance.ListSnapshots()
                .FirstOrDefault(s => string.Equals(s.TriggerSource, "Preset", StringComparison.OrdinalIgnoreCase));
            if (latestPresetSnap == null)
            {
                StatusFooterText.Text = "No Preset snapshot available to undo.";
                return;
            }

            var res = SnapshotService.Instance.Restore(latestPresetSnap);
            StatusFooterText.Text = $"Rolled back '{latestPresetSnap.Label}' ({res.RegistryRestored} restored, {res.RegistryDeleted} deleted, {res.ServicesRestored} services).";
            if (res.RebootRecommended) RebootNoticeText.Visibility = Visibility.Visible;
            UpdateMetricsHeader();
        }

        private void RefreshActivityFeed()
        {
            var lines = ActivityLogService.Instance.GetRecentEvents()
                .Reverse()
                .Take(35)
                .Select(ev => $"[{ev.TimestampUtc[11..19]} UTC] [{ev.Category}] {ev.Message}")
                .ToList();
            ActivityFeedList.ItemsSource = lines;
        }

        // ==================== DEEP UNINSTALLER ====================

        private async void OnReloadPrograms(object sender, RoutedEventArgs e) => await LoadProgramsAsync();

        private async Task LoadProgramsAsync()
        {
            StatusFooterText.Text = "Scanning installed applications & extracting icons...";
            bool includeSys = ShowSysCompCheck.IsChecked == true;
            var entries = await Task.Run(() => ProgramInventoryService.Instance.LoadInstalledPrograms(includeSys, includeAppx: true));

            var vms = await Task.Run(() => entries.Select(m => new ProgramRowVm
            {
                Model = m,
                Icon = m.SourceKind == ProgramSourceKind.MicrosoftStoreAppx
                    ? null
                    : AppIconService.GetProgramIcon(m.DisplayIconPath, m.InstallLocation)
            }).ToList());

            foreach (var vm in vms)
            {
                vm.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(ProgramRowVm.IsQueued))
                    {
                        int count = _allPrograms.Count(p => p.IsQueued);
                        BatchQueueLabel.Text = LocalizationService.Format("Uninst_BatchBtn", count);
                    }
                };
            }

            _allPrograms = vms;
            FilterProgramsUi(GlobalSearchBox.Text?.Trim() ?? string.Empty);
            MemoryTrimService.Instance.RequestTrim();
        }

        private void OnProgramSourceFilterClick(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tag)
            {
                _programSourceFilter = tag;
                UpdatePillHighlights();
                FilterProgramsUi(GlobalSearchBox.Text?.Trim() ?? string.Empty);
            }
        }

        private void FilterProgramsUi(string q)
        {
            IEnumerable<ProgramRowVm> filtered = _programSourceFilter switch
            {
                "Desktop" => _allPrograms.Where(p => p.Model.SourceKind != ProgramSourceKind.MicrosoftStoreAppx),
                "Store" => _allPrograms.Where(p => p.Model.SourceKind == ProgramSourceKind.MicrosoftStoreAppx),
                "Orphaned" => _allPrograms.Where(p => p.Model.IsOrphanedEntry),
                _ => _allPrograms
            };

            if (!string.IsNullOrWhiteSpace(q))
            {
                filtered = filtered.Where(p =>
                    p.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    p.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase));
            }

            var list = filtered.ToList();
            ProgramsGrid.ItemsSource = list;

            long totalKb = list.Sum(p => Math.Max(0, p.Model.EstimatedSizeKb));
            string totalFmt = totalKb >= 1024 * 1024 ? $"{totalKb / (1024.0 * 1024.0):0.0} GB" : $"{totalKb / 1024.0:0} MB";
            UninstallerStatsText.Text = $"{list.Count} apps • {totalFmt}";
            StatusFooterText.Text = $"Showing {list.Count} applications ({_programSourceFilter}).";
        }

        private void OnProgramSelected(object sender, SelectionChangedEventArgs e)
        {
            if (ProgramsGrid.SelectedItem is not ProgramRowVm row)
            {
                SelectedAppTitleText.Text = "Select an application above to inspect path & uninstaller details";
                SelectedAppMetaText.Text = "Install Location: —   |   Uninstall Command: —";
                OpenInstallFolderBtn.IsEnabled = false;
                return;
            }

            var m = row.Model;
            string loc = string.IsNullOrWhiteSpace(m.InstallLocation) ? "Not registered" : m.InstallLocation;
            string cmd = m.QuietUninstallString ?? m.UninstallString ?? m.PackageFullName ?? "—";
            SelectedAppTitleText.Text = $"{m.DisplayName}  {(string.IsNullOrEmpty(m.DisplayVersion) ? "" : $"v{m.DisplayVersion}")}  •  {row.Publisher}";
            SelectedAppMetaText.Text = $"Folder: {loc}   |   Uninstall: {cmd}";
            OpenInstallFolderBtn.IsEnabled = !string.IsNullOrWhiteSpace(m.InstallLocation) && Directory.Exists(m.InstallLocation);
        }

        private void OnOpenProgramFolderClick(object sender, RoutedEventArgs e)
        {
            if (ProgramsGrid.SelectedItem is ProgramRowVm row && Directory.Exists(row.Model.InstallLocation))
            {
                Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"\"{row.Model.InstallLocation}\"", UseShellExecute = true });
            }
        }

        private LeftoverScanDepth SelectedScanDepth() => ScanDepthCombo.SelectedIndex switch
        {
            0 => LeftoverScanDepth.Safe,
            2 => LeftoverScanDepth.Advanced,
            _ => LeftoverScanDepth.Moderate
        };

        private async void OnDeepUninstallClick(object sender, RoutedEventArgs e)
        {
            if (ProgramsGrid.SelectedItem is not ProgramRowVm row) return;
            await RunUninstallFlowAsync(row.Model, forceSkipNative: false);
        }

        private async void OnForceUninstallClick(object sender, RoutedEventArgs e)
        {
            if (ProgramsGrid.SelectedItem is not ProgramRowVm row) return;
            await RunUninstallFlowAsync(row.Model, forceSkipNative: true);
        }

        private async void OnBatchUninstallClick(object sender, RoutedEventArgs e)
        {
            var queued = _allPrograms.Where(p => p.IsQueued).Select(p => p.Model).ToList();
            if (queued.Count == 0)
            {
                StatusFooterText.Text = "Tick checkboxes in the Queue column first for Batch Uninstall.";
                return;
            }

            if (SettingsService.Instance.Current.TryRestorePointOnMajorPreset)
            {
                SnapshotService.TryCreateSystemRestorePoint($"CryoTweaks Batch Uninstall ({queued.Count} apps)", out _);
            }

            var depth = SelectedScanDepth();
            var rawModels = _allPrograms.Select(p => p.Model).ToList();
            var traces = InstallTracerService.Instance.ListTraces();
            bool preferQuiet = SettingsService.Instance.Current.QuietUninstallWhenAvailable;
            bool deprov = AppxDeprovisionCheck?.IsChecked == true;
            var batchScans = new List<(InstalledProgramEntry Program, LeftoverScanResult Scan)>();

            for (int i = 0; i < queued.Count; i++)
            {
                var app = queued[i];
                StatusFooterText.Text = $"Batch uninstall ({i + 1}/{queued.Count}): '{app.DisplayName}'...";
                var trace = InstallTracerService.Instance.FindMatchingTrace(app, traces);
                var run = await UninstallerExecutionService.Instance.UninstallAndScanAsync(
                    app,
                    depth,
                    preferQuiet,
                    forceSkipNative: false,
                    tryRestorePoint: false,
                    rawModels,
                    deprovisionAppx: deprov,
                    installTrace: trace);

                if (run.LeftoverScan != null)
                {
                    batchScans.Add((app, run.LeftoverScan));
                }
            }

            if (batchScans.Count > 0)
            {
                var wizard = new UninstallWizardWindow(batchScans, SettingsService.Instance.Current.QuarantineDeletedLeftovers)
                {
                    Owner = this
                };
                wizard.ShowDialog();
                if (wizard.ExecutionReport != null)
                {
                    StatusFooterText.Text = $"Batch cleanup finished: removed {wizard.ExecutionReport.RemovedCount} leftovers across {queued.Count} apps.";
                }
            }

            await LoadProgramsAsync();
            RefreshSnapshotsAndQuarantine();
        }

        private async Task RunUninstallFlowAsync(InstalledProgramEntry program, bool forceSkipNative, InstallTraceRecord? explicitTrace = null)
        {
            StatusFooterText.Text = $"Uninstalling '{program.DisplayName}'...";
            var depth = SelectedScanDepth();
            var rawModels = _allPrograms.Select(p => p.Model).ToList();
            var trace = explicitTrace ?? InstallTracerService.Instance.FindMatchingTrace(program);

            var run = await UninstallerExecutionService.Instance.UninstallAndScanAsync(
                program,
                depth,
                SettingsService.Instance.Current.QuietUninstallWhenAvailable,
                forceSkipNative,
                SettingsService.Instance.Current.TryRestorePointOnMajorPreset,
                rawModels,
                deprovisionAppx: AppxDeprovisionCheck?.IsChecked == true,
                installTrace: trace);

            if (run.LeftoverScan != null)
            {
                var wizard = new UninstallWizardWindow(program, run.LeftoverScan, SettingsService.Instance.Current.QuarantineDeletedLeftovers)
                {
                    Owner = this
                };
                wizard.ShowDialog();
                if (wizard.ExecutionReport != null)
                {
                    StatusFooterText.Text = $"Removed {wizard.ExecutionReport.RemovedCount} leftovers for '{program.DisplayName}'.";
                }
            }
            await LoadProgramsAsync();
            RefreshSnapshotsAndQuarantine();
        }

        private async void OnWindowHunterClick(object sender, RoutedEventArgs e)
        {
            if (_allPrograms.Count == 0) await LoadProgramsAsync();
            var hunter = new HunterCrosshairWindow(_allPrograms.Select(p => p.Model).ToList()) { Owner = this };
            if (hunter.ShowDialog() == true && hunter.SelectedProgramForUninstall != null)
            {
                await RunUninstallFlowAsync(hunter.SelectedProgramForUninstall, forceSkipNative: false);
            }
        }

        private void OnToggleInstallTraceClick(object sender, RoutedEventArgs e)
        {
            if (!InstallTracerService.Instance.IsTracing)
            {
                InstallTracerService.Instance.StartTrace($"Trace_{DateTime.Now:HHmm}");
                InstallTracerLabel.Text = LocalizationService.Get("Uninst_StopTrace", "Capture Trace Diff");
                StatusFooterText.Text = "Install Tracer active: run your setup installer, then click Capture Trace Diff.";
            }
            else
            {
                var rec = InstallTracerService.Instance.StopAndSaveDiff();
                InstallTracerLabel.Text = LocalizationService.Get("Uninst_StartTrace", "Start Install Trace");
                StatusFooterText.Text = $"Trace saved: +{rec.CreatedDirectories.Count} folder(s), +{rec.CreatedRegistryKeys.Count} Registry key(s).";
                RefreshTraceCountBadge();
            }
        }

        private async void OnOpenInstallTracesClick(object sender, RoutedEventArgs e)
        {
            var dlg = new InstallTracesWindow { Owner = this };
            bool ok = dlg.ShowDialog() == true;
            RefreshTraceCountBadge();
            if (!ok || dlg.SelectedTraceForCleanup == null) return;

            var trace = dlg.SelectedTraceForCleanup;
            var matched = _allPrograms.Select(p => p.Model)
                .FirstOrDefault(p => InstallTracerService.Instance.FindMatchingTrace(p, new[] { trace }) != null);

            if (matched != null)
            {
                await RunUninstallFlowAsync(matched, forceSkipNative: false, explicitTrace: trace);
                return;
            }

            var synthetic = new InstalledProgramEntry
            {
                DisplayName = trace.Label,
                InstallLocation = trace.CreatedDirectories.FirstOrDefault() ?? string.Empty
            };
            var scan = await Task.Run(() => DeepLeftoverScanner.Instance.Scan(
                synthetic,
                SelectedScanDepth(),
                _allPrograms.Select(p => p.Model).ToList(),
                installTrace: trace));
            var wizard = new UninstallWizardWindow(synthetic, scan, SettingsService.Instance.Current.QuarantineDeletedLeftovers) { Owner = this };
            wizard.ShowDialog();
            if (wizard.ExecutionReport != null)
            {
                StatusFooterText.Text = $"Cleaned {wizard.ExecutionReport.RemovedCount} traced leftover(s) for '{trace.Label}'.";
            }
            RefreshSnapshotsAndQuarantine();
        }

        private void RefreshTraceCountBadge()
        {
            if (SavedTracesLabel == null) return;
            int count = InstallTracerService.Instance.ListTraces().Count;
            SavedTracesLabel.Text = LocalizationService.FormatFallback("Uninst_TracesBtn", "Traces ({0})", count);
        }

        // ==================== PROCESSES & SERVICES ====================

        private async Task LoadProcessesAndServicesAsync()
        {
            StatusFooterText.Text = "Enumerating Windows Services & Telemetry Tasks...";
            _allServices = await Task.Run(() => ServicesManagerService.Instance.ListServices().ToList());
            FilterServicesUi(GlobalSearchBox.Text?.Trim() ?? string.Empty);

            _telemetryTasks = await Task.Run(() => ServicesManagerService.Instance.ListKnownTelemetryTasks().ToList());
            TelemetryTasksList.ItemsSource = _telemetryTasks
                .Select(t => $"{(t.Enabled ? "● [ENABLED] " : "○ [DISABLED]")}  {t.TaskPath}")
                .ToList();
            ToggleSingleTaskBtn.IsEnabled = false;

            var (_, _, currentVal) = SnapshotService.Instance.RegistryAccessor.ReadValue("HKLM", @"SYSTEM\CurrentControlSet\Control", "SvcHostSplitThresholdInKB");
            var m = SystemMetricsService.Capture();
            double rec = SystemMetricsService.RecommendedSvcHostThresholdKb(m.PhysicalTotalMb);
            SvcHostSummaryText.Text = $"SvcHostSplitThresholdInKB: Current={currentVal ?? "Default (3.67 GB)"}  |  Recommended for {m.PhysicalTotalMb:0} MB RAM: {rec:0} KB";
            StatusFooterText.Text = $"Loaded {_allServices.Count} Windows services.";
        }

        private void OnServiceSelectedChanged(object sender, SelectionChangedEventArgs e)
        {
            bool hasSel = ServicesGrid.SelectedItem is ServiceInspection;
            bool isCore = ServicesGrid.SelectedItem is ServiceInspection svc && svc.IsProtectedCore;
            DisableServiceBtn.IsEnabled = hasSel && !isCore;
            ManualServiceBtn.IsEnabled = hasSel;
            AutoServiceBtn.IsEnabled = hasSel;
            InspectDepsBtn.IsEnabled = hasSel;
        }

        private void OnTelemetryTaskSelectedChanged(object sender, SelectionChangedEventArgs e)
        {
            ToggleSingleTaskBtn.IsEnabled = TelemetryTasksList.SelectedIndex >= 0 && TelemetryTasksList.SelectedIndex < _telemetryTasks.Count;
        }

        private async void OnToggleSelectedTelemetryTaskClick(object sender, RoutedEventArgs e)
        {
            int idx = TelemetryTasksList.SelectedIndex;
            if (idx < 0 || idx >= _telemetryTasks.Count) return;
            var task = _telemetryTasks[idx];
            bool nextState = !task.Enabled;
            SnapshotService.Instance.Capture($"Task {task.Name}", "ScheduledTask", Array.Empty<(string, string, string?)>(), null, new[] { task.TaskPath });
            if (ServicesManagerService.Instance.SetScheduledTaskEnabled(task.TaskPath, nextState, out string? err))
            {
                StatusFooterText.Text = $"Task '{task.Name}' {(nextState ? "enabled" : "disabled")}.";
            }
            else
            {
                StatusFooterText.Text = $"Task toggle failed: {err}";
            }
            await LoadProcessesAndServicesAsync();
        }

        private void OnServiceFilterClick(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tag)
            {
                _serviceFilter = tag;
                UpdatePillHighlights();
                FilterServicesUi(GlobalSearchBox.Text?.Trim() ?? string.Empty);
            }
        }

        private void FilterServicesUi(string q)
        {
            IEnumerable<ServiceInspection> list = _serviceFilter switch
            {
                "Safe" => _allServices.Where(s => s.SafetyTag == "SafeToDisable"),
                "Core" => _allServices.Where(s => s.SafetyTag == "CoreDoNotTouch"),
                _ => _allServices
            };

            if (!string.IsNullOrWhiteSpace(q))
            {
                list = list.Where(s =>
                    s.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    s.ServiceName.Contains(q, StringComparison.OrdinalIgnoreCase));
            }

            ServicesGrid.ItemsSource = list.ToList();
        }

        private void OnApplySvchostClick(object sender, RoutedEventArgs e)
        {
            var def = TweakCatalogService.Instance.FindById("proc.svchost_split_threshold");
            if (def == null) return;
            var res = TweakExecutorService.Instance.Apply(def);
            if (res.RebootRequired) RebootNoticeText.Visibility = Visibility.Visible;
            StatusFooterText.Text = "SvcHostSplitThresholdInKB updated & Snapshot captured. Reboot to consolidate processes.";
            _ = LoadProcessesAndServicesAsync();
        }

        private void OnDisableSelectedServiceClick(object sender, RoutedEventArgs e) => ChangeSelectedServiceStart(ServiceStartMode.Disabled);
        private void OnManualSelectedServiceClick(object sender, RoutedEventArgs e) => ChangeSelectedServiceStart(ServiceStartMode.Manual);
        private void OnAutoSelectedServiceClick(object sender, RoutedEventArgs e) => ChangeSelectedServiceStart(ServiceStartMode.Automatic);

        private void ChangeSelectedServiceStart(ServiceStartMode mode)
        {
            if (ServicesGrid.SelectedItem is not ServiceInspection svc) return;
            if (mode == ServiceStartMode.Disabled && svc.IsProtectedCore)
            {
                MessageBox.Show(this, $"'{svc.DisplayName}' ({svc.ServiceName}) is a Core Protected Windows service.", "Protected Service", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (mode == ServiceStartMode.Disabled && svc.DependentServices.Count > 0)
            {
                var activeDeps = ServicesManagerService.Instance.GetActiveDependents(svc.ServiceName);
                if (activeDeps.Count > 0)
                {
                    var confirm = MessageBox.Show(this, $"Active services depend on {svc.DisplayName}:\n• {string.Join("\n• ", activeDeps)}\n\nDisable anyway?", "Dependent Services Warning", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                    if (confirm != MessageBoxResult.Yes) return;
                }
            }

            SnapshotService.Instance.Capture($"Service {svc.ServiceName} before {mode}", "Service", Array.Empty<(string, string, string?)>(), new[] { svc.ServiceName });
            if (ServicesManagerService.Instance.SetStartType(svc.ServiceName, mode, out string? err))
            {
                if (mode == ServiceStartMode.Disabled) ServicesManagerService.Instance.TryStopService(svc.ServiceName, out _);
                StatusFooterText.Text = $"Service '{svc.ServiceName}' set to {mode}.";
                _ = LoadProcessesAndServicesAsync();
            }
            else
            {
                StatusFooterText.Text = $"Failed: {err}";
            }
        }

        private void OnInspectServiceDependentsClick(object sender, RoutedEventArgs e)
        {
            if (ServicesGrid.SelectedItem is not ServiceInspection svc) return;
            var deps = svc.DependentServices;
            string msg = deps.Count == 0
                ? $"No services depend on '{svc.DisplayName}'."
                : $"Services depending on '{svc.DisplayName}':\n• " + string.Join("\n• ", deps);
            MessageBox.Show(this, msg, "Service Dependencies", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private async void OnDisableTelemetryTasksClick(object sender, RoutedEventArgs e)
        {
            var def = TweakCatalogService.Instance.FindById("proc.disable_telemetry_tasks");
            if (def == null) return;
            TweakExecutorService.Instance.Apply(def);
            await LoadProcessesAndServicesAsync();
        }

        // ==================== TWEAKS EXPLORER ====================

        private async void OnReprobeTweaksClick(object sender, RoutedEventArgs e) => await LoadTweaksAsync();

        private async Task LoadTweaksAsync()
        {
            StatusFooterText.Text = "Probing live OS Registry & Service states...";
            bool ar = LocalizationService.IsArabic;
            var appliedBg = (Brush)FindResource("SuccessMutedBrush");
            var appliedFg = (Brush)FindResource("SuccessTextBrush");
            var defaultBg = (Brush)FindResource("InsetBackgroundBrush");
            var defaultFg = (Brush)FindResource("TextSecondaryBrush");

            var cards = await Task.Run(() =>
            {
                return TweakCatalogService.Instance.AllTweaks.Select(def =>
                {
                    var s = TweakExecutorService.Instance.EvaluateState(def, probeTasks: false);
                    return new TweakCardVm
                    {
                        Id = def.Id,
                        Title = ar ? def.TitleAr : def.TitleEn,
                        Description = ar ? def.DescriptionAr : def.DescriptionEn,
                        SafetyLabel = def.SafetyTier.ToString(),
                        StatusText = s.IsApplied ? "Applied" : "Default",
                        StatusBadgeBg = s.IsApplied ? appliedBg : defaultBg,
                        StatusBadgeFg = s.IsApplied ? appliedFg : defaultFg,
                        LiveValuesLine = $"Live: {s.CurrentValueSummary}   |   Target: {s.TargetValueSummary}",
                        SideEffectLine = ar ? def.SideEffectAr : def.SideEffectEn,
                        Caveat = s.CaveatNotice ?? "",
                        CanUndo = s.CanUndoFromSnapshot,
                        IsApplied = s.IsApplied,
                        Category = def.Category
                    };
                }).ToList();
            });

            _allTweakCards = cards;
            FilterTweaksUi();
            StatusFooterText.Text = $"Probed {_allTweakCards.Count} curated tweaks.";
        }

        private void OnFilterTweaksChanged(object sender, EventArgs e) => FilterTweaksUi();

        private void FilterTweaksUi()
        {
            if (TweaksItemsControl == null) return;
            string q = GlobalSearchBox.Text?.Trim() ?? string.Empty;
            int catIdx = TweakCategoryCombo?.SelectedIndex ?? 0;
            bool hideApplied = OnlyPendingTweaksCheck?.IsChecked == true;

            IEnumerable<TweakCardVm> filtered = _allTweakCards;
            if (catIdx > 0)
            {
                TweakCategory cat = (TweakCategory)(catIdx - 1);
                filtered = filtered.Where(t => t.Category == cat);
            }
            if (hideApplied)
            {
                filtered = filtered.Where(t => !t.IsApplied);
            }
            if (!string.IsNullOrEmpty(q))
            {
                filtered = filtered.Where(t =>
                    t.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    t.Description.Contains(q, StringComparison.OrdinalIgnoreCase));
            }

            TweaksItemsControl.ItemsSource = filtered.ToList();
        }

        private async void OnApplySingleTweakClick(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string id) return;
            var def = TweakCatalogService.Instance.FindById(id);
            if (def == null) return;
            var res = TweakExecutorService.Instance.Apply(def);
            if (res.RebootRequired) RebootNoticeText.Visibility = Visibility.Visible;
            StatusFooterText.Text = $"Applied '{def.TitleEn}' (Snapshot {res.SnapshotId}).";
            await LoadTweaksAsync();
            RefreshSnapshotsAndQuarantine();
            UpdateMetricsHeader();
        }

        private async void OnUndoSingleTweakClick(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string id) return;
            var res = TweakExecutorService.Instance.UndoFromLatestSnapshot(id);
            StatusFooterText.Text = res.Success ? $"Reverted '{id}' cleanly." : string.Join("; ", res.Warnings);
            await LoadTweaksAsync();
            UpdateMetricsHeader();
        }

        private async void OnExportAuditClick(object sender, RoutedEventArgs e)
        {
            var sfd = new SaveFileDialog
            {
                Filter = "Markdown Audit Report (*.md)|*.md|JSON Audit Report (*.json)|*.json",
                FileName = $"CryoTweaks_Audit_{DateTime.Now:yyyyMMdd_HHmm}.md"
            };
            if (sfd.ShowDialog(this) != true) return;

            StatusFooterText.Text = "Probing all tweaks for configuration audit export...";
            string path = await Task.Run(() => AuditExportService.ExportToFile(sfd.FileName));
            StatusFooterText.Text = $"Exported configuration audit to {path}";
        }

        // ==================== SHELL CONTEXT MENU CLEANER ====================

        private async void OnRefreshShellMenuClick(object sender, RoutedEventArgs e) => await LoadShellMenuAsync();

        private async Task LoadShellMenuAsync()
        {
            StatusFooterText.Text = "Enumerating Shell Context-Menu handlers & verbs...";
            _allShellEntries = await Task.Run(() => ShellExtensionService.Instance.EnumerateEntries().ToList());
            FilterShellMenuUi(GlobalSearchBox.Text?.Trim() ?? string.Empty);
            ShellDisableBtn.IsEnabled = false;
            ShellEnableBtn.IsEnabled = false;
        }

        private void OnShellFilterClick(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tag)
            {
                _shellFilter = tag;
                UpdatePillHighlights();
                FilterShellMenuUi(GlobalSearchBox.Text?.Trim() ?? string.Empty);
            }
        }

        private void FilterShellMenuUi(string q)
        {
            if (ShellMenuGrid == null) return;
            IEnumerable<ShellMenuEntry> filtered = _shellFilter switch
            {
                "ThirdParty" => _allShellEntries.Where(e => !e.IsSystemProtected),
                "Disabled" => _allShellEntries.Where(e => e.IsDisabled),
                _ => _allShellEntries
            };

            if (!string.IsNullOrWhiteSpace(q))
            {
                filtered = filtered.Where(e =>
                    e.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    e.Scope.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    e.DllPath.Contains(q, StringComparison.OrdinalIgnoreCase));
            }

            var list = filtered.ToList();
            ShellMenuGrid.ItemsSource = list;
            StatusFooterText.Text = $"Showing {list.Count} shell context-menu entries ({_shellFilter}).";
        }

        private void OnShellEntrySelectedChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ShellMenuGrid.SelectedItem is not ShellMenuEntry entry)
            {
                ShellDisableBtn.IsEnabled = false;
                ShellEnableBtn.IsEnabled = false;
                return;
            }
            ShellDisableBtn.IsEnabled = !entry.IsDisabled && !entry.IsSystemProtected;
            ShellEnableBtn.IsEnabled = entry.IsDisabled;
        }

        private async void OnDisableShellEntryClick(object sender, RoutedEventArgs e)
        {
            if (ShellMenuGrid.SelectedItem is not ShellMenuEntry entry) return;
            var (ok, err) = ShellExtensionService.Instance.SetEntryEnabled(entry, enabled: false);
            StatusFooterText.Text = ok ? $"Disabled shell entry '{entry.Name}' (snapshot saved)." : $"Failed: {err}";
            await LoadShellMenuAsync();
            RefreshSnapshotsAndQuarantine();
        }

        private async void OnEnableShellEntryClick(object sender, RoutedEventArgs e)
        {
            if (ShellMenuGrid.SelectedItem is not ShellMenuEntry entry) return;
            var (ok, err) = ShellExtensionService.Instance.SetEntryEnabled(entry, enabled: true);
            StatusFooterText.Text = ok ? $"Enabled shell entry '{entry.Name}'." : $"Failed: {err}";
            await LoadShellMenuAsync();
            RefreshSnapshotsAndQuarantine();
        }

        // ==================== APPX STUDIO ====================

        private async void OnRefreshAppxClick(object sender, RoutedEventArgs e) => await LoadAppxAsync();
        private void OnFilterAppxChanged(object sender, RoutedEventArgs e) => FilterAppxUi(GlobalSearchBox.Text?.Trim() ?? string.Empty);

        private async Task LoadAppxAsync()
        {
            _allAppx = await Task.Run(() => AppxManagerService.Instance.EnumerateInstalledPackages().ToList());
            FilterAppxUi(GlobalSearchBox.Text?.Trim() ?? string.Empty);
            RemoveAppxBtn.IsEnabled = false;

            var history = SettingsService.Instance.Current.RemovedAppxHistory;
            RemovedAppxList.ItemsSource = history
                .Select(r => $"{r.DisplayName} ({r.PackageName})  •  Removed {r.RemovedUtc:yyyy-MM-dd}  [Double-click to open Store]")
                .ToList();
            OpenStoreHistoryBtn.IsEnabled = false;
        }

        private void OnAppxSelectedChanged(object sender, SelectionChangedEventArgs e)
        {
            RemoveAppxBtn.IsEnabled = AppxGrid.SelectedItem is AppxPackageEntry pkg &&
                                      pkg.Classification != AppxSafetyClass.SystemProtected;
        }

        private void OnRemovedAppxSelectedChanged(object sender, SelectionChangedEventArgs e)
        {
            OpenStoreHistoryBtn.IsEnabled = RemovedAppxList.SelectedIndex >= 0 &&
                                            RemovedAppxList.SelectedIndex < SettingsService.Instance.Current.RemovedAppxHistory.Count;
        }

        private void OnRemovedAppxDoubleClick(object sender, MouseButtonEventArgs e)
        {
            OnOpenRemovedAppxStoreClick(sender, e);
        }

        private void FilterAppxUi(string q)
        {
            bool showCore = AppxShowProtectedCheck?.IsChecked == true;
            IEnumerable<AppxPackageEntry> list = showCore
                ? _allAppx
                : _allAppx.Where(a => a.Classification != AppxSafetyClass.SystemProtected);
            if (!string.IsNullOrWhiteSpace(q))
            {
                list = list.Where(a =>
                    a.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    a.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
            }
            AppxGrid.ItemsSource = list.ToList();
        }

        private async void OnRemoveSelectedAppxClick(object sender, RoutedEventArgs e)
        {
            if (AppxGrid.SelectedItem is not AppxPackageEntry pkg) return;
            if (pkg.Classification == AppxSafetyClass.SystemProtected)
            {
                MessageBox.Show(this, $"'{pkg.DisplayName}' is System Protected to keep Windows Store and Shell healthy.", "System Protected", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            bool deprov = AppxDeprovisionCheck.IsChecked == true;
            await AppxManagerService.Instance.RemovePackageAsync(pkg.PackageFullName, deprov);
            await LoadAppxAsync();
        }

        private void OnOpenRemovedAppxStoreClick(object sender, RoutedEventArgs e)
        {
            int idx = RemovedAppxList.SelectedIndex;
            var history = SettingsService.Instance.Current.RemovedAppxHistory;
            if (idx < 0 || idx >= history.Count) return;
            string uri = AppxManagerService.Instance.BuildReinstallStoreUri(history[idx].PackageFamilyName);
            Process.Start(new ProcessStartInfo { FileName = uri, UseShellExecute = true });
        }

        // ==================== SNAPSHOTS, QUARANTINE & SETTINGS ====================

        private void RefreshSnapshotsAndQuarantine()
        {
            var snaps = SnapshotService.Instance.ListSnapshots();
            var quar = QuarantineService.Instance.ListSessions();

            SnapshotsList.ItemsSource = snaps
                .Select(s => $"{s.SnapshotId} | {s.TriggerSource}: {s.Label} ({s.RegistryEntries.Count} reg, {s.ServiceEntries.Count} svc)")
                .ToList();

            QuarantineList.ItemsSource = quar
                .Select(q => $"{q.SessionId} | {q.ProgramName} ({q.Files.Count} files, {q.RegistryEntries.Count} reg, {q.TotalOriginalBytes / 1024.0:0.0} KB)")
                .ToList();

            VaultStatsSub.Text = $"Snapshots: {snaps.Count} • Quarantine: {quar.Count}";
        }

        private void OnInspectSelectedSnapshotClick(object sender, RoutedEventArgs e)
        {
            int idx = SnapshotsList.SelectedIndex;
            var snaps = SnapshotService.Instance.ListSnapshots();
            if (idx < 0 || idx >= snaps.Count) return;

            var dlg = new SnapshotInspectorWindow(snaps[idx]) { Owner = this };
            dlg.ShowDialog();
        }

        private void OnCaptureManualSnapshotClick(object sender, RoutedEventArgs e)
        {
            var allTweaks = TweakCatalogService.Instance.AllTweaks;
            var snap = TweakExecutorService.Instance.CaptureForTweaks($"Manual Baseline {DateTime.Now:yyyy-MM-dd HH:mm}", "Manual", allTweaks, "manual");
            StatusFooterText.Text = $"Captured Manual Snapshot '{snap.SnapshotId}' ({snap.RegistryEntries.Count} keys, {snap.ServiceEntries.Count} services).";
            RefreshSnapshotsAndQuarantine();
        }

        private void OnRestoreSelectedSnapshotClick(object sender, RoutedEventArgs e)
        {
            int idx = SnapshotsList.SelectedIndex;
            var snaps = SnapshotService.Instance.ListSnapshots();
            if (idx < 0 || idx >= snaps.Count) return;

            var res = SnapshotService.Instance.Restore(snaps[idx].SnapshotId);
            if (res.RebootRecommended) RebootNoticeText.Visibility = Visibility.Visible;
            StatusFooterText.Text = $"Restored snapshot '{snaps[idx].Label}' ({res.RegistryRestored} restored, {res.RegistryDeleted} deleted).";
            UpdateMetricsHeader();
        }

        private void OnExportSelectedSnapshotRegClick(object sender, RoutedEventArgs e)
        {
            int idx = SnapshotsList.SelectedIndex;
            var snaps = SnapshotService.Instance.ListSnapshots();
            if (idx < 0 || idx >= snaps.Count) return;

            var sfd = new SaveFileDialog
            {
                Filter = "Windows Registry File (*.reg)|*.reg",
                FileName = $"CryoTweaks_{snaps[idx].SnapshotId}.reg"
            };
            if (sfd.ShowDialog(this) == true)
            {
                SnapshotService.Instance.ExportToRegFile(snaps[idx], sfd.FileName);
                StatusFooterText.Text = $"Exported .reg backup to {sfd.FileName}";
            }
        }

        private void OnRestoreQuarantineClick(object sender, RoutedEventArgs e)
        {
            int idx = QuarantineList.SelectedIndex;
            var list = QuarantineService.Instance.ListSessions();
            if (idx < 0 || idx >= list.Count) return;
            var (count, errors) = QuarantineService.Instance.RestoreSession(list[idx].SessionId);
            StatusFooterText.Text = errors.Count == 0
                ? $"Restored {count} quarantined item(s) back to original locations."
                : $"Restored {count} item(s) with warnings: {errors[0]}";
            RefreshSnapshotsAndQuarantine();
        }

        private void OnPurgeQuarantineClick(object sender, RoutedEventArgs e)
        {
            int idx = QuarantineList.SelectedIndex;
            var list = QuarantineService.Instance.ListSessions();
            if (idx < 0 || idx >= list.Count) return;

            var target = list[idx];
            string title = LocalizationService.Get("Snap_PurgeConfirmTitle", "Confirm Permanent Purge");
            string body = LocalizationService.FormatFallback(
                "Snap_PurgeConfirmBody",
                "Permanently delete Quarantine session '{0}' ({1} files, {2} registry entries)? This cannot be undone.",
                target.ProgramName,
                target.Files.Count,
                target.RegistryEntries.Count);

            if (MessageBox.Show(this, body, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                return;
            }

            QuarantineService.Instance.PurgeSession(target.SessionId);
            StatusFooterText.Text = $"Purged Quarantine session '{target.SessionId}'.";
            RefreshSnapshotsAndQuarantine();
        }

        private void UpdatePillHighlights()
        {
            var activeBg = (Brush)FindResource("AccentSoftBrush");
            var activeFg = (Brush)FindResource("AccentTextBrush");
            var normalBg = (Brush)FindResource("CardBackgroundBrush");
            var normalFg = (Brush)FindResource("TextPrimaryBrush");

            ApplyPillStyle(FilterDesktopBtn, _programSourceFilter == "Desktop", activeBg, activeFg, normalBg, normalFg);
            ApplyPillStyle(FilterStoreBtn, _programSourceFilter == "Store", activeBg, activeFg, normalBg, normalFg);
            ApplyPillStyle(FilterAllAppsBtn, _programSourceFilter == "All", activeBg, activeFg, normalBg, normalFg);
            ApplyPillStyle(FilterOrphanedBtn, _programSourceFilter == "Orphaned", activeBg, activeFg, normalBg, normalFg);

            ApplyPillStyle(SvcFilterBloatBtn, _serviceFilter == "Safe", activeBg, activeFg, normalBg, normalFg);
            ApplyPillStyle(SvcFilterAllBtn, _serviceFilter == "All", activeBg, activeFg, normalBg, normalFg);
            ApplyPillStyle(SvcFilterCoreBtn, _serviceFilter == "Core", activeBg, activeFg, normalBg, normalFg);

            ApplyPillStyle(ShellFilterThirdPartyBtn, _shellFilter == "ThirdParty", activeBg, activeFg, normalBg, normalFg);
            ApplyPillStyle(ShellFilterAllBtn, _shellFilter == "All", activeBg, activeFg, normalBg, normalFg);
            ApplyPillStyle(ShellFilterDisabledBtn, _shellFilter == "Disabled", activeBg, activeFg, normalBg, normalFg);
        }

        private static void ApplyPillStyle(Button? btn, bool active, Brush activeBg, Brush activeFg, Brush normalBg, Brush normalFg)
        {
            if (btn == null) return;
            btn.Background = active ? activeBg : normalBg;
            btn.Foreground = active ? activeFg : normalFg;
        }

        private void LoadSettingsIntoUi()
        {
            _suppressSettingsSync = true;
            try
            {
                var s = SettingsService.Instance.Current;
                CloseToTrayCheck.IsChecked = s.CloseToTray;
                QuarantineDefaultCheck.IsChecked = s.QuarantineDeletedLeftovers;
                RestorePointDefaultCheck.IsChecked = s.TryRestorePointOnMajorPreset;
                SelectComboItem(LanguageCombo, s.Language);
                SelectComboItem(ThemeCombo, s.Theme);
                SelectComboItem(AccentCombo, s.AccentPreset);
            }
            finally
            {
                _suppressSettingsSync = false;
            }
        }

        private static void SelectComboItem(ComboBox box, string value)
        {
            for (int i = 0; i < box.Items.Count; i++)
            {
                if (box.Items[i] is ComboBoxItem item &&
                    string.Equals(item.Content?.ToString(), value, StringComparison.OrdinalIgnoreCase))
                {
                    box.SelectedIndex = i;
                    return;
                }
            }
            if (box.Items.Count > 0) box.SelectedIndex = 0;
        }

        private void OnSettingsToggleChanged(object sender, RoutedEventArgs e)
        {
            if (_suppressSettingsSync) return;
            var s = SettingsService.Instance.Current;
            s.CloseToTray = CloseToTrayCheck.IsChecked == true;
            s.QuarantineDeletedLeftovers = QuarantineDefaultCheck.IsChecked == true;
            s.TryRestorePointOnMajorPreset = RestorePointDefaultCheck.IsChecked == true;
            SettingsService.Instance.Save();
            ((App)Application.Current).SyncTrayOption();
        }

        private void OnLanguageComboChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSettingsSync) return;
            if (LanguageCombo.SelectedItem is ComboBoxItem item && item.Content is string lang)
            {
                SettingsService.Instance.Current.Language = lang;
                SettingsService.Instance.Save();
                LocalizationService.ApplyLanguage(lang);
                BuildPresetCards();
                _ = LoadTweaksAsync();
            }
        }

        private void OnThemeComboChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSettingsSync) return;
            if (ThemeCombo.SelectedItem is ComboBoxItem item && item.Content is string theme)
            {
                SettingsService.Instance.Current.Theme = theme;
                SettingsService.Instance.Save();
                ThemeService.Apply(theme, force: true, SettingsService.Instance.Current.AccentPreset);
                UpdatePillHighlights();
                BuildPresetCards();
            }
        }

        private void OnAccentComboChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSettingsSync) return;
            if (AccentCombo.SelectedItem is ComboBoxItem item && item.Content is string accent)
            {
                SettingsService.Instance.Current.AccentPreset = accent;
                SettingsService.Instance.Save();
                ThemeService.Apply(SettingsService.Instance.Current.Theme, force: true, accent);
                UpdatePillHighlights();
                BuildPresetCards();
            }
        }

        private void OnToggleLanguageClick(object sender, RoutedEventArgs e)
        {
            string next = LocalizationService.IsArabic ? "English" : "Arabic";
            SettingsService.Instance.Current.Language = next;
            SettingsService.Instance.Save();
            LocalizationService.ApplyLanguage(next);
            LoadSettingsIntoUi();
            BuildPresetCards();
            _ = LoadTweaksAsync();
        }

        private void OnToggleThemeClick(object sender, RoutedEventArgs e)
        {
            string next = ThemeService.IsLight ? "Dark" : "Light";
            SettingsService.Instance.Current.Theme = next;
            SettingsService.Instance.Save();
            ThemeService.Apply(next, force: true, SettingsService.Instance.Current.AccentPreset);
            LoadSettingsIntoUi();
            UpdatePillHighlights();
            BuildPresetCards();
        }

        private async void OnCheckUpdatesClick(object sender, RoutedEventArgs e)
        {
            UpdateStatusText.Text = "Checking ZerroDevs/CryoTweaks releases...";
            try
            {
                var rel = await UpdateService.Instance.GetLatestReleaseAsync();
                if (rel == null)
                {
                    UpdateStatusText.Text = $"Up to date (v{UpdateService.CurrentVersion}) — no published release found yet.";
                    UpdateStatusService.Instance.Record(UpdateCheckOutcome.NoReleases, UpdateService.CurrentVersion);
                    return;
                }

                if (UpdateService.IsUpdateAvailable(rel.Version, UpdateService.CurrentVersion))
                {
                    UpdateStatusText.Text = $"Update available: v{rel.Version} ({rel.FileName})";
                    UpdateStatusService.Instance.Record(UpdateCheckOutcome.Available, rel.Version, rel.Tag);
                    var ask = MessageBox.Show(this, $"New CryoTweaks v{rel.Version} available!\n\nDownload and install now?", "Update Available", MessageBoxButton.YesNo, MessageBoxImage.Information);
                    if (ask == MessageBoxResult.Yes)
                    {
                        var prep = await UpdateService.Instance.DownloadAndVerifyAsync(rel);
                        UpdateService.Instance.LaunchPreparedUpdate(prep);
                        ((App)Application.Current).ExitApplicationCompletely();
                    }
                }
                else
                {
                    UpdateStatusText.Text = $"You are running the latest version (v{UpdateService.CurrentVersion}).";
                    UpdateStatusService.Instance.Record(UpdateCheckOutcome.UpToDate, rel.Version);
                }
            }
            catch (Exception ex)
            {
                UpdateStatusText.Text = $"Update check failed: {ex.Message}";
                UpdateStatusService.Instance.Record(UpdateCheckOutcome.Failed, UpdateService.CurrentVersion, ex.Message);
            }
        }
    }
}
