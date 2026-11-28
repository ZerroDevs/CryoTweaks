using System;
using System.IO;
using System.Text.Json;
using CryoTweaks.Models;

namespace CryoTweaks.Services
{
    public sealed class SettingsService
    {
        private static readonly string SettingsFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "CryoTweaks");
        private static readonly string SettingsFile = Path.Combine(SettingsFolder, "settings.json");
        private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

        private static SettingsService? _instance;
        public static SettingsService Instance => _instance ??= new SettingsService();

        private readonly object _ioLock = new();
        public AppSettings Current { get; private set; }
        public event Action? SettingsChanged;

        public SettingsService()
        {
            Current = Load();
        }

        public AppSettings Load()
        {
            lock (_ioLock)
            {
                try
                {
                    if (File.Exists(SettingsFile))
                    {
                        string json = File.ReadAllText(SettingsFile);
                        var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                        if (loaded != null)
                        {
                            loaded.RemovedAppxHistory ??= new();
                            return loaded;
                        }
                    }
                }
                catch
                {
                }

                return new AppSettings();
            }
        }

        public void Save()
        {
            bool saved = false;
            lock (_ioLock)
            {
                try
                {
                    WriteAtomicJson(SettingsFile, Current);
                    saved = true;
                }
                catch
                {
                }
            }

            if (saved)
            {
                SettingsChanged?.Invoke();
            }
        }

        internal static void WriteAtomicJson<T>(string targetPath, T payload)
        {
            string? directory = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string json = JsonSerializer.Serialize(payload, WriteOptions);
            string tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllText(tempPath, json);
                File.Move(tempPath, targetPath, overwrite: true);
            }
            catch
            {
                try
                {
                    if (File.Exists(tempPath)) File.Delete(tempPath);
                }
                catch
                {
                }
                throw;
            }
        }

        public void Reset()
        {
            Current = new AppSettings();
            Save();
        }
    }
}
