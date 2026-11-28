using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace CryoTweaks.Services
{
    public enum ActivitySeverity
    {
        Info,
        Success,
        Warning,
        Error
    }

    public sealed class ActivityEvent
    {
        public string TimestampUtc { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public string Severity { get; set; } = "Info";
        public string? Details { get; set; }
    }

    /// <summary>
    /// JSONL event logger under %APPDATA%\CryoTweaks\activity-log.jsonl with bounded history.
    /// </summary>
    public sealed class ActivityLogService
    {
        public static ActivityLogService Instance { get; } = new();

        private const int MaxEvents = 100;
        private readonly object _lock = new();
        private readonly List<ActivityEvent> _events = new();
        private readonly string _logPath;

        private ActivityLogService()
        {
            string appData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "CryoTweaks");
            Directory.CreateDirectory(appData);
            _logPath = Path.Combine(appData, "activity-log.jsonl");
            LoadTail();
        }

        public event EventHandler<ActivityEvent>? EventLogged;

        public IReadOnlyList<ActivityEvent> GetRecentEvents()
        {
            lock (_lock)
            {
                return _events.ToArray();
            }
        }

        public void Log(string category, string message, ActivitySeverity severity = ActivitySeverity.Info, string? details = null)
        {
            if (string.IsNullOrWhiteSpace(message)) return;

            var entry = new ActivityEvent
            {
                TimestampUtc = DateTime.UtcNow.ToString("O"),
                Category = string.IsNullOrWhiteSpace(category) ? "System" : category.Trim(),
                Message = message.Trim(),
                Severity = severity.ToString(),
                Details = string.IsNullOrWhiteSpace(details) ? null : details.Trim()
            };

            lock (_lock)
            {
                var latest = _events.LastOrDefault();
                if (latest != null &&
                    string.Equals(latest.Category, entry.Category, StringComparison.Ordinal) &&
                    string.Equals(latest.Message, entry.Message, StringComparison.Ordinal) &&
                    string.Equals(latest.Severity, entry.Severity, StringComparison.Ordinal) &&
                    DateTime.TryParse(latest.TimestampUtc, out var prevTime) &&
                    (DateTime.UtcNow - prevTime.ToUniversalTime()).TotalMinutes < 3)
                {
                    return;
                }

                _events.Add(entry);
                if (_events.Count > MaxEvents)
                {
                    _events.RemoveRange(0, _events.Count - MaxEvents);
                }

                PersistLocked();
            }

            EventLogged?.Invoke(this, entry);
        }

        private void LoadTail()
        {
            try
            {
                if (!File.Exists(_logPath)) return;
                string[] lines = File.ReadAllLines(_logPath, Encoding.UTF8);
                int start = Math.Max(0, lines.Length - MaxEvents);
                for (int i = start; i < lines.Length; i++)
                {
                    if (string.IsNullOrWhiteSpace(lines[i])) continue;
                    var item = JsonSerializer.Deserialize<ActivityEvent>(lines[i]);
                    if (item != null) _events.Add(item);
                }
            }
            catch
            {
                // Ignore corrupt lines.
            }
        }

        private void PersistLocked()
        {
            try
            {
                string tmp = _logPath + ".tmp";
                var lines = _events.Select(e => JsonSerializer.Serialize(e));
                File.WriteAllLines(tmp, lines, new UTF8Encoding(false));
                File.Move(tmp, _logPath, overwrite: true);
            }
            catch
            {
                // Best-effort log persistence.
            }
        }
    }
}
