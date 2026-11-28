using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CryoTweaks.Services
{
    /// <summary>
    /// Cached Win32 shell icon extractor returning frozen WPF BitmapSources for installed apps.
    /// </summary>
    public static class AppIconService
    {
        private static readonly ConcurrentDictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

        public static ImageSource? GetProgramIcon(string? displayIconRaw, string? installLocation)
        {
            string candidate = ResolveIconFile(displayIconRaw, installLocation);
            if (string.IsNullOrWhiteSpace(candidate) || !File.Exists(candidate))
            {
                return null;
            }

            return Cache.GetOrAdd(candidate, ExtractFrozenIcon);
        }

        private static string ResolveIconFile(string? displayIconRaw, string? installLocation)
        {
            if (!string.IsNullOrWhiteSpace(displayIconRaw))
            {
                string s = Environment.ExpandEnvironmentVariables(displayIconRaw.Trim());
                if (s.StartsWith('"'))
                {
                    int end = s.IndexOf('"', 1);
                    if (end > 1) s = s[1..end];
                }
                int comma = s.LastIndexOf(',');
                if (comma > 2)
                {
                    s = s[..comma];
                }
                s = s.Trim().Trim('"');
                if (File.Exists(s)) return s;
            }

            if (!string.IsNullOrWhiteSpace(installLocation) && Directory.Exists(installLocation))
            {
                try
                {
                    foreach (string exe in Directory.EnumerateFiles(installLocation, "*.exe", SearchOption.TopDirectoryOnly))
                    {
                        string name = Path.GetFileName(exe);
                        if (!name.Contains("unins", StringComparison.OrdinalIgnoreCase) &&
                            !name.Contains("update", StringComparison.OrdinalIgnoreCase))
                        {
                            return exe;
                        }
                    }
                }
                catch { }
            }

            return string.Empty;
        }

        private static ImageSource? ExtractFrozenIcon(string filePath)
        {
            try
            {
                if (NativeMethods.SHGetFileInfoW(filePath, 0, out var shfi,
                    (uint)Marshal.SizeOf<NativeMethods.SHFILEINFO>(),
                    NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_SMALLICON) == IntPtr.Zero ||
                    shfi.hIcon == IntPtr.Zero)
                {
                    return null;
                }

                try
                {
                    var src = Imaging.CreateBitmapSourceFromHIcon(
                        shfi.hIcon,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromWidthAndHeight(20, 20));
                    src.Freeze();
                    return src;
                }
                finally
                {
                    NativeMethods.DestroyIcon(shfi.hIcon);
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
