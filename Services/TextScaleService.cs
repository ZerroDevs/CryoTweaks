using System;
using System.Globalization;
using System.Windows;
using Microsoft.Win32;

namespace CryoTweaks.Services
{
    /// <summary>
    /// Computes responsive font sizes from user scale preference and Windows Ease of Access scaling.
    /// </summary>
    public static class TextScaleService
    {
        public static double MinUserScale => 0.85;
        public static double MaxUserScale => 1.40;

        public static double CurrentFactor { get; private set; } = 1.0;

        public static void Apply(double userScaleFactor)
        {
            double clampedUser = Math.Clamp(double.IsNaN(userScaleFactor) ? 1.0 : userScaleFactor, MinUserScale, MaxUserScale);
            double windowsScale = ReadWindowsTextScale();
            double combined = Math.Clamp(clampedUser * windowsScale, 0.85, 1.85);
            CurrentFactor = combined;

            var app = Application.Current;
            if (app == null) return;

            app.Resources["FontScaleDisplay"] = Math.Round(22d * combined, 1);
            app.Resources["FontScaleTitle"] = Math.Round(16d * combined, 1);
            app.Resources["FontScaleSubtitle"] = Math.Round(13.5d * combined, 1);
            app.Resources["FontScaleBody"] = Math.Round(12.5d * combined, 1);
            app.Resources["FontScaleCaption"] = Math.Round(11d * combined, 1);
        }

        private static double ReadWindowsTextScale()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Accessibility");
                if (key?.GetValue("TextScaleFactor") is int pct && pct >= 100 && pct <= 225)
                {
                    return 1.0 + ((pct - 100) / 100.0 * 0.45);
                }
            }
            catch
            {
                // Default to 1.0.
            }
            return 1.0;
        }

        public static string FormatPercent(double factor)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:0}%", Math.Clamp(factor, MinUserScale, MaxUserScale) * 100d);
        }
    }
}
