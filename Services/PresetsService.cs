using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using CryoTweaks.Models;

namespace CryoTweaks.Services
{
    public sealed class PresetProfile
    {
        public string Id { get; init; } = string.Empty;
        public string NameEn { get; init; } = string.Empty;
        public string NameAr { get; init; } = string.Empty;
        public string SummaryEn { get; init; } = string.Empty;
        public string SummaryAr { get; init; } = string.Empty;
        public TweakSafetyTier Tier { get; init; }
        public string BadgeText { get; init; } = "Safe";
        public string[] TweakIds { get; init; } = Array.Empty<string>();
    }

    public sealed class PresetDiffItem
    {
        public string TweakId { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public TweakSafetyTier Tier { get; init; }
        public bool AlreadyApplied { get; init; }
        public string CurrentSummary { get; init; } = string.Empty;
        public string TargetSummary { get; init; } = string.Empty;
        public bool RebootRequired { get; init; }
        public string? Caveat { get; init; }
    }

    public sealed class PresetApplyResult
    {
        public bool Success { get; init; }
        public string PresetId { get; init; } = string.Empty;
        public string SnapshotId { get; init; } = string.Empty;
        public int AppliedCount { get; init; }
        public bool RebootRequired { get; init; }
        public string? RestorePointMessage { get; init; }
        public List<string> Errors { get; init; } = new();
    }

    /// <summary>
    /// 4 curated optimization presets + pre-apply Diff Builder + custom profile JSON export/import.
    /// </summary>
    public sealed class PresetsService
    {
        public static PresetsService Instance { get; } = new(TweakCatalogService.Instance, TweakExecutorService.Instance);

        private readonly TweakCatalogService _catalog;
        private readonly TweakExecutorService _executor;

        public IReadOnlyList<PresetProfile> BuiltInPresets { get; }

        public PresetsService(TweakCatalogService catalog, TweakExecutorService executor)
        {
            _catalog = catalog;
            _executor = executor;
            BuiltInPresets = new List<PresetProfile>
            {
                new()
                {
                    Id = "BalancedSafe",
                    NameEn = "Balanced Safe",
                    NameAr = "متوازن وآمن للجميع",
                    SummaryEn = "Disables telemetry bloat, Edge/Widgets background processes, GameDVR, Bing Start tracking, and shows file extensions cleanly.",
                    SummaryAr = "يعطّل التتبع، تشغيل Edge وWidgets بالخلفية، GameDVR، وبحث Bing مع إبقاء كافة المزايا الحيوية آمنة.",
                    Tier = TweakSafetyTier.Safe,
                    BadgeText = "SAFE",
                    TweakIds = new[]
                    {
                        "proc.disable_diagtrack_service",
                        "proc.disable_edge_background_boost",
                        "proc.disable_widgets_feeds",
                        "proc.disable_content_delivery_silent_apps",
                        "proc.disable_delivery_optimization_p2p",
                        "priv.disable_advertising_id",
                        "priv.disable_tailored_experiences",
                        "priv.disable_settings_suggestions",
                        "priv.disable_bing_search_start",
                        "perf.disable_gamedvr_capture",
                        "perf.enable_game_mode",
                        "shell.show_file_extensions",
                        "shell.explorer_open_this_pc",
                        "shell.disable_sticky_keys_prompt"
                    }
                },
                new()
                {
                    Id = "PrivacyShield",
                    NameEn = "Privacy Shield",
                    NameAr = "درع الخصوصية الكامل",
                    SummaryEn = "Comprehensive telemetry lockdown: DiagTrack, WerSvc, CEIP scheduled tasks, Activity History, Tailored Ads, Copilot, Online Speech, and Bing Search.",
                    SummaryAr = "إغلاق شامل للتتبع والخصوصية: DiagTrack، تقارير الأخطاء، مهام CEIP المجدولة، سجل النشاط، Copilot، الإملاء، وBing.",
                    Tier = TweakSafetyTier.Safe,
                    BadgeText = "PRIVACY",
                    TweakIds = new[]
                    {
                        "proc.disable_diagtrack_service",
                        "proc.disable_wer_service",
                        "proc.disable_telemetry_tasks",
                        "proc.disable_copilot_policy",
                        "proc.disable_edge_background_boost",
                        "proc.disable_widgets_feeds",
                        "proc.disable_content_delivery_silent_apps",
                        "proc.disable_delivery_optimization_p2p",
                        "priv.allow_telemetry_min",
                        "priv.disable_advertising_id",
                        "priv.disable_tailored_experiences",
                        "priv.disable_app_launch_tracking",
                        "priv.disable_settings_suggestions",
                        "priv.disable_activity_history",
                        "priv.disable_bing_search_start",
                        "priv.disable_clipboard_cloud_history",
                        "priv.disable_online_speech_inking",
                        "priv.disable_lockscreen_spotlight",
                        "priv.disable_remote_assistance"
                    }
                },
                new()
                {
                    Id = "ProGamingLatency",
                    NameEn = "Pro Gaming & Low Latency",
                    NameAr = "الألعاب وأقل زمن استجابة",
                    SummaryEn = "Maximizes frame pacing & input response: Game Mode, HAGS, Win32PrioritySeparation 0x26, PowerThrottling off, NetworkThrottling off, 1:1 Raw Mouse, GameDVR off.",
                    SummaryAr = "أعلى استجابة للإدخال والألعاب: وضع الألعاب، HAGS، أولوية المعالج 0x26، إيقاف تقييد الطاقة والشبكة، وماوس خطي 1:1.",
                    Tier = TweakSafetyTier.Moderate,
                    BadgeText = "GAMING",
                    TweakIds = new[]
                    {
                        "proc.svchost_split_threshold",
                        "proc.disable_diagtrack_service",
                        "proc.disable_edge_background_boost",
                        "proc.disable_widgets_feeds",
                        "proc.disable_background_uwp_apps",
                        "perf.disable_gamedvr_capture",
                        "perf.enable_game_mode",
                        "perf.enable_hags",
                        "perf.win32_priority_separation_gaming",
                        "perf.disable_power_throttling",
                        "perf.disable_network_throttling",
                        "perf.disable_mouse_acceleration",
                        "perf.menu_show_delay_fast",
                        "shell.disable_sticky_keys_prompt"
                    }
                },
                new()
                {
                    Id = "ExtremeLowProcess",
                    NameEn = "Extreme Low Process & Minimal Idle",
                    NameAr = "أقصى تقليل لعمليات الخلفية والنظام",
                    SummaryEn = "Drastically cuts Windows process & handle counts: Svchost consolidation, SysMain, WSearch, Xbox services, WerSvc, Maps/Fax/Demo, Edge/Widgets/Copilot, UWP background, and CEIP tasks.",
                    SummaryAr = "تقليل جذري لعدد العمليات والمقابض: دمج Svchost، تعطيل SysMain وWSearch وخدمات Xbox وWerSvc ومهام التتبع وEdge وCopilot.",
                    Tier = TweakSafetyTier.Advanced,
                    BadgeText = "LOW PROC",
                    TweakIds = new[]
                    {
                        "proc.svchost_split_threshold",
                        "proc.disable_diagtrack_service",
                        "proc.disable_sysmain",
                        "proc.disable_windows_search_indexing",
                        "proc.disable_wer_service",
                        "proc.disable_maps_retail_fax",
                        "proc.disable_xbox_services",
                        "proc.disable_edge_background_boost",
                        "proc.disable_widgets_feeds",
                        "proc.disable_copilot_policy",
                        "proc.disable_background_uwp_apps",
                        "proc.disable_telemetry_tasks",
                        "proc.disable_content_delivery_silent_apps",
                        "proc.disable_delivery_optimization_p2p",
                        "priv.allow_telemetry_min",
                        "perf.disable_gamedvr_capture",
                        "perf.disable_hiberboot_fast_startup",
                        "perf.disable_auto_restart_signon",
                        "shell.disable_transparency",
                        "shell.disable_window_animations"
                    }
                }
            };
        }

        public PresetProfile? FindPreset(string presetId) =>
            BuiltInPresets.FirstOrDefault(p => string.Equals(p.Id, presetId, StringComparison.OrdinalIgnoreCase));

        public List<PresetDiffItem> BuildDiffPreview(PresetProfile preset, IEnumerable<string>? selectedOverrideIds = null)
        {
            var ids = (selectedOverrideIds ?? preset.TweakIds).ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool ar = LocalizationService.IsArabic;
            var items = new List<PresetDiffItem>();

            foreach (string id in preset.TweakIds.Where(ids.Contains))
            {
                var def = _catalog.FindById(id);
                if (def == null) continue;
                var live = _executor.EvaluateState(def, probeTasks: false);
                items.Add(new PresetDiffItem
                {
                    TweakId = def.Id,
                    Title = ar ? def.TitleAr : def.TitleEn,
                    Tier = def.SafetyTier,
                    AlreadyApplied = live.IsApplied,
                    CurrentSummary = live.CurrentValueSummary,
                    TargetSummary = live.TargetValueSummary,
                    RebootRequired = def.RebootRequired,
                    Caveat = live.CaveatNotice
                });
            }

            return items;
        }

        public PresetApplyResult ApplyPreset(
            PresetProfile preset,
            IEnumerable<string>? approvedTweakIds = null,
            bool trySystemRestorePoint = false)
        {
            var targetIds = (approvedTweakIds ?? preset.TweakIds).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var tweaks = preset.TweakIds
                .Where(targetIds.Contains)
                .Select(_catalog.FindById)
                .Where(d => d != null)
                .Cast<TweakDefinition>()
                .ToList();

            string? rpMsg = null;
            if (trySystemRestorePoint)
            {
                SnapshotService.TryCreateSystemRestorePoint($"CryoTweaks Preset: {preset.Id}", out rpMsg);
            }

            var snapshot = _executor.CaptureForTweaks($"Preset Baseline: {preset.NameEn}", "Preset", tweaks, preset.Id);
            var errors = new List<string>();
            bool reboot = false;

            foreach (var tweak in tweaks)
            {
                reboot |= tweak.RebootRequired;
                errors.AddRange(_executor.ApplyMutationsWithoutSnapshot(tweak));
            }

            ActivityLogService.Instance.Log(
                "Preset",
                $"Applied preset '{preset.Id}' ({tweaks.Count} tweaks, snapshot '{snapshot.SnapshotId}').",
                errors.Count == 0 ? ActivitySeverity.Success : ActivitySeverity.Warning);

            return new PresetApplyResult
            {
                Success = errors.Count == 0,
                PresetId = preset.Id,
                SnapshotId = snapshot.SnapshotId,
                AppliedCount = tweaks.Count,
                RebootRequired = reboot,
                RestorePointMessage = rpMsg,
                Errors = errors
            };
        }

        public void ExportCustomProfile(string filePath, string profileName, IEnumerable<string> tweakIds)
        {
            var payload = new
            {
                SchemaVersion = 1,
                Name = profileName,
                ExportedUtc = DateTime.UtcNow,
                TweakIds = tweakIds.Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
            };
            File.WriteAllText(filePath, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        }

        public (string Name, string[] TweakIds) ImportCustomProfile(string filePath)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(filePath, Encoding.UTF8));
            string name = doc.RootElement.TryGetProperty("Name", out var n) ? n.GetString() ?? "Custom" : "Custom";
            var ids = new List<string>();
            if (doc.RootElement.TryGetProperty("TweakIds", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    string? s = item.GetString();
                    if (!string.IsNullOrWhiteSpace(s) && _catalog.FindById(s) != null)
                    {
                        ids.Add(s);
                    }
                }
            }
            return (name, ids.ToArray());
        }
    }
}
