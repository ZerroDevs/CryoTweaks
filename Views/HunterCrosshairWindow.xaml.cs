using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using CryoTweaks.Models;
using CryoTweaks.Services;

namespace CryoTweaks.Views
{
    public partial class HunterCrosshairWindow : Window
    {
        private readonly IReadOnlyList<InstalledProgramEntry> _programs;
        private HuntedWindowTarget? _target;

        public InstalledProgramEntry? SelectedProgramForUninstall { get; private set; }

        public HunterCrosshairWindow(IReadOnlyList<InstalledProgramEntry> programs)
        {
            InitializeComponent();
            LocalizationService.ApplyWindow(this);
            Loaded += (_, _) => ThemeService.ApplyWindowTitleBar(this);
            _programs = programs;
        }

        private async void OnCaptureClick(object sender, RoutedEventArgs e)
        {
            CaptureBtn.IsEnabled = false;
            KillBtn.IsEnabled = false;
            DeepUninstallBtn.IsEnabled = false;

            for (int ms = 2500; ms > 0; ms -= 500)
            {
                StatusText.Text = $"Hover target window... {(ms / 1000.0):0.0}s";
                await Task.Delay(500);
            }

            _target = WindowHunterService.InspectWindowAtCursor(_programs);
            CaptureBtn.IsEnabled = true;

            if (_target == null)
            {
                StatusText.Text = "No external window captured under cursor.";
                TargetDetailsText.Text = "Try again and keep pointer over another application window.";
                return;
            }

            StatusText.Text = $"Captured: {_target.ProcessName} (PID {_target.ProcessId})";
            TargetDetailsText.Text =
                $"Title: {_target.WindowTitle}\nExe: {_target.ExecutablePath}\nMatched Install: {_target.MatchedProgram?.DisplayName ?? "No exact ARP match"}";
            KillBtn.IsEnabled = true;
            DeepUninstallBtn.IsEnabled = _target.MatchedProgram != null;
        }

        private void OnKillClick(object sender, RoutedEventArgs e)
        {
            if (_target == null) return;
            if (WindowHunterService.TerminateProcess(_target.ProcessId))
            {
                StatusText.Text = $"Terminated PID {_target.ProcessId}.";
                KillBtn.IsEnabled = false;
            }
            else
            {
                StatusText.Text = "Could not terminate process (system-protected or already closed).";
            }
        }

        private void OnUninstallClick(object sender, RoutedEventArgs e)
        {
            if (_target?.MatchedProgram == null) return;
            SelectedProgramForUninstall = _target.MatchedProgram;
            DialogResult = true;
            Close();
        }
    }
}
