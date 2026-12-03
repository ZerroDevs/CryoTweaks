using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CryoTweaks.Services;

namespace CryoTweaks.Views
{
    public partial class InstallTracesWindow : Window
    {
        private List<InstallTraceRecord> _traces = new();

        public InstallTraceRecord? SelectedTraceForCleanup { get; private set; }

        public InstallTracesWindow()
        {
            InitializeComponent();
            LocalizationService.ApplyWindow(this);
            Loaded += (_, _) => ThemeService.ApplyWindowTitleBar(this);
            ReloadTraces();
        }

        private void ReloadTraces()
        {
            _traces = InstallTracerService.Instance.ListTraces().ToList();
            TracesList.ItemsSource = _traces
                .Select(t => $"{t.Label} ({t.CapturedUtc.ToLocalTime():yyyy-MM-dd HH:mm}) — +{t.CreatedDirectories.Count}d / +{t.CreatedRegistryKeys.Count}k")
                .ToList();

            bool hasAny = _traces.Count > 0;
            EmptyTracesText.Visibility = hasAny ? Visibility.Collapsed : Visibility.Visible;
            TraceItemsList.ItemsSource = null;
            TraceDetailHeader.Text = LocalizationService.Get("Traces_SelectHint", "Select a saved trace to inspect captured folders and Registry keys");
            DeleteTraceBtn.IsEnabled = false;
            ScanWithTraceBtn.IsEnabled = false;
        }

        private void OnTraceSelected(object sender, SelectionChangedEventArgs e)
        {
            int idx = TracesList.SelectedIndex;
            if (idx < 0 || idx >= _traces.Count)
            {
                DeleteTraceBtn.IsEnabled = false;
                ScanWithTraceBtn.IsEnabled = false;
                TraceItemsList.ItemsSource = null;
                return;
            }

            var t = _traces[idx];
            TraceDetailHeader.Text = $"{t.Label} — {t.CreatedDirectories.Count} dir(s), {t.CreatedRegistryKeys.Count} key(s)";
            var lines = new List<string>();
            lines.AddRange(t.CreatedDirectories.Select(d => $"[DIR] {d}"));
            lines.AddRange(t.CreatedRegistryKeys.Select(k => $"[REG] {k}"));
            TraceItemsList.ItemsSource = lines;
            DeleteTraceBtn.IsEnabled = true;
            ScanWithTraceBtn.IsEnabled = true;
        }

        private void OnDeleteTraceClick(object sender, RoutedEventArgs e)
        {
            int idx = TracesList.SelectedIndex;
            if (idx < 0 || idx >= _traces.Count) return;
            InstallTracerService.Instance.DeleteTrace(_traces[idx].TraceId);
            ReloadTraces();
        }

        private void OnScanWithTraceClick(object sender, RoutedEventArgs e)
        {
            int idx = TracesList.SelectedIndex;
            if (idx < 0 || idx >= _traces.Count) return;
            SelectedTraceForCleanup = _traces[idx];
            DialogResult = true;
            Close();
        }

        private void OnCloseClick(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                OnCloseClick(sender, e);
                e.Handled = true;
            }
        }
    }
}
