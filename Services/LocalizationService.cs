using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Markup;

namespace CryoTweaks.Services
{
    /// <summary>
    /// Handles EN / AR ResourceDictionary switching and RTL window FlowDirection.
    /// </summary>
    public static class LocalizationService
    {
        public static event EventHandler? LanguageChanged;

        public static string CurrentLanguage { get; private set; } = "English";

        public static bool IsArabic =>
            string.Equals(CurrentLanguage, "Arabic", StringComparison.OrdinalIgnoreCase);

        public static FlowDirection CurrentFlowDirection =>
            IsArabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

        public static void ApplyLanguage(string? language)
        {
            string normalized = Normalize(language);
            CurrentLanguage = normalized;

            string cultureName = IsArabic ? "ar-SA" : "en-US";
            var culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.DefaultThreadCurrentCulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = culture;
            Thread.CurrentThread.CurrentCulture = culture;
            Thread.CurrentThread.CurrentUICulture = culture;

            var app = Application.Current;
            if (app != null)
            {
                string sourceUri = IsArabic
                    ? "Resources/Strings.ar.xaml"
                    : "Resources/Strings.en.xaml";

                try
                {
                    var existing = app.Resources.MergedDictionaries
                        .Where(d => d.Source != null && d.Source.OriginalString.Contains("Resources/Strings.", StringComparison.OrdinalIgnoreCase))
                        .ToList();
                    foreach (var d in existing)
                    {
                        app.Resources.MergedDictionaries.Remove(d);
                    }

                    app.Resources.MergedDictionaries.Add(new ResourceDictionary
                    {
                        Source = new Uri(sourceUri, UriKind.Relative)
                    });
                }
                catch
                {
                    // Headless or test host without pack URI context.
                }

                foreach (Window window in app.Windows)
                {
                    ApplyWindow(window);
                }
            }

            LanguageChanged?.Invoke(null, EventArgs.Empty);
        }

        public static void ApplyWindow(Window window)
        {
            if (window == null) return;
            window.FlowDirection = CurrentFlowDirection;
            window.Language = XmlLanguage.GetLanguage(IsArabic ? "ar" : "en-US");
        }

        public static string Get(string key, string? fallback = null)
        {
            if (string.IsNullOrWhiteSpace(key)) return fallback ?? string.Empty;
            var app = Application.Current;
            if (app != null)
            {
                object? value = app.TryFindResource(key);
                if (value is string s && !string.IsNullOrEmpty(s))
                {
                    return s;
                }
            }
            return fallback ?? key;
        }

        public static string Format(string key, params object[] args) =>
            FormatFallback(key, key, args);

        public static string FormatFallback(string key, string fallbackPattern, params object[] args)
        {
            string pattern = Get(key, fallbackPattern);
            try
            {
                return string.Format(CultureInfo.CurrentCulture, pattern, args);
            }
            catch
            {
                return pattern;
            }
        }

        public static string Normalize(string? language)
        {
            if (string.IsNullOrWhiteSpace(language)) return "English";
            return language.Trim().StartsWith("ar", StringComparison.OrdinalIgnoreCase)
                ? "Arabic"
                : "English";
        }
    }
}
