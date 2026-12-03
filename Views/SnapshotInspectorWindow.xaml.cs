using System;
using System.Collections.Generic;
using System.Linq;
using System.ServiceProcess;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using CryoTweaks.Models;
using CryoTweaks.Services;

namespace CryoTweaks.Views
{
    public sealed class SnapshotRegRowVm
    {
        public string RestoreAction { get; init; } = string.Empty;
        public string FullPath { get; init; } = string.Empty;
        public string ValueDisplay { get; init; } = string.Empty;
        public string ValueKind { get; init; } = string.Empty;
        public string CapturedValue { get; init; } = string.Empty;
        public string LiveValue { get; init; } = string.Empty;
    }

    public partial class SnapshotInspectorWindow : Window
    {
        public SnapshotInspectorWindow(SystemSnapshot snapshot, SnapshotService? snapshotService = null)
        {
            InitializeComponent();
            LocalizationService.ApplyWindow(this);
            Loaded += (_, _) => ThemeService.ApplyWindowTitleBar(this);

            var svc = snapshotService ?? SnapshotService.Instance;
            bool integrityOk = true;
            try
            {
                _ = svc.LoadSnapshot(snapshot.SnapshotId);
            }
            catch
            {
                integrityOk = false;
            }

            HeaderTitleText.Text = $"{snapshot.Label} ({snapshot.SnapshotId})";
            HeaderMetaText.Text = $"{snapshot.TriggerSource}  •  {snapshot.CreatedUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}  •  {snapshot.OsBuild}";

            if (integrityOk)
            {
                IntegrityText.Text = LocalizationService.Get("SnapInsp_ShaOk", "SHA-256 Verified");
            }
            else
            {
                IntegrityBadge.Background = (Brush)FindResource("DangerSoftBackgroundBrush");
                IntegrityText.Foreground = (Brush)FindResource("DangerTextBrush");
                IntegrityText.Text = LocalizationService.Get("SnapInsp_ShaFail", "Integrity Mismatch");
            }

            var regAcc = svc.RegistryAccessor;
            var rows = snapshot.RegistryEntries.Select(e =>
            {
                var (existedNow, _, liveVal) = regAcc.ReadValue(e.Hive, e.SubKey, e.ValueName);
                return new SnapshotRegRowVm
                {
                    RestoreAction = e.ExistedBefore
                        ? LocalizationService.Get("SnapInsp_ActRestore", "Restore")
                        : LocalizationService.Get("SnapInsp_ActDelete", "Delete (Added)"),
                    FullPath = $@"{e.Hive}\{e.SubKey}",
                    ValueDisplay = string.IsNullOrEmpty(e.ValueName) ? "(Default)" : e.ValueName,
                    ValueKind = e.ExistedBefore ? e.ValueKind : "—",
                    CapturedValue = e.ExistedBefore ? (e.SerializedValue ?? "null") : "Not Present",
                    LiveValue = existedNow ? (liveVal?.ToString() ?? "null") : "Missing"
                };
            }).ToList();

            RegistryEntriesGrid.ItemsSource = rows;

            var extra = new List<string>();
            foreach (var s in snapshot.ServiceEntries)
            {
                extra.Add($"[Service] {s.ServiceName} ({s.DisplayName}) — Before: {(ServiceStartMode)s.StartTypeBefore}, Running={s.WasRunning}");
            }
            foreach (var t in snapshot.ScheduledTaskEntries)
            {
                extra.Add($"[Task] {t.TaskPath} — WasEnabled={t.WasEnabled}");
            }
            if (extra.Count == 0)
            {
                extra.Add(LocalizationService.Get("SnapInsp_NoSvcTasks", "No services or scheduled tasks captured in this snapshot."));
            }
            ServicesTasksList.ItemsSource = extra;
        }

        private void OnCloseClick(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
        }
    }
}
