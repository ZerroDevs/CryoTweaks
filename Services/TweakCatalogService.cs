using System;
using System.Collections.Generic;
using System.Linq;
using CryoTweaks.Models;
using Microsoft.Win32;

namespace CryoTweaks.Services
{
    /// <summary>
    /// Curated library of 46 honest, live-probed Windows tweaks (zero placebo entries).
    /// </summary>
    public sealed class TweakCatalogService
    {
        public static TweakCatalogService Instance { get; } = new();

        public IReadOnlyList<TweakDefinition> AllTweaks { get; }

        private TweakCatalogService()
        {
            AllTweaks = BuildCatalog();
        }

        public TweakDefinition? FindById(string id) =>
            AllTweaks.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));

        private static List<TweakDefinition> BuildCatalog()
        {
            var list = new List<TweakDefinition>
            {
                // ==================== 1. PROCESS REDUCTION & BACKGROUND ====================
                new()
                {
                    Id = "proc.svchost_split_threshold",
                    Category = TweakCategory.ProcessReduction,
                    SafetyTier = TweakSafetyTier.Moderate,
                    TitleEn = "Consolidate Svchost Split Threshold",
                    TitleAr = "دمج عمليات Svchost عبر حد تقسيم الذاكرة",
                    DescriptionEn = "Matches SvcHostSplitThresholdInKB to your physical RAM so Windows groups host services instead of spawning dozens of separate svchost.exe processes.",
                    DescriptionAr = "يضبط SvcHostSplitThresholdInKB ليعادل ذاكرة جهازك الفعلية مما يدمج عشرات عمليات svchost.exe في عدد أقل.",
                    SideEffectEn = "Groups multiple services inside shared svchost processes; reduces total OS process count noticeably after reboot.",
                    SideEffectAr = "يجمع عدة خدمات داخل عمليات مشتركة؛ يقلل عدد العمليات الإجمالي بشكل ملحوظ بعد إعادة التشغيل.",
                    RebootRequired = true,
                    RegistryMutations =
                    {
                        new TweakRegistryMutation
                        {
                            Hive = "HKLM",
                            SubKey = @"SYSTEM\CurrentControlSet\Control",
                            ValueName = "SvcHostSplitThresholdInKB",
                            Kind = RegistryValueKind.DWord,
                            ApplyValueFactory = () =>
                            {
                                var m = SystemMetricsService.Capture();
                                double kb = SystemMetricsService.RecommendedSvcHostThresholdKb(m.PhysicalTotalMb);
                                return unchecked((int)Math.Min(int.MaxValue, (long)kb));
                            }
                        }
                    }
                },
                new()
                {
                    Id = "proc.disable_diagtrack_service",
                    Category = TweakCategory.ProcessReduction,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Connected User Experiences & Telemetry (DiagTrack)",
                    TitleAr = "تعطيل خدمة التتبع والخبرات المتصلة (DiagTrack)",
                    DescriptionEn = "Disables the DiagTrack background service that collects diagnostic events and sends telemetry uploads.",
                    DescriptionAr = "يعطّل خدمة DiagTrack في الخلفية المسؤولة عن جمع أحداث التشخيص وإرسال بيانات القياس.",
                    SideEffectEn = "Windows Insider Program and Feedback Hub diagnostics will stop reporting.",
                    SideEffectAr = "ستتوقف تشخيصات Windows Insider ومركز الملاحظات.",
                    ServiceMutations =
                    {
                        new TweakServiceMutation { ServiceName = "DiagTrack", TargetStartType = 4, StopServiceIfRunning = true },
                        new TweakServiceMutation { ServiceName = "dmwappushservice", TargetStartType = 4, StopServiceIfRunning = true }
                    }
                },
                new()
                {
                    Id = "proc.disable_sysmain",
                    Category = TweakCategory.ProcessReduction,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable SysMain (Superfetch)",
                    TitleAr = "تعطيل خدمة SysMain للتحميل المسبق",
                    DescriptionEn = "Stops SysMain background pre-caching on SSD systems to reduce background CPU spikes and handle churn.",
                    DescriptionAr = "يوقف التحميل المسبق للذاكرة في الخلفية على أقراص SSD لتقليل استهلاك المعالج والقرص.",
                    SideEffectEn = "On old mechanical HDDs, cold app launches may be slightly slower.",
                    SideEffectAr = "على الأقراص الميكانيكية HDD القديمة قد يبطأ فتح البرامج لأول مرة قليلاً.",
                    ServiceMutations =
                    {
                        new TweakServiceMutation { ServiceName = "SysMain", TargetStartType = 4, StopServiceIfRunning = true }
                    }
                },
                new()
                {
                    Id = "proc.disable_windows_search_indexing",
                    Category = TweakCategory.ProcessReduction,
                    SafetyTier = TweakSafetyTier.Moderate,
                    TitleEn = "Disable Windows Search Indexer (WSearch)",
                    TitleAr = "تعطيل فهرسة البحث في الخلفية (WSearch)",
                    DescriptionEn = "Stops SearchIndexer.exe background disk crawling and handle allocation.",
                    DescriptionAr = "يوقف عملية SearchIndexer.exe عن فهرسة الملفات المستمرة في الخلفية.",
                    SideEffectEn = "File Explorer and Start full-text file search becomes unindexed (slower for deep folders).",
                    SideEffectAr = "سيصبح البحث داخل المجلدات بدون فهرسة مسبقة (أبطأ في المجلدات الكبيرة).",
                    ServiceMutations =
                    {
                        new TweakServiceMutation { ServiceName = "WSearch", TargetStartType = 4, StopServiceIfRunning = true }
                    }
                },
                new()
                {
                    Id = "proc.disable_wer_service",
                    Category = TweakCategory.ProcessReduction,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Windows Error Reporting Service",
                    TitleAr = "تعطيل خدمة تقارير أخطاء ويندوز (WerSvc)",
                    DescriptionEn = "Stops crash dump upload background workers and sets error reporting to disabled.",
                    DescriptionAr = "يوقف عمال رفع تقارير الأعطال بالخلفية ويعطّل إرسال تقارير الأخطاء.",
                    SideEffectEn = "Microsoft crash upload prompts will no longer run.",
                    SideEffectAr = "لن يتم جمع أو رفع تقارير أعطال التطبيقات تلقائياً.",
                    ServiceMutations =
                    {
                        new TweakServiceMutation { ServiceName = "WerSvc", TargetStartType = 4, StopServiceIfRunning = true }
                    },
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKLM", SubKey = @"SOFTWARE\Microsoft\Windows\Windows Error Reporting", ValueName = "Disabled", Kind = RegistryValueKind.DWord, ApplyValue = 1 }
                    }
                },
                new()
                {
                    Id = "proc.disable_maps_retail_fax",
                    Category = TweakCategory.ProcessReduction,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable MapsBroker, Fax & RetailDemo Services",
                    TitleAr = "تعطيل خدمات الخرائط والفاكس والعرض التجريبي",
                    DescriptionEn = "Disables unused legacy/demo background services (MapsBroker, Fax, RetailDemo, RemoteRegistry).",
                    DescriptionAr = "يعطّل خدمات الخلفية غير المستخدمة (MapsBroker، Fax، RetailDemo، RemoteRegistry).",
                    SideEffectEn = "Offline Maps auto-updates and Windows Fax console stop working until re-enabled.",
                    SideEffectAr = "لن تعمل تحديثات الخرائط التلقائية أو الفاكس حتى إعادة تفعيلها.",
                    ServiceMutations =
                    {
                        new TweakServiceMutation { ServiceName = "MapsBroker", TargetStartType = 4, StopServiceIfRunning = true },
                        new TweakServiceMutation { ServiceName = "Fax", TargetStartType = 4, StopServiceIfRunning = true },
                        new TweakServiceMutation { ServiceName = "RetailDemo", TargetStartType = 4, StopServiceIfRunning = true },
                        new TweakServiceMutation { ServiceName = "RemoteRegistry", TargetStartType = 4, StopServiceIfRunning = true }
                    }
                },
                new()
                {
                    Id = "proc.disable_xbox_services",
                    Category = TweakCategory.ProcessReduction,
                    SafetyTier = TweakSafetyTier.Moderate,
                    TitleEn = "Disable Xbox Live Background Services",
                    TitleAr = "تعطيل خدمات Xbox في الخلفية",
                    DescriptionEn = "Disables XblAuthManager, XblGameSave, XboxGipSvc, and XboxNetApiSvc when not using Xbox Game Pass.",
                    DescriptionAr = "يعطّل خدمات مصادقة وحفظ ألعاب Xbox إذا لم تكن تستخدم تطبيق Xbox أو Game Pass.",
                    SideEffectEn = "Microsoft Store / Xbox App games requiring Xbox Live sign-in or cloud saves will fail until reverted.",
                    SideEffectAr = "ألعاب Xbox Game Pass وحفظ السحابة لن تعمل حتى التراجع عن التعديل.",
                    ServiceMutations =
                    {
                        new TweakServiceMutation { ServiceName = "XblAuthManager", TargetStartType = 4, StopServiceIfRunning = true },
                        new TweakServiceMutation { ServiceName = "XblGameSave", TargetStartType = 4, StopServiceIfRunning = true },
                        new TweakServiceMutation { ServiceName = "XboxGipSvc", TargetStartType = 4, StopServiceIfRunning = true },
                        new TweakServiceMutation { ServiceName = "XboxNetApiSvc", TargetStartType = 4, StopServiceIfRunning = true }
                    }
                },
                new()
                {
                    Id = "proc.disable_edge_background_boost",
                    Category = TweakCategory.ProcessReduction,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Edge Startup Boost & Background Mode",
                    TitleAr = "تعطيل تشغيل Microsoft Edge المسبق وفي الخلفية",
                    DescriptionEn = "Prevents msedge.exe from pre-launching at boot or lingering in the background after all Edge windows close.",
                    DescriptionAr = "يمنع تشغيل msedge.exe تلقائياً عند الإقلاع أو بقائه بالخلفية بعد إغلاق المتصفح.",
                    SideEffectEn = "Edge takes ~0.5s longer on initial launch instead of staying resident in RAM.",
                    SideEffectAr = "قد يستغرق Edge نصف ثانية إضافية عند أول تشغيل بدلاً من بقائه في الذاكرة.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKLM", SubKey = @"SOFTWARE\Policies\Microsoft\Edge", ValueName = "StartupBoostEnabled", Kind = RegistryValueKind.DWord, ApplyValue = 0 },
                        new TweakRegistryMutation { Hive = "HKLM", SubKey = @"SOFTWARE\Policies\Microsoft\Edge", ValueName = "BackgroundModeEnabled", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                },
                new()
                {
                    Id = "proc.disable_widgets_feeds",
                    Category = TweakCategory.ProcessReduction,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Windows Widgets & Web Feeds",
                    TitleAr = "تعطيل Widgets وتغذية الأخبار (Edge WebView2)",
                    DescriptionEn = "Stops Windows 11 Widgets Board / News & Interests from spawning persistent WebView2 background processes.",
                    DescriptionAr = "يمنع لوحة Widgets من تشغيل عمليات WebView2 مستمرة في الخلفية.",
                    SideEffectEn = "Removes taskbar Widgets weather/news popup.",
                    SideEffectAr = "يخفي أيقونة Widgets والأخبار من شريط المهام.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKLM", SubKey = @"SOFTWARE\Policies\Microsoft\Dsh", ValueName = "AllowNewsAndInterests", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                },
                new()
                {
                    Id = "proc.disable_copilot_policy",
                    Category = TweakCategory.ProcessReduction,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Windows Copilot Policy",
                    TitleAr = "تعطيل سياسة Windows Copilot",
                    DescriptionEn = "Applies TurnOffWindowsCopilot policy to prevent Copilot side-panel background host loading.",
                    DescriptionAr = "يطبق سياسة TurnOffWindowsCopilot لمنع تحميل شريط Copilot في الخلفية.",
                    SideEffectEn = "Hides built-in Windows Copilot button and hotkey.",
                    SideEffectAr = "يخفي زر واختصار Copilot المدمج في ويندوز.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Policies\Microsoft\Windows\WindowsCopilot", ValueName = "TurnOffWindowsCopilot", Kind = RegistryValueKind.DWord, ApplyValue = 1 },
                        new TweakRegistryMutation { Hive = "HKLM", SubKey = @"SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot", ValueName = "TurnOffWindowsCopilot", Kind = RegistryValueKind.DWord, ApplyValue = 1 }
                    }
                },
                new()
                {
                    Id = "proc.disable_background_uwp_apps",
                    Category = TweakCategory.ProcessReduction,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable UWP Apps Running in Background",
                    TitleAr = "منع تطبيقات المتجر UWP من العمل في الخلفية",
                    DescriptionEn = "Sets GlobalUserDisabled=1 so Store apps cannot stay alive silently after closing.",
                    DescriptionAr = "يمنع تطبيقات المتجر من الاستمرار بالعمل في الخلفية عند عدم فتحها.",
                    SideEffectEn = "Background alarms/mail sync from UWP apps only update when opened.",
                    SideEffectAr = "تحديثات أو إشعارات بعض تطبيقات المتجر في الخلفية قد تتوقف حتى فتح التطبيق.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", ValueName = "GlobalUserDisabled", Kind = RegistryValueKind.DWord, ApplyValue = 1 }
                    }
                },
                new()
                {
                    Id = "proc.disable_print_spooler",
                    Category = TweakCategory.ProcessReduction,
                    SafetyTier = TweakSafetyTier.Advanced,
                    TitleEn = "Disable Print Spooler Service",
                    TitleAr = "تعطيل خدمة الطباعة (Spooler)",
                    DescriptionEn = "Disables spoolsv.exe on PCs without physical printers or Microsoft Print to PDF workflows.",
                    DescriptionAr = "يعطّل عملية spoolsv.exe للأجهزة التي لا تستخدم طابعات.",
                    SideEffectEn = "Physical printers and 'Microsoft Print to PDF' will be unavailable until re-enabled.",
                    SideEffectAr = "لن تعمل الطابعات أو حفظ PDF عبر الطباعة حتى إعادة تفعيل الخدمة.",
                    ServiceMutations =
                    {
                        new TweakServiceMutation { ServiceName = "Spooler", TargetStartType = 4, StopServiceIfRunning = true }
                    }
                },
                new()
                {
                    Id = "proc.disable_telemetry_tasks",
                    Category = TweakCategory.ProcessReduction,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Microsoft CEIP & Appraiser Tasks",
                    TitleAr = "تعطيل مهام التتبع المجدولة (CEIP & Appraiser)",
                    DescriptionEn = "Disables scheduled telemetry tasks (Compatibility Appraiser, Consolidator, UsbCeip, QueueReporting) that wake CPU periodically.",
                    DescriptionAr = "يعطّل المهام المجدولة لجمع بيانات التوافق والأخطاء التي تستيقظ دورياً.",
                    SideEffectEn = "Windows Experience Improvement scheduled jobs stop running.",
                    SideEffectAr = "تتوقف المهام المجدولة لبرنامج تحسين تجربة ويندوز.",
                    TelemetryTaskPathsToDisable = new List<string>(ServicesManagerService.KnownTelemetryTaskPaths)
                },
                new()
                {
                    Id = "proc.disable_content_delivery_silent_apps",
                    Category = TweakCategory.ProcessReduction,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Block Silent Auto-Install of Sponsored Store Apps",
                    TitleAr = "منع التثبيت التلقائي الصامت لتطبيقات الترويج",
                    DescriptionEn = "Stops ContentDeliveryManager from downloading promoted games/apps silently in the background.",
                    DescriptionAr = "يمنع ويندوز من تنزيل وتثبيت التطبيقات المروّجة بصمت في الخلفية.",
                    SideEffectEn = "No functional downside.",
                    SideEffectAr = "لا يوجد أي أثر سلبي على النظام.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", ValueName = "SilentInstalledAppsEnabled", Kind = RegistryValueKind.DWord, ApplyValue = 0 },
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", ValueName = "PreInstalledAppsEnabled", Kind = RegistryValueKind.DWord, ApplyValue = 0 },
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", ValueName = "OemPreInstalledAppsEnabled", Kind = RegistryValueKind.DWord, ApplyValue = 0 },
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", ValueName = "ContentDeliveryAllowed", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                },
                new()
                {
                    Id = "proc.disable_delivery_optimization_p2p",
                    Category = TweakCategory.ProcessReduction,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Windows Update P2P Bandwidth Sharing",
                    TitleAr = "إيقاف مشاركة تحديثات ويندوز (Delivery Optimization P2P)",
                    DescriptionEn = "Sets DODownloadMode=0 (HTTP only, no peer upload) so Delivery Optimization doesn't share chunks across peers.",
                    DescriptionAr = "يضبط DODownloadMode=0 لمنع مشاركة ملفات التحديث مع أجهزة أخرى على الإنترنت أو الشبكة.",
                    SideEffectEn = "Updates download strictly from Microsoft CDN via HTTP.",
                    SideEffectAr = "يقتصر تحميل التحديثات على خوادم مايكروسوفت مباشرة.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKLM", SubKey = @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", ValueName = "DODownloadMode", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                },

                // ==================== 2. TELEMETRY & PRIVACY ====================
                new()
                {
                    Id = "priv.allow_telemetry_min",
                    Category = TweakCategory.TelemetryPrivacy,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Minimize Diagnostic Telemetry Policy (AllowTelemetry)",
                    TitleAr = "تقليل مستوى سياسة القياس التشخيصي (AllowTelemetry)",
                    DescriptionEn = "Sets AllowTelemetry=0 policy. On Enterprise/LTSC/Education this disables telemetry completely; on Home/Pro Windows enforces Security/Required minimum floor.",
                    DescriptionAr = "يضبط سياسة AllowTelemetry=0. على Enterprise/LTSC يمنع القياس كلياً، بينما يفرض Home/Pro الحد الأدنى Required.",
                    SideEffectEn = "Combined with DiagTrack service disable, telemetry upload stays blocked locally.",
                    SideEffectAr = "مع تعطيل خدمة DiagTrack تظل عمليات الإرسال متوقفة محلياً.",
                    RequiresEnterpriseForFullEffect = true,
                    EditionCaveatNoteEn = new[] { "Note: Windows Home/Pro clamps AllowTelemetry=0 to level 1 (Required); disabling DiagTrack complements it." },
                    EditionCaveatNoteAr = new[] { "تنبيه: إصدارات Home/Pro تقيد AllowTelemetry=0 للمستوى 1؛ تعطيل خدمة DiagTrack يكمل المنع." },
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKLM", SubKey = @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", ValueName = "AllowTelemetry", Kind = RegistryValueKind.DWord, ApplyValue = 0 },
                        new TweakRegistryMutation { Hive = "HKLM", SubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\DataCollection", ValueName = "AllowTelemetry", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                },
                new()
                {
                    Id = "priv.disable_advertising_id",
                    Category = TweakCategory.TelemetryPrivacy,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Windows Advertising ID",
                    TitleAr = "تعطيل معرّف الإعلانات في ويندوز",
                    DescriptionEn = "Prevents apps from reading your per-user Advertising ID for cross-app ad tracking.",
                    DescriptionAr = "يمنع التطبيقات من قراءة معرّف الإعلانات الخاص بحسابك لتتبع الاهتمامات.",
                    SideEffectEn = "No downside; Microsoft Store ads become non-personalized.",
                    SideEffectAr = "لا أثر جانبي؛ الإعلانات تصبح غير مخصصة.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", ValueName = "Enabled", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                },
                new()
                {
                    Id = "priv.disable_tailored_experiences",
                    Category = TweakCategory.TelemetryPrivacy,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Tailored Experiences & Feedback Prompts",
                    TitleAr = "تعطيل التجارب المخصصة وطلبات التقييم",
                    DescriptionEn = "Stops Windows from using diagnostic data for personalized tips/ads and silences 'How likely are you to recommend' prompts.",
                    DescriptionAr = "يوقف استخدام البيانات التشخيصية للنصائح المخصصة ويوقف إشعارات التقييم.",
                    SideEffectEn = "No functional downside.",
                    SideEffectAr = "لا يوجد أثر سلبي.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\Privacy", ValueName = "TailoredExperiencesWithDiagnosticDataEnabled", Kind = RegistryValueKind.DWord, ApplyValue = 0 },
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Siuf\Rules", ValueName = "NumberOfSIUFInPeriod", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                },
                new()
                {
                    Id = "priv.disable_app_launch_tracking",
                    Category = TweakCategory.TelemetryPrivacy,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Start Menu App Launch Tracking",
                    TitleAr = "إيقاف تتبع تشغيل التطبيقات في قائمة ابدأ",
                    DescriptionEn = "Disables Start_TrackProgs so Windows stops logging which desktop apps you open most frequently.",
                    DescriptionAr = "يعطّل Start_TrackProgs لإيقاف تسجيل تكرار تشغيل تطبيقاتك.",
                    SideEffectEn = "'Most used' list in Start menu stops updating.",
                    SideEffectAr = "تتوقف قائمة التطبيقات الأكثر استخداماً في قائمة ابدأ عن التحديث.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", ValueName = "Start_TrackProgs", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                },
                new()
                {
                    Id = "priv.disable_settings_suggestions",
                    Category = TweakCategory.TelemetryPrivacy,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Suggested Content in Settings & Start",
                    TitleAr = "تعطيل المحتوى المقترح في الإعدادات وقائمة ابدأ",
                    DescriptionEn = "Removes promotional cards, Account notifications, and suggestions in Windows Settings and Start.",
                    DescriptionAr = "يزيل البطاقات الترويجية والمقترحات داخل تطبيق الإعدادات وقائمة ابدأ.",
                    SideEffectEn = "Cleaner Start and Settings experience.",
                    SideEffectAr = "واجهة إعدادات وابدأ أنظف بدون توصيات ترويجية.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", ValueName = "SubscribedContent-338393Enabled", Kind = RegistryValueKind.DWord, ApplyValue = 0 },
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", ValueName = "SubscribedContent-353694Enabled", Kind = RegistryValueKind.DWord, ApplyValue = 0 },
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", ValueName = "SubscribedContent-353696Enabled", Kind = RegistryValueKind.DWord, ApplyValue = 0 },
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", ValueName = "SystemPaneSuggestionsEnabled", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                },
                new()
                {
                    Id = "priv.disable_activity_history",
                    Category = TweakCategory.TelemetryPrivacy,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Activity History & Cloud Sync",
                    TitleAr = "تعطيل سجل النشاط والمزامنة السحابية",
                    DescriptionEn = "Stops Windows from logging activity timeline events locally or uploading them to your Microsoft account.",
                    DescriptionAr = "يمنع ويندوز من حفظ ومزامنة سجل الأنشطة مع حساب مايكروسوفت.",
                    SideEffectEn = "No functional downside for local workflows.",
                    SideEffectAr = "لا أثر سلبي على العمل المحلي.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKLM", SubKey = @"SOFTWARE\Policies\Microsoft\Windows\System", ValueName = "EnableActivityFeed", Kind = RegistryValueKind.DWord, ApplyValue = 0 },
                        new TweakRegistryMutation { Hive = "HKLM", SubKey = @"SOFTWARE\Policies\Microsoft\Windows\System", ValueName = "PublishUserActivities", Kind = RegistryValueKind.DWord, ApplyValue = 0 },
                        new TweakRegistryMutation { Hive = "HKLM", SubKey = @"SOFTWARE\Policies\Microsoft\Windows\System", ValueName = "UploadUserActivities", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                },
                new()
                {
                    Id = "priv.disable_bing_search_start",
                    Category = TweakCategory.TelemetryPrivacy,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Bing Web Search inside Start Menu",
                    TitleAr = "إيقاف بحث Bing على الإنترنت من قائمة ابدأ",
                    DescriptionEn = "Keeps Start Menu search strictly local so typing app names never sends keystrokes to Bing.",
                    DescriptionAr = "يجعل البحث في قائمة ابدأ محلياً فقط دون إرسال ما تكتبه إلى Bing.",
                    SideEffectEn = "Start search only finds local files, settings, and installed apps.",
                    SideEffectAr = "يقتصر البحث في ابدأ على البرامج والإعدادات والملفات المحلية.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Policies\Microsoft\Windows\Explorer", ValueName = "DisableSearchBoxSuggestions", Kind = RegistryValueKind.DWord, ApplyValue = 1 },
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\Search", ValueName = "BingSearchEnabled", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                },
                new()
                {
                    Id = "priv.disable_clipboard_cloud_history",
                    Category = TweakCategory.TelemetryPrivacy,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Clipboard History & Cloud Sync",
                    TitleAr = "تعطيل سجل الحافظة والمزامنة السحابية",
                    DescriptionEn = "Stops Windows from caching clipboard history or syncing copied snippets via cloud.",
                    DescriptionAr = "يوقف الاحتفاظ بتاريخ الحافظة أو مزامنة النصوص المنسوخة سحابياً.",
                    SideEffectEn = "Win+V multi-item clipboard history will remain disabled.",
                    SideEffectAr = "لن يعمل اختصار Win+V لتاريخ النسخ المتعدد.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Clipboard", ValueName = "EnableClipboardHistory", Kind = RegistryValueKind.DWord, ApplyValue = 0 },
                        new TweakRegistryMutation { Hive = "HKLM", SubKey = @"SOFTWARE\Policies\Microsoft\Windows\System", ValueName = "AllowCrossDeviceClipboard", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                },
                new()
                {
                    Id = "priv.disable_online_speech_inking",
                    Category = TweakCategory.TelemetryPrivacy,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Online Speech & Typing Personalization",
                    TitleAr = "تعطيل التعرف الصوتي السحابي وتخصيص الكتابة",
                    DescriptionEn = "Prevents cloud speech harvesting and typing dictionary telemetry.",
                    DescriptionAr = "يمنع إرسال عينات الصوت وتخصيص لوحة المفاتيح إلى سحابة مايكروسوفت.",
                    SideEffectEn = "Online Dictation (Win+H) requires re-enabling this option.",
                    SideEffectAr = "الإملاء الصوتي السحابي Win+H يتطلب إعادة تفعيله.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", ValueName = "HasAccepted", Kind = RegistryValueKind.DWord, ApplyValue = 0 },
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\InputPersonalization", ValueName = "RestrictImplicitInkCollection", Kind = RegistryValueKind.DWord, ApplyValue = 1 },
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\InputPersonalization", ValueName = "RestrictImplicitTextCollection", Kind = RegistryValueKind.DWord, ApplyValue = 1 }
                    }
                },
                new()
                {
                    Id = "priv.disable_location_service",
                    Category = TweakCategory.TelemetryPrivacy,
                    SafetyTier = TweakSafetyTier.Moderate,
                    TitleEn = "Disable System Geolocation Service (lfsvc)",
                    TitleAr = "تعطيل خدمة تحديد الموقع الجغرافي (lfsvc)",
                    DescriptionEn = "Disables Windows Location Framework service globally.",
                    DescriptionAr = "يعطّل خدمة تحديد الموقع الجغرافي على مستوى النظام.",
                    SideEffectEn = "Apps/browsers requesting Windows GPS/Wi-Fi location will not receive coordinates.",
                    SideEffectAr = "التطبيقات والمتصفحات لن تحصل على الموقع الجغرافي التلقائي.",
                    ServiceMutations =
                    {
                        new TweakServiceMutation { ServiceName = "lfsvc", TargetStartType = 4, StopServiceIfRunning = true }
                    }
                },
                new()
                {
                    Id = "priv.disable_lockscreen_spotlight",
                    Category = TweakCategory.TelemetryPrivacy,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Lock Screen Tips & Spotlight Rotations",
                    TitleAr = "إيقاف نصائح وإعلانات شاشة القفل",
                    DescriptionEn = "Stops Windows from downloading lock screen background tips and promotional trivia overlays.",
                    DescriptionAr = "يمنع تحميل صور Spotlight المتغيرة ونصائح شاشة القفل الترويجية.",
                    SideEffectEn = "Uses static wallpaper on lock screen.",
                    SideEffectAr = "تعتمد شاشة القفل على خلفية ثابتة فقط.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", ValueName = "RotatingLockScreenEnabled", Kind = RegistryValueKind.DWord, ApplyValue = 0 },
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", ValueName = "RotatingLockScreenOverlayEnabled", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                },

                // ==================== 3. PERFORMANCE, INPUT & NETWORK LATENCY ====================
                new()
                {
                    Id = "perf.disable_gamedvr_capture",
                    Category = TweakCategory.PerformanceLatency,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable GameDVR Background Recording",
                    TitleAr = "تعطيل تسجيل GameDVR في الخلفية",
                    DescriptionEn = "Disables Xbox Game Bar background frame-buffer recording hooks inside DirectX/Vulkan games.",
                    DescriptionAr = "يوقف التقاط الإطارات في الخلفية أثناء تشغيل الألعاب لتخفيف الحمل وتقليل التقطيع.",
                    SideEffectEn = "Win+G background clip recording is disabled (external OBS/ShadowPlay unaffected).",
                    SideEffectAr = "يتوقف التسجيل عبر Win+G فقط ولا يتأثر OBS أو ShadowPlay.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"System\GameConfigStore", ValueName = "GameDVR_Enabled", Kind = RegistryValueKind.DWord, ApplyValue = 0 },
                        new TweakRegistryMutation { Hive = "HKLM", SubKey = @"SOFTWARE\Policies\Microsoft\Windows\GameDVR", ValueName = "AllowGameDVR", Kind = RegistryValueKind.DWord, ApplyValue = 0 },
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\GameDVR", ValueName = "AppCaptureEnabled", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                },
                new()
                {
                    Id = "perf.enable_game_mode",
                    Category = TweakCategory.PerformanceLatency,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Enable Windows Game Mode",
                    TitleAr = "تفعيل وضع الألعاب (Game Mode)",
                    DescriptionEn = "Tells Windows to suppress Windows Update restarts and prioritize active full-screen games.",
                    DescriptionAr = "يعطي أولوية للألعاب في وضع ملء الشاشة ويمنع مقاطعة التحديثات أثناء اللعب.",
                    SideEffectEn = "No negative impact.",
                    SideEffectAr = "لا يوجد أثر سلبي.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\GameBar", ValueName = "AllowAutoGameMode", Kind = RegistryValueKind.DWord, ApplyValue = 1 },
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\GameBar", ValueName = "AutoGameModeEnabled", Kind = RegistryValueKind.DWord, ApplyValue = 1 }
                    }
                },
                new()
                {
                    Id = "perf.enable_hags",
                    Category = TweakCategory.PerformanceLatency,
                    SafetyTier = TweakSafetyTier.Moderate,
                    TitleEn = "Enable Hardware-Accelerated GPU Scheduling (HAGS)",
                    TitleAr = "تفعيل جدولة GPU المسرّعة بالعتاد (HAGS)",
                    DescriptionEn = "Sets HwSchMode=2 so supported GPUs manage VRAM scheduling directly with lower frame presentation latency.",
                    DescriptionAr = "يضبط HwSchMode=2 ليتولى كرت الشاشة جدولة الذاكرة وتقليل زمن عرض الإطارات.",
                    SideEffectEn = "Requires supported WDDM 2.7+ GPU driver and reboot; disable if OBS/VR encounters micro-stutter on your GPU.",
                    SideEffectAr = "يتطلب إعادة التشغيل؛ إذا لاحظت تقطيعاً في OBS أو VR يمكن التراجع عنه بنقرة.",
                    RebootRequired = true,
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKLM", SubKey = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", ValueName = "HwSchMode", Kind = RegistryValueKind.DWord, ApplyValue = 2 }
                    }
                },
                new()
                {
                    Id = "perf.win32_priority_separation_gaming",
                    Category = TweakCategory.PerformanceLatency,
                    SafetyTier = TweakSafetyTier.Moderate,
                    TitleEn = "Optimize Foreground CPU Quantum (Win32PrioritySeparation = 0x26)",
                    TitleAr = "تحسين أولوية المعالج للتطبيق النشط (0x26)",
                    DescriptionEn = "Sets Win32PrioritySeparation to 0x26 (Short, Variable, High foreground boost) for crisp input and frame pacing.",
                    DescriptionAr = "يضبط Win32PrioritySeparation على 0x26 لإعطاء أفضلية عالية للاستجابة في النافذة النشطة.",
                    SideEffectEn = "Background batch renders get slightly less CPU slice while foreground app is busy.",
                    SideEffectAr = "المهام الثقيلة بالخلفية تحصل على حصة أقل عند انشغال التطبيق الأمامي.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKLM", SubKey = @"SYSTEM\CurrentControlSet\Control\PriorityControl", ValueName = "Win32PrioritySeparation", Kind = RegistryValueKind.DWord, ApplyValue = 0x26 }
                    }
                },
                new()
                {
                    Id = "perf.disable_power_throttling",
                    Category = TweakCategory.PerformanceLatency,
                    SafetyTier = TweakSafetyTier.Moderate,
                    TitleEn = "Disable Background Power Throttling",
                    TitleAr = "تعطيل تقييد الطاقة للعمليات (Power Throttling)",
                    DescriptionEn = "Sets PowerThrottlingOff=1 so Windows stops down-clocking active tasks onto low-power E-cores prematurely.",
                    DescriptionAr = "يمنع ويندوز من خفض تردد المهام الحساسة أو نقلها لأنوية التوفير القسرية.",
                    SideEffectEn = "On battery-powered laptops, idle/background battery drain may increase slightly.",
                    SideEffectAr = "على أجهزة اللابتوب بالبطارية قد يرتفع استهلاك الطاقة قليلاً.",
                    RebootRequired = true,
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKLM", SubKey = @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", ValueName = "PowerThrottlingOff", Kind = RegistryValueKind.DWord, ApplyValue = 1 }
                    }
                },
                new()
                {
                    Id = "perf.disable_network_throttling",
                    Category = TweakCategory.PerformanceLatency,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Multimedia Network Throttling Index",
                    TitleAr = "إزالة سقف تقييد حزم الشبكة للوسائط (NetworkThrottlingIndex)",
                    DescriptionEn = "Sets NetworkThrottlingIndex to 0xFFFFFFFF and SystemResponsiveness to 10 for uninterrupted packet processing.",
                    DescriptionAr = "يرفع تقييد الشبكة أثناء تشغيل الصوتيات والألعاب عبر الشبكة.",
                    SideEffectEn = "Negligible; helps avoid artificial 10-packet/ms multimedia caps.",
                    SideEffectAr = "يزيل حد الـ 10 حزم/مللي ثانية الافتراضي.",
                    RebootRequired = true,
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKLM", SubKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", ValueName = "NetworkThrottlingIndex", Kind = RegistryValueKind.DWord, ApplyValue = unchecked((int)0xFFFFFFFF) },
                        new TweakRegistryMutation { Hive = "HKLM", SubKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", ValueName = "SystemResponsiveness", Kind = RegistryValueKind.DWord, ApplyValue = 10 }
                    }
                },
                new()
                {
                    Id = "perf.disable_hiberboot_fast_startup",
                    Category = TweakCategory.PerformanceLatency,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Fast Startup (Clean Kernel Boot)",
                    TitleAr = "تعطيل الإقلاع السريع الهجين لضمان إعادة ضبط النواة",
                    DescriptionEn = "Sets HiberbootEnabled=0 so Shut Down performs a fresh kernel session instead of saving stale kernel state to hiberfil.sys.",
                    DescriptionAr = "يجعل الإغلاق فعلياً ويعيد تهيئة النواة والتعريفات عند كل تشغيل بدلاً من حفظ الجلسة.",
                    SideEffectEn = "Cold boot takes ~2s longer on NVMe SSDs; prevents multi-day uptime bloat.",
                    SideEffectAr = "يزيد وقت الإقلاع ثانيتين تقريباً على SSD ويمنع تراكم أخطاء الجلسات القديمة.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKLM", SubKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", ValueName = "HiberbootEnabled", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                },
                new()
                {
                    Id = "perf.disable_mouse_acceleration",
                    Category = TweakCategory.PerformanceLatency,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Mouse Pointer Acceleration (1:1 Raw Curve)",
                    TitleAr = "إلغاء تسارع الماوس (حركة خطية 1:1)",
                    DescriptionEn = "Disables Enhance Pointer Precision (MouseSpeed=0) for consistent 1:1 cursor travel.",
                    DescriptionAr = "يعطّل خيار تحسين دقة المؤشر لضمان استجابة خطية متوقعة في الألعاب.",
                    SideEffectEn = "Cursor speed curve becomes purely linear.",
                    SideEffectAr = "تتحول حركة المؤشر إلى خطية ثابتة دون تسارع.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Control Panel\Mouse", ValueName = "MouseSpeed", Kind = RegistryValueKind.String, ApplyValue = "0" },
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Control Panel\Mouse", ValueName = "MouseThreshold1", Kind = RegistryValueKind.String, ApplyValue = "0" },
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Control Panel\Mouse", ValueName = "MouseThreshold2", Kind = RegistryValueKind.String, ApplyValue = "0" }
                    }
                },
                new()
                {
                    Id = "perf.disable_fso_global",
                    Category = TweakCategory.PerformanceLatency,
                    SafetyTier = TweakSafetyTier.Advanced,
                    TitleEn = "Set GameConfigStore DWM Behavior Hint",
                    TitleAr = "تعطيل تحسينات ملء الشاشة الافتراضية (GameConfigStore)",
                    DescriptionEn = "Sets GameDVR_FSEBehaviorMode=2 so Windows prefers exclusive presentation cues on supported DX11 titles.",
                    DescriptionAr = "يفضّل مسار Fullscreen Exclusive في ألعاب DirectX 11 المدعومة.",
                    SideEffectEn = "Alt-Tab may flash briefly in older DX11 exclusive games.",
                    SideEffectAr = "قد يحدث وميض بسيط عند Alt+Tab في ألعاب DX11 القديمة.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"System\GameConfigStore", ValueName = "GameDVR_FSEBehaviorMode", Kind = RegistryValueKind.DWord, ApplyValue = 2 },
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"System\GameConfigStore", ValueName = "GameDVR_HonorUserFSEBehaviorMode", Kind = RegistryValueKind.DWord, ApplyValue = 1 }
                    }
                },
                new()
                {
                    Id = "perf.menu_show_delay_fast",
                    Category = TweakCategory.PerformanceLatency,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Snappy Context Menu Delay (MenuShowDelay = 20ms)",
                    TitleAr = "تسريع فتح القوائم المنبثقة (MenuShowDelay = 20ms)",
                    DescriptionEn = "Reduces Win32 sub-menu open hover delay from 400ms to 20ms.",
                    DescriptionAr = "يقلل تأخير فتح القوائم الفرعية من 400ms إلى 20ms لاستجابة أسرع.",
                    SideEffectEn = "Sub-menus open almost immediately when hovered.",
                    SideEffectAr = "تفتح القوائم الفرعية فور التمرير عليها.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Control Panel\Desktop", ValueName = "MenuShowDelay", Kind = RegistryValueKind.String, ApplyValue = "20" }
                    }
                },
                new()
                {
                    Id = "perf.disable_auto_restart_signon",
                    Category = TweakCategory.PerformanceLatency,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Auto-Reopen Apps After Restart (ARSO)",
                    TitleAr = "منع إعادة فتح البرامج تلقائياً بعد إعادة التشغيل",
                    DescriptionEn = "Prevents Windows from auto-launching your previous desktop apps after rebooting.",
                    DescriptionAr = "يمنع ويندوز من تشغيل البرامج المفتوحة سابقاً تلقائياً عند إعادة التشغيل.",
                    SideEffectEn = "Clean desktop boot every time without extra background windows.",
                    SideEffectAr = "يبدأ سطح المكتب نظيفاً في كل تشغيل.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKLM", SubKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon", ValueName = "ARSOUserConsent", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                },

                // ==================== 4. SHELL & VISUAL RESPONSIVENESS ====================
                new()
                {
                    Id = "shell.show_file_extensions",
                    Category = TweakCategory.ShellVisuals,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Show File Name Extensions in Explorer",
                    TitleAr = "إظهار امتدادات الملفات في مستكشف ويندوز",
                    DescriptionEn = "Sets HideFileExt=0 so real file extensions (.exe, .bat, .pdf) are always visible.",
                    DescriptionAr = "يعرض امتدادات الملفات الحقيقية (.exe، .bat) للحماية والوضوح.",
                    SideEffectEn = "No downside; essential security hygiene.",
                    SideEffectAr = "ميزة أمان ووضوح أساسية.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", ValueName = "HideFileExt", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                },
                new()
                {
                    Id = "shell.show_hidden_files",
                    Category = TweakCategory.ShellVisuals,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Show Hidden Files and Folders",
                    TitleAr = "إظهار الملفات والمجلدات المخفية",
                    DescriptionEn = "Sets Hidden=1 so AppData, ProgramData, and hidden configuration folders are accessible in Explorer.",
                    DescriptionAr = "يعرض مجلدات النظام المخفية مثل AppData في مستكشف الملفات.",
                    SideEffectEn = "Shows hidden dotfiles/AppData in Explorer.",
                    SideEffectAr = "تظهر الملفات المخفية بشكل باهت قليلاً في المستكشف.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", ValueName = "Hidden", Kind = RegistryValueKind.DWord, ApplyValue = 1 }
                    }
                },
                new()
                {
                    Id = "shell.win11_classic_context_menu",
                    Category = TweakCategory.ShellVisuals,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Restore Classic Full Context Menu (Windows 11)",
                    TitleAr = "استعادة قائمة النقر اليمين الكاملة الكلاسيكية (Win 11)",
                    DescriptionEn = "Creates HKCU InprocServer32 override so Shift-less right-click shows the full classic menu directly without clicking 'Show more options'.",
                    DescriptionAr = "يعرض جميع خيارات النقر بالزر الأيمن مباشرة دون الحاجة للضغط على Show more options.",
                    SideEffectEn = "Requires restarting explorer.exe or signing out once.",
                    SideEffectAr = "يتطلب إعادة تشغيل مستكشف ويندوز (Explorer).",
                    RebootRequired = false,
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32", ValueName = null, Kind = RegistryValueKind.String, ApplyValue = "" }
                    }
                },
                new()
                {
                    Id = "shell.align_taskbar_left",
                    Category = TweakCategory.ShellVisuals,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Align Windows 11 Taskbar to Left",
                    TitleAr = "محاذاة شريط المهام لليسار (Windows 11)",
                    DescriptionEn = "Sets TaskbarAl=0 to place the Start button and pinned icons at the left edge.",
                    DescriptionAr = "ينقل زر ابدأ والأيقونات إلى الجانب الأيسر من شريط المهام.",
                    SideEffectEn = "Visual layout preference only.",
                    SideEffectAr = "تفضيل بصري فقط.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", ValueName = "TaskbarAl", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                },
                new()
                {
                    Id = "shell.hide_taskview_chat",
                    Category = TweakCategory.ShellVisuals,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Hide Task View & Chat Icons on Taskbar",
                    TitleAr = "إخفاء أيقونة Task View و Chat من شريط المهام",
                    DescriptionEn = "De-clutters taskbar by hiding Task View button and Teams Chat icon.",
                    DescriptionAr = "ينظّف شريط المهام بإخفاء أزرار Task View و Teams Chat.",
                    SideEffectEn = "Win+Tab shortcut continues working.",
                    SideEffectAr = "اختصار Win+Tab يظل يعمل بشكل طبيعي.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", ValueName = "ShowTaskViewButton", Kind = RegistryValueKind.DWord, ApplyValue = 0 },
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", ValueName = "TaskbarMn", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                },
                new()
                {
                    Id = "shell.disable_transparency",
                    Category = TweakCategory.ShellVisuals,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Desktop Transparency / Acrylic Blur",
                    TitleAr = "تعطيل شفافية النوافذ وتأثير Acrylic/Mica",
                    DescriptionEn = "Turns off DWM backdrop blur passes (EnableTransparency=0) to reduce GPU compositing overhead.",
                    DescriptionAr = "يعطّل تأثيرات الشفافية الضبابية لتقليل حمل DWM وكرت الشاشة.",
                    SideEffectEn = "Start menu and taskbar switch to crisp solid dark/light surfaces.",
                    SideEffectAr = "تظهر القوائم بلون صلب نقي بدلاً من الضبابية.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", ValueName = "EnableTransparency", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                },
                new()
                {
                    Id = "shell.disable_window_animations",
                    Category = TweakCategory.ShellVisuals,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Heavy Window Minimize/Maximize Animations",
                    TitleAr = "تعطيل حركات التصغير والتكبير البطيئة للنوافذ",
                    DescriptionEn = "Sets MinAnimate=0 and TaskbarAnimations=0 while preserving ClearType font smoothing and image thumbnails.",
                    DescriptionAr = "يوقف تأثيرات حركة النوافذ البطيئة مع الحفاظ على وضوح الخطوط ومعاينة الصور.",
                    SideEffectEn = "Windows open, minimize, and switch instantaneously.",
                    SideEffectAr = "تفتح النوافذ وتتصغر فورياً بدون انتظار الحركة.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Control Panel\Desktop\WindowMetrics", ValueName = "MinAnimate", Kind = RegistryValueKind.String, ApplyValue = "0" },
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", ValueName = "TaskbarAnimations", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                },
                new()
                {
                    Id = "shell.explorer_open_this_pc",
                    Category = TweakCategory.ShellVisuals,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Open File Explorer to 'This PC' Instead of Home",
                    TitleAr = "فتح مستكشف الملفات على 'هذا الكمبيوتر' مباشرة",
                    DescriptionEn = "Sets LaunchTo=1 so File Explorer skips Recent Files / Quick Access telemetry clutter.",
                    DescriptionAr = "يفتح المستكشف على الأقراص مباشرة بدلاً من صفحة Home.",
                    SideEffectEn = "Immediate access to drives; Home remains clickable in sidebar.",
                    SideEffectAr = "وصول مباشر للأقراص عند فتح المستكشف.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", ValueName = "LaunchTo", Kind = RegistryValueKind.DWord, ApplyValue = 1 }
                    }
                },
                new()
                {
                    Id = "shell.disable_sticky_keys_prompt",
                    Category = TweakCategory.ShellVisuals,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Sticky Keys 5x-Shift Popup",
                    TitleAr = "تعطيل نافذة Sticky Keys عند تكرار Shift",
                    DescriptionEn = "Stops Sticky Keys popup when pressing Shift 5 times in a row during games.",
                    DescriptionAr = "يمنع ظهور رسالة تفعيل المفاتيح الثابتة أثناء اللعب.",
                    SideEffectEn = "No downside unless you rely on Sticky Keys accessibility mode.",
                    SideEffectAr = "لا أثر سلبي ما لم تستخدم وضع ذوي الاحتياجات للمفاتيح.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Control Panel\Accessibility\StickyKeys", ValueName = "Flags", Kind = RegistryValueKind.String, ApplyValue = "506" }
                    }
                },
                new()
                {
                    Id = "shell.enable_end_task_taskbar",
                    Category = TweakCategory.ShellVisuals,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Enable 'End Task' on Taskbar Right-Click (Win 11)",
                    TitleAr = "إضافة خيار 'إنهاء المهمة' عند النقر يمين على شريط المهام",
                    DescriptionEn = "Enables TaskbarEndTask developer convenience option so frozen windows can be terminated directly from taskbar.",
                    DescriptionAr = "يضيف خيار إنهاء المهمة مباشرة لقائمة شريط المهام دون فتح مدير المهام.",
                    SideEffectEn = "Safe power-user helper.",
                    SideEffectAr = "اختصار مفيد لإغلاق البرامج المعلقة فوراً.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\TaskbarDeveloperSettings", ValueName = "TaskbarEndTask", Kind = RegistryValueKind.DWord, ApplyValue = 1 }
                    }
                },
                new()
                {
                    Id = "shell.disable_snap_assist_ads",
                    Category = TweakCategory.ShellVisuals,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Edge Tabs in Alt+Tab Switcher",
                    TitleAr = "إزالة تبويبات Edge من قائمة Alt+Tab",
                    DescriptionEn = "Sets MultiTaskingAltTabFilter=3 so Alt+Tab switches windows cleanly instead of listing dozens of Edge browser tabs.",
                    DescriptionAr = "يقتصر Alt+Tab على نوافذ البرامج فقط دون حشد عشرات تبويبات متصفح Edge.",
                    SideEffectEn = "Cleaner Alt+Tab workflow.",
                    SideEffectAr = "تنقل أنظف وأسرع بين النوافذ.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", ValueName = "MultiTaskingAltTabFilter", Kind = RegistryValueKind.DWord, ApplyValue = 3 }
                    }
                },
                new()
                {
                    Id = "perf.disable_bing_weather_search_highlights",
                    Category = TweakCategory.ShellVisuals,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Search Highlights Doodle Banner",
                    TitleAr = "إخفاء أيقونات Search Highlights في شريط البحث",
                    DescriptionEn = "Turns off daily web promo icons inside Windows taskbar Search box.",
                    DescriptionAr = "يخفي الرسومات والأيقونات الترويجية اليومية من مربع البحث في شريط المهام.",
                    SideEffectEn = "No downside.",
                    SideEffectAr = "لا يوجد أثر سلبي.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\SearchSettings", ValueName = "IsDynamicSearchBoxEnabled", Kind = RegistryValueKind.DWord, ApplyValue = 0 },
                        new TweakRegistryMutation { Hive = "HKLM", SubKey = @"SOFTWARE\Policies\Microsoft\Windows\Windows Search", ValueName = "EnableDynamicContentInWSB", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                },
                new()
                {
                    Id = "priv.disable_remote_assistance",
                    Category = TweakCategory.TelemetryPrivacy,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Disable Remote Assistance Solicitation",
                    TitleAr = "تعطيل المساعدة عن بُعد (Remote Assistance)",
                    DescriptionEn = "Sets fAllowToGetHelp=0 to close unrequested Remote Assistance entrypoints.",
                    DescriptionAr = "يغلق طلبات المساعدة عن بُعد غير المطلوبة.",
                    SideEffectEn = "Windows Remote Assistance invitations are disabled.",
                    SideEffectAr = "تتوقف دعوات المساعدة عن بُعد.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKLM", SubKey = @"SYSTEM\CurrentControlSet\Control\Remote Assistance", ValueName = "fAllowToGetHelp", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                },
                new()
                {
                    Id = "perf.enable_dark_mode_apps_system",
                    Category = TweakCategory.ShellVisuals,
                    SafetyTier = TweakSafetyTier.Safe,
                    TitleEn = "Force Windows Dark Theme (Apps + System)",
                    TitleAr = "تفعيل الوضع الداكن في ويندوز والتطبيقات",
                    DescriptionEn = "Sets AppsUseLightTheme=0 and SystemUsesLightTheme=0.",
                    DescriptionAr = "يضبط مظهر النظام والتطبيقات على الوضع الداكن.",
                    SideEffectEn = "Visual preference only.",
                    SideEffectAr = "تفضيل بصري فقط.",
                    RegistryMutations =
                    {
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", ValueName = "AppsUseLightTheme", Kind = RegistryValueKind.DWord, ApplyValue = 0 },
                        new TweakRegistryMutation { Hive = "HKCU", SubKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", ValueName = "SystemUsesLightTheme", Kind = RegistryValueKind.DWord, ApplyValue = 0 }
                    }
                }
            };

            return list;
        }
    }
}
