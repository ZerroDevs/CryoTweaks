using System;
using System.IO;
using Microsoft.Win32;

namespace CryoTweaks.Services
{
    public static class UpdateInstallationService
    {
        private const string UninstallKey =
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{B8E4C7D2-9A3E-4F18-92C4-31E9A84F7D02}_is1";

        public static bool IsInstalled() => IsInstalledAt(AppContext.BaseDirectory);

        public static bool IsInstalledAt(string baseDirectory)
        {
            if (string.IsNullOrWhiteSpace(baseDirectory)) return false;
            string normalized = Normalize(baseDirectory);

            if (MatchesUninstallLocation(RegistryHive.LocalMachine, RegistryView.Registry64, normalized) ||
                MatchesUninstallLocation(RegistryHive.LocalMachine, RegistryView.Registry32, normalized) ||
                MatchesUninstallLocation(RegistryHive.CurrentUser, RegistryView.Registry64, normalized) ||
                MatchesUninstallLocation(RegistryHive.CurrentUser, RegistryView.Registry32, normalized))
            {
                return true;
            }

            return IsUnderProgramFiles(normalized) && HasInnoUninstaller(normalized);
        }

        private static bool HasInnoUninstaller(string directory)
        {
            try
            {
                if (!Directory.Exists(directory)) return false;
                foreach (string file in Directory.EnumerateFiles(directory, "unins*.exe", SearchOption.TopDirectoryOnly))
                {
                    string name = Path.GetFileNameWithoutExtension(file);
                    if (name.Length == 8 && name.StartsWith("unins", StringComparison.OrdinalIgnoreCase) &&
                        char.IsDigit(name[5]) && char.IsDigit(name[6]) && char.IsDigit(name[7]))
                    {
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool MatchesUninstallLocation(RegistryHive root, RegistryView view, string baseDirectory)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(root, view);
                using var key = baseKey.OpenSubKey(UninstallKey);
                string? location = key?.GetValue("InstallLocation") as string;
                return !string.IsNullOrWhiteSpace(location) &&
                       string.Equals(Normalize(location), baseDirectory, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private static bool IsUnderProgramFiles(string directory) =>
            IsUnder(directory, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)) ||
            IsUnder(directory, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));

        private static bool IsUnder(string directory, string root)
        {
            if (string.IsNullOrWhiteSpace(root)) return false;
            string nr = Normalize(root);
            return directory.Equals(nr, StringComparison.OrdinalIgnoreCase) ||
                   directory.StartsWith(nr + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        private static string Normalize(string path) =>
            Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }
}
