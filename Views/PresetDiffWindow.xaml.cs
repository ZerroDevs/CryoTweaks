using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using CryoTweaks.Services;

namespace CryoTweaks.Views
{
    public sealed class DiffRowVm
    {
        public string TweakId { get; init; } = "";
        public string Title { get; init; } = "";
        public string DiffLine { get; init; } = "";
        public string StatusBadge { get; init; } = "";
        public string Caveat { get; init; } = "";
        public Visibility CaveatVisibility => string.IsNullOrWhiteSpace(Caveat) ? Visibility.Collapsed : Visibility.Visible;
        public bool IsSelected { get; set; }
    }

    public partial class PresetDiffWindow : Window
    {
        private readonly PresetProfile _preset;
        private readonly List<DiffRowVm> _rows;

        public string[] ApprovedTweakIds { get; private set; } = Array.Empty<string>();
        public bool TryRestorePoint { get; private set; }

        public PresetDiffWindow(PresetProfile preset, List<PresetDiffItem> diffItems, bool defaultRestorePoint)
        {
            InitializeComponent();
            LocalizationService.ApplyWindow(this);
            Loaded += (_, _) => ThemeService.ApplyWindowTitleBar(this);

            _preset = preset;
            bool ar = LocalizationService.IsArabic;
            TitleText.Text = $"{(ar ? preset.NameAr : preset.NameEn)} — Diff Preview";
            SubtitleText.Text = ar ? preset.SummaryAr : preset.SummaryEn;
            RestorePointCheck.IsChecked = defaultRestorePoint;

            _rows = diffItems.Select(d => new DiffRowVm
            {
                TweakId = d.TweakId,
                Title = d.Title + (d.RebootRequired ? " (Reboot)" : ""),
                DiffLine = $"Now: {d.CurrentSummary}  →  Target: {d.TargetSummary}",
                StatusBadge = d.AlreadyApplied ? "Applied" : d.Tier.ToString(),
                Caveat = d.Caveat ?? "",
                IsSelected = true
            }).ToList();

            DiffItemsControl.ItemsSource = _rows;
        }

        private void OnCancelClick(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void OnApplyClick(object sender, RoutedEventArgs e)
        {
            ApprovedTweakIds = _rows.Where(r => r.IsSelected).Select(r => r.TweakId).ToArray();
            TryRestorePoint = RestorePointCheck.IsChecked == true;
            DialogResult = true;
            Close();
        }
    }
}
