using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using CryoTweaks.Models;
using CryoTweaks.Services;

namespace CryoTweaks.Views
{
    public partial class UninstallWizardWindow : Window
    {
        private readonly List<(InstalledProgramEntry Program, LeftoverScanResult Scan)> _scans;
        private readonly List<LeftoverItem> _mergedItems;

        public QuarantineExecutionReport? ExecutionReport { get; private set; }

        public UninstallWizardWindow(InstalledProgramEntry program, LeftoverScanResult scan, bool defaultQuarantine)
            : this(new[] { (program, scan) }, defaultQuarantine)
        {
        }

        public UninstallWizardWindow(IReadOnlyList<(InstalledProgramEntry Program, LeftoverScanResult Scan)> scans, bool defaultQuarantine)
        {
            InitializeComponent();
            LocalizationService.ApplyWindow(this);
            Loaded += (_, _) => ThemeService.ApplyWindowTitleBar(this);

            _scans = scans.ToList();
            _mergedItems = _scans
                .SelectMany(s => s.Scan.Items)
                .GroupBy(i => i.PathOrKey, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.OrderByDescending(x => x.ConfidenceScore).First())
                .ToList();

            QuarantineCheck.IsChecked = defaultQuarantine;

            if (_scans.Count == 1)
            {
                HeaderText.Text = LocalizationService.FormatFallback(
                    "Wiz_HeaderSingle",
                    "Leftovers Found for '{0}'",
                    _scans[0].Program.DisplayName);
            }
            else
            {
                HeaderText.Text = LocalizationService.FormatFallback(
                    "Wiz_HeaderBatch",
                    "Batch Leftover Review ({0} applications)",
                    _scans.Count);
            }

            long totalBytes = _mergedItems.Sum(i => Math.Max(0, i.SizeBytes));
            string depthLabel = _scans.FirstOrDefault().Scan?.Depth.ToString() ?? "Moderate";
            SummaryText.Text = LocalizationService.FormatFallback(
                "Wiz_Summary",
                "Depth: {0}  |  {1} item(s)  |  Total recoverable: {2:0.00} MB",
                depthLabel,
                _mergedItems.Count,
                totalBytes / (1024.0 * 1024.0));

            var guardNotes = _scans.SelectMany(s => s.Scan.GuardNotes).Distinct().ToList();
            if (guardNotes.Count > 0)
            {
                GuardBanner.Visibility = Visibility.Visible;
                GuardNotesText.Text = string.Join(Environment.NewLine, guardNotes);
            }

            LeftoverListControl.ItemsSource = _mergedItems;
            if (_mergedItems.Count == 0)
            {
                DeleteBtn.IsEnabled = false;
                SummaryText.Text += " — " + LocalizationService.Get("Wiz_CleanEmpty", "Clean uninstall! No leftover traces detected.");
            }
        }

        private void OnSkipClick(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void OnCleanClick(object sender, RoutedEventArgs e)
        {
            bool useQuarantine = QuarantineCheck.IsChecked == true;
            int totalRemoved = 0;
            int totalQuarantined = 0;
            var allErrors = new List<string>();
            string? lastSessionId = null;

            foreach (var group in _mergedItems.Where(i => i.IsSelected)
                .GroupBy(i => i.SourceProgramName ?? (_scans.Count > 0 ? _scans[0].Program.DisplayName : "Batch")))
            {
                string pub = group.Select(g => g.SourcePublisher).FirstOrDefault(p => !string.IsNullOrWhiteSpace(p)) ?? string.Empty;
                var rep = QuarantineService.Instance.RemoveLeftovers(group.Key, pub, group, useQuarantine);
                totalRemoved += rep.RemovedCount;
                totalQuarantined += rep.QuarantinedFiles;
                if (!string.IsNullOrEmpty(rep.SessionId)) lastSessionId = rep.SessionId;
                allErrors.AddRange(rep.Errors);
            }

            ExecutionReport = new QuarantineExecutionReport
            {
                SessionId = lastSessionId,
                RemovedCount = totalRemoved,
                QuarantinedFiles = totalQuarantined,
                Errors = allErrors
            };
            DialogResult = true;
            Close();
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                OnSkipClick(sender, e);
                e.Handled = true;
            }
        }
    }
}
