using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace CryoTweaks.Services
{
    /// <summary>
    /// Cryo-Family theme manager supporting Dark, Light, System, HighContrast, and 6 accent presets.
    /// </summary>
    public static class ThemeService
    {
        private static readonly Dictionary<string, string> DarkPalette = new()
        {
            ["WindowBorderBrush"] = "#2B88D8",
            ["WindowBackgroundBrush"] = "#141414",
            ["TitleBarBackgroundBrush"] = "#141414",
            ["HeaderBackgroundBrush"] = "#1B1B1B",
            ["PanelBackgroundBrush"] = "#1E1F22",
            ["PanelAltBackgroundBrush"] = "#18191C",
            ["CardBackgroundBrush"] = "#26282C",
            ["CardAltBackgroundBrush"] = "#2B2D32",
            ["InsetBackgroundBrush"] = "#16171A",
            ["DividerBrush"] = "#2F3136",
            ["BorderBrush"] = "#383B42",
            ["BorderStrongBrush"] = "#525760",
            ["BorderSubtleBrush"] = "#2E3036",
            ["InputBackgroundBrush"] = "#26282C",
            ["InputBorderBrush"] = "#4E535C",
            ["HoverBackgroundBrush"] = "#2F3238",
            ["ActiveBackgroundBrush"] = "#353840",
            ["TextPrimaryBrush"] = "#F2F2F2",
            ["TextTitleBrush"] = "#E6E6E6",
            ["TextSecondaryBrush"] = "#D0D3D9",
            ["TextTertiaryBrush"] = "#A2A6B0",
            ["TextMutedBrush"] = "#9FA4AE",
            ["TextDisabledBrush"] = "#7A7E87",
            ["IconBrush"] = "#B5B5B5",
            ["TooltipBackgroundBrush"] = "#1B1B1B",
            ["TooltipBorderBrush"] = "#4A4E57",
            ["MenuBackgroundBrush"] = "#202226",
            ["MenuBorderBrush"] = "#454952",
            ["MenuHoverBrush"] = "#2D3036",
            ["CheckboxBackgroundBrush"] = "#282B30",
            ["CheckboxBorderBrush"] = "#787E8A",
            ["AccentBrush"] = "#2B88D8",
            ["AccentHoverBrush"] = "#3A9AE8",
            ["AccentPressedBrush"] = "#1E6FAE",
            ["AccentSoftBrush"] = "#1E3A4A",
            ["AccentTextBrush"] = "#6FB8F2",
            ["AccentButtonBrush"] = "#2B88D8",
            ["AccentButtonTextBrush"] = "#FFFFFF",
            ["SuccessTextBrush"] = "#ABD068",
            ["SuccessBrush"] = "#ABD068",
            ["SuccessMutedBrush"] = "#1E331E",
            ["WarningTextBrush"] = "#F3C765",
            ["WarningSoftBackgroundBrush"] = "#332B19",
            ["DangerTextBrush"] = "#FAAA9A",
            ["DangerSoftBackgroundBrush"] = "#3A2424",
            ["DangerSoftHoverBrush"] = "#4A2929",
            ["ToggleOnTrackBrush"] = "#2B88D8",
            ["ToggleOnThumbBrush"] = "#FFFFFF",
            ["ToggleOffTrackBrush"] = "#3A3A3A",
            ["ToggleOffThumbBrush"] = "#B0B0B0",
            ["AlternateRowBrush"] = "#1B1B1B",
            ["HighlightRowBrush"] = "#1E3A4A",
            ["SelectionBrush"] = "#1E5C91",
            ["SelectionTextBrush"] = "#FFFFFF",
            ["ScrollThumbBrush"] = "#4A4A4A",
            ["ScrollThumbHoverBrush"] = "#5E5E5E",
            ["ScrollTrackBrush"] = "#1A1A1A",
            ["HeroBackgroundBrush"] = "#1B1B1B",
            ["HeroInsetBrush"] = "#162B3D",
            ["HeroGradientStartBrush"] = "#255D8E",
            ["HeroGradientEndBrush"] = "#1E9FD0"
        };

        private static readonly Dictionary<string, string> LightPalette = new()
        {
            ["WindowBorderBrush"] = "#1B6CB3",
            ["WindowBackgroundBrush"] = "#F5F3EF",
            ["TitleBarBackgroundBrush"] = "#F5F3EF",
            ["HeaderBackgroundBrush"] = "#EDEAE4",
            ["PanelBackgroundBrush"] = "#FFFFFF",
            ["PanelAltBackgroundBrush"] = "#FAF8F4",
            ["CardBackgroundBrush"] = "#F7F4EF",
            ["CardAltBackgroundBrush"] = "#F1EDE6",
            ["InsetBackgroundBrush"] = "#FBFAF7",
            ["DividerBrush"] = "#E7E1D8",
            ["BorderBrush"] = "#DDD7CD",
            ["BorderStrongBrush"] = "#CFC7BA",
            ["BorderSubtleBrush"] = "#E6E0D7",
            ["InputBackgroundBrush"] = "#FFFFFF",
            ["InputBorderBrush"] = "#B9B1A5",
            ["HoverBackgroundBrush"] = "#F0EDE7",
            ["ActiveBackgroundBrush"] = "#E8E4DC",
            ["TextPrimaryBrush"] = "#1C1A17",
            ["TextTitleBrush"] = "#2A2723",
            ["TextSecondaryBrush"] = "#5C564D",
            ["TextTertiaryBrush"] = "#746E64",
            ["TextMutedBrush"] = "#706A60",
            ["TextDisabledBrush"] = "#A39B90",
            ["IconBrush"] = "#4E4A43",
            ["TooltipBackgroundBrush"] = "#FFFFFF",
            ["TooltipBorderBrush"] = "#CFC7BA",
            ["MenuBackgroundBrush"] = "#FFFFFF",
            ["MenuBorderBrush"] = "#C9C1B5",
            ["MenuHoverBrush"] = "#F0EDE7",
            ["CheckboxBackgroundBrush"] = "#FFFFFF",
            ["CheckboxBorderBrush"] = "#A9A196",
            ["AccentBrush"] = "#1B6CB3",
            ["AccentHoverBrush"] = "#2B88D8",
            ["AccentPressedBrush"] = "#0F5C95",
            ["AccentSoftBrush"] = "#DCEAF6",
            ["AccentTextBrush"] = "#1B6CB3",
            ["AccentButtonBrush"] = "#1B6CB3",
            ["AccentButtonTextBrush"] = "#FFFFFF",
            ["SuccessTextBrush"] = "#4F7A16",
            ["SuccessBrush"] = "#4F7A16",
            ["SuccessMutedBrush"] = "#E4F1D5",
            ["WarningTextBrush"] = "#8A6500",
            ["WarningSoftBackgroundBrush"] = "#FBF2DB",
            ["DangerTextBrush"] = "#A8321B",
            ["DangerSoftBackgroundBrush"] = "#FBE7E3",
            ["DangerSoftHoverBrush"] = "#F5D6D0",
            ["ToggleOnTrackBrush"] = "#1B6CB3",
            ["ToggleOnThumbBrush"] = "#FFFFFF",
            ["ToggleOffTrackBrush"] = "#CFC7BA",
            ["ToggleOffThumbBrush"] = "#FFFFFF",
            ["AlternateRowBrush"] = "#F6F2EC",
            ["HighlightRowBrush"] = "#E3F1F9",
            ["SelectionBrush"] = "#DCEAF6",
            ["SelectionTextBrush"] = "#1C1A17",
            ["ScrollThumbBrush"] = "#C9C1B5",
            ["ScrollThumbHoverBrush"] = "#B9B1A5",
            ["ScrollTrackBrush"] = "#EFEAE2",
            ["HeroBackgroundBrush"] = "#EDEAE4",
            ["HeroInsetBrush"] = "#DCEAF6",
            ["HeroGradientStartBrush"] = "#1B5C96",
            ["HeroGradientEndBrush"] = "#1E73BA"
        };

        private static readonly Dictionary<string, (string DBase, string DHover, string DPress, string DSoft, string DText, string DH1, string DH2,
                                                      string LBase, string LHover, string LPress, string LSoft, string LText, string LH1, string LH2)> Accents =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["CryoBlue"] = ("#2B88D8", "#3A9AE8", "#1E6FAE", "#1E3A4A", "#6FB8F2", "#255D8E", "#1E9FD0",
                                "#1B6CB3", "#2B88D8", "#0F5C95", "#DCEAF6", "#1B6CB3", "#1B5C96", "#1E73BA"),
                ["Cyan"]     = ("#1BA8C7", "#2BC0DF", "#1487A1", "#143844", "#6CE0F7", "#195A72", "#1FA7C4",
                                "#0D819B", "#1BA8C7", "#096176", "#D9F1F6", "#0D819B", "#146078", "#188BA8"),
                ["Emerald"]  = ("#26A269", "#33B97B", "#1D8052", "#173728", "#6CE0A5", "#1C5A41", "#269E6B",
                                "#1B7F50", "#26A269", "#13613C", "#DCF2E6", "#1B7F50", "#175C3E", "#21875A"),
                ["Violet"]   = ("#7C5CE6", "#9073F2", "#6243C7", "#292145", "#B7A6FF", "#463587", "#6E52D4",
                                "#6244C5", "#7C5CE6", "#4B31A3", "#E9E3FA", "#6244C5", "#483296", "#6649C9")
            };

        private static bool _hooksAttached;
        private static string _configuredMode = "Dark";
        private static string _effectiveMode = "Dark";
        private static string _accentPreset = "CryoBlue";

        public static event EventHandler? ThemeChanged;
        public static bool IsLight => _effectiveMode == "Light";

        public static void Initialize(string? mode, string? accentPreset = null)
        {
            if (!_hooksAttached)
            {
                SystemEvents.UserPreferenceChanged += (_, _) =>
                {
                    var d = Application.Current?.Dispatcher;
                    if (d != null && !d.HasShutdownStarted && !d.HasShutdownFinished)
                    {
                        d.BeginInvoke(() => Apply(_configuredMode, force: true, _accentPreset));
                    }
                };
                _hooksAttached = true;
            }
            Apply(mode, force: true, accentPreset);
        }

        public static void Apply(string? mode, bool force = false, string? accentPreset = null)
        {
            string normalized = NormalizeMode(mode);
            string effective = normalized == "System" ? (IsSystemLight() ? "Light" : "Dark") : normalized;
            string nextAccent = string.IsNullOrWhiteSpace(accentPreset) || !Accents.ContainsKey(accentPreset) ? "CryoBlue" : accentPreset;

            _configuredMode = normalized;
            if (!force && effective == _effectiveMode && string.Equals(nextAccent, _accentPreset, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _effectiveMode = effective;
            _accentPreset = nextAccent;

            var app = Application.Current;
            if (app != null)
            {
                var palette = effective == "Light" ? LightPalette : DarkPalette;
                foreach (var kv in palette)
                {
                    app.Resources[kv.Key] = CreateFrozenBrush(kv.Value);
                }

                if (Accents.TryGetValue(nextAccent, out var a))
                {
                    bool light = effective == "Light";
                    app.Resources["AccentBrush"] = CreateFrozenBrush(light ? a.LBase : a.DBase);
                    app.Resources["AccentHoverBrush"] = CreateFrozenBrush(light ? a.LHover : a.DHover);
                    app.Resources["AccentPressedBrush"] = CreateFrozenBrush(light ? a.LPress : a.DPress);
                    app.Resources["AccentSoftBrush"] = CreateFrozenBrush(light ? a.LSoft : a.DSoft);
                    app.Resources["AccentTextBrush"] = CreateFrozenBrush(light ? a.LText : a.DText);
                    app.Resources["AccentButtonBrush"] = CreateFrozenBrush(light ? a.LBase : a.DBase);
                    app.Resources["WindowBorderBrush"] = CreateFrozenBrush(light ? a.LBase : a.DBase);
                    app.Resources["ToggleOnTrackBrush"] = CreateFrozenBrush(light ? a.LBase : a.DBase);
                    app.Resources["HeroGradientStartBrush"] = CreateFrozenBrush(light ? a.LH1 : a.DH1);
                    app.Resources["HeroGradientEndBrush"] = CreateFrozenBrush(light ? a.LH2 : a.DH2);
                }

                foreach (Window w in app.Windows)
                {
                    ApplyWindowTitleBar(w);
                }
            }

            ThemeChanged?.Invoke(null, EventArgs.Empty);
        }

        public static void ApplyWindowTitleBar(Window window)
        {
            try
            {
                var handle = new WindowInteropHelper(window).Handle;
                if (handle == IntPtr.Zero) return;
                int dark = IsLight ? 0 : 1;
                NativeMethods.DwmSetWindowAttribute(handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, Marshal.SizeOf<int>());
            }
            catch
            {
                // Optional on older builds.
            }
        }

        private static SolidColorBrush CreateFrozenBrush(string hex)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private static string NormalizeMode(string? mode) => mode?.Trim() switch
        {
            "Light" => "Light",
            "System" => "System",
            _ => "Dark"
        };

        private static bool IsSystemLight()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                if (key?.GetValue("AppsUseLightTheme") is int v) return v == 1;
            }
            catch { }
            return false;
        }
    }
}
