using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using CryoTweaks.Services;
using CryoTweaks.Tray;
using CryoTweaks.Views;

namespace CryoTweaks
{
    public partial class App : Application
    {
        private const string SingleInstanceMutexName = @"Local\CryoTweaks_SingleInstance_v1";
        private const string ShowEventName = @"Local\CryoTweaks_ShowWindow_Event_v1";

        private Mutex? _instanceMutex;
        private EventWaitHandle? _showEvent;
        private RegisteredWaitHandle? _showWaitHandle;
        private TrayIconManager? _trayManager;
        private MainWindow? _mainWindow;
        private bool _isExiting;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            string[] args = e.Args ?? Array.Empty<string>();
            if (args.Any(a => a.Equals("/test-unit", StringComparison.OrdinalIgnoreCase)))
            {
                AttachConsoleForTests();
                int code = CryoTweaks.Tests.VerificationTests.RunUnitTests();
                Environment.ExitCode = code;
                Shutdown(code);
                return;
            }
            if (args.Any(a => a.Equals("/test", StringComparison.OrdinalIgnoreCase)))
            {
                AttachConsoleForTests();
                int code = CryoTweaks.Tests.VerificationTests.RunAllTests();
                Environment.ExitCode = code;
                Shutdown(code);
                return;
            }
            if (args.Any(a => a.Equals("/test-updates", StringComparison.OrdinalIgnoreCase)))
            {
                AttachConsoleForTests();
                int code = CryoTweaks.Tests.UpdateVerificationTests.RunAllTests();
                Environment.ExitCode = code;
                Shutdown(code);
                return;
            }
            if (CliAutomationService.IsCliInvocation(args) || (args.Length > 0 && args[0].StartsWith('/')))
            {
                AttachConsoleForTests();
                int code;
                if (!CliAutomationService.TryParse(args, out var cliCmd, out string? cliErr) || cliCmd == null)
                {
                    Console.WriteLine(cliErr ?? CliAutomationService.GetUsageText());
                    code = 2;
                }
                else
                {
                    code = CliAutomationService.Execute(cliCmd);
                }
                Environment.ExitCode = code;
                Shutdown(code);
                return;
            }

            _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
            if (!createdNew)
            {
                try
                {
                    using var evt = EventWaitHandle.OpenExisting(ShowEventName);
                    evt.Set();
                }
                catch { }
                Shutdown(0);
                return;
            }

            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            _showWaitHandle = ThreadPool.RegisterWaitForSingleObject(_showEvent, (_, _) =>
            {
                Dispatcher.BeginInvoke(ShowOrActivateMainWindow);
            }, null, -1, executeOnlyOnce: false);

            InitializeCoreServices();
            SyncTrayOption();
            ShowOrActivateMainWindow();
        }

        private static void InitializeCoreServices()
        {
            var settings = SettingsService.Instance.Load();
            ThemeService.Initialize(settings.Theme, settings.AccentPreset);
            LocalizationService.ApplyLanguage(settings.Language);
            TextScaleService.Apply(settings.TextScaleFactor);
            UpdateStatusService.Instance.Restore(settings);

            _ = Task.Run(() =>
            {
                try
                {
                    QuarantineService.Instance.PurgeExpiredSessions(settings.QuarantineRetentionDays);
                }
                catch { }
            });
        }

        public void SyncTrayOption()
        {
            bool enabled = SettingsService.Instance.Current.CloseToTray;
            if (enabled && _trayManager == null)
            {
                _trayManager = new TrayIconManager(
                    ShowOrActivateMainWindow,
                    () => { ShowOrActivateMainWindow(); _mainWindow?.SelectSection(1); },
                    ExitApplicationCompletely);
            }
            else if (!enabled && _trayManager != null)
            {
                _trayManager.Dispose();
                _trayManager = null;
            }
        }

        public void ShowOrActivateMainWindow()
        {
            if (_mainWindow == null)
            {
                _mainWindow = new MainWindow();
                _mainWindow.Closing += OnMainWindowClosing;
            }

            if (_mainWindow.WindowState == WindowState.Minimized)
            {
                _mainWindow.WindowState = WindowState.Normal;
            }
            _mainWindow.Show();
            _mainWindow.Activate();
        }

        private void OnMainWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_isExiting) return;

            if (SettingsService.Instance.Current.CloseToTray)
            {
                e.Cancel = true;
                SyncTrayOption();
                _mainWindow?.Hide();
                MemoryTrimService.Instance.RequestTrim(250, aggressiveGc: true);
                return;
            }

            _isExiting = true;
            _mainWindow?.PrepareForFastClose();
            _mainWindow?.Hide();
            CleanupAndShutdown(closeWindow: false);
        }

        public void ExitApplicationCompletely()
        {
            if (_isExiting) return;
            _isExiting = true;
            _mainWindow?.PrepareForFastClose();
            _mainWindow?.Hide();
            CleanupAndShutdown(closeWindow: true);
        }

        private void CleanupAndShutdown(bool closeWindow)
        {
            if (closeWindow && _mainWindow != null)
            {
                _mainWindow.Closing -= OnMainWindowClosing;
                _mainWindow.Close();
            }
            _mainWindow = null;

            _trayManager?.Dispose();
            _trayManager = null;
            _showWaitHandle?.Unregister(null);
            _showWaitHandle = null;
            _showEvent?.Dispose();
            _showEvent = null;
            try { _instanceMutex?.ReleaseMutex(); } catch { }
            _instanceMutex?.Dispose();
            _instanceMutex = null;
            MemoryTrimService.Instance.Dispose();
            Shutdown(0);
        }

        private static void AttachConsoleForTests()
        {
            try
            {
                NativeMethods.AttachConsole(-1);
            }
            catch { }
        }
    }
}
