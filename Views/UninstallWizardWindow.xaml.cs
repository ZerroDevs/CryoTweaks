using System;
using System.Windows;
using CryoTweaks.Models;
using CryoTweaks.Services;

namespace CryoTweaks.Views
{
    public partial class UninstallWizardWindow : Window
    {
        private readonly LeftoverScanResult _scan;
        private readonly InstalledProgramEntry _program;

        public QuarantineExecutionReport? ExecutionReport { get; private set; }

        public UninstallWizardWindow(InstalledProgramEntry program, LeftoverScanResult scan, bool defaultQuarantine)
        {
            InitializeComponent();
            LocalizationService.ApplyWindow(this);
            Loaded += (_, _) => ThemeService.ApplyWindowTitleBar(this);

            _program = program;
            _scan = scan;
            QuarantineCheck.IsChecked = defaultQuarantine;

            HeaderText.Text = $"Leftovers Found for '{program.DisplayName}'";
            SummaryText.Text = $"Depth: {scan.Depth}  |  {scan.Items.Count} item(s)  |  Total recoverable: {scan.TotalSizeBytes / (1024.0 * 1024.0):0.00} MB";

            if (scan.GuardNotes.Count > 0)
            {
                GuardBanner.Visibility = Visibility.Visible;
                GuardNotesText.Text = string.Join(Environment.NewLine, scan.GuardNotes);
            }

            LeftoverListControl.ItemsSource = scan.Items;
            if (scan.Items.Count == 0)
            {
                DeleteBtn.IsEnabled = false;
                SummaryText.Text += " — Clean uninstall! No leftover traces detected.";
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
            ExecutionReport = QuarantineService.Instance.RemoveLeftovers(
                _program.DisplayName,
                _program.Publisher,
                _scan.Items,
                useQuarantine);
            DialogResult = true;
            Close();
        }
    }
}
