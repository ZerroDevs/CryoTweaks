using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using CryoTweaks.Services;

namespace CryoTweaks.Tray
{
    /// <summary>
    /// Opt-in Win32 Shell_NotifyIcon tray manager active ONLY when CloseToTray is enabled.
    /// </summary>
    public sealed class TrayIconManager : IDisposable
    {
        private const string WindowClassName = "CryoTweaksTrayMessageWindow";
        private readonly Action _showWindow;
        private readonly Action _openUninstaller;
        private readonly Action _exitApp;
        private readonly NativeMethods.WndProcDelegate _wndProc;
        private IntPtr _hWnd;
        private IntPtr _hIcon;
        private bool _iconAdded;
        private bool _disposed;

        public TrayIconManager(Action showWindow, Action openUninstaller, Action exitApp)
        {
            _showWindow = showWindow;
            _openUninstaller = openUninstaller;
            _exitApp = exitApp;
            _wndProc = WindowProc;

            string iconPath = Path.Combine(AppContext.BaseDirectory, "Images", "CryoTweaks.ico");
            if (File.Exists(iconPath))
            {
                if (NativeMethods.SHGetFileInfoW(iconPath, 0, out var shfi, (uint)Marshal.SizeOf<NativeMethods.SHFILEINFO>(),
                    NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_SMALLICON) != IntPtr.Zero)
                {
                    _hIcon = shfi.hIcon;
                }
            }

            CreateMessageWindow();
            AddIcon();
        }

        private void CreateMessageWindow()
        {
            var wc = new NativeMethods.WNDCLASSEX
            {
                cbSize = Marshal.SizeOf<NativeMethods.WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                lpszClassName = WindowClassName
            };
            NativeMethods.RegisterClassExW(ref wc);
            _hWnd = NativeMethods.CreateWindowExW(0, WindowClassName, "CryoTweaksTray", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        }

        private void AddIcon()
        {
            if (_hWnd == IntPtr.Zero || _iconAdded) return;
            var nid = new NativeMethods.NOTIFYICONDATA
            {
                cbSize = Marshal.SizeOf<NativeMethods.NOTIFYICONDATA>(),
                hWnd = _hWnd,
                uID = 1,
                uFlags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_TIP | (_hIcon != IntPtr.Zero ? NativeMethods.NIF_ICON : 0),
                uCallbackMessage = NativeMethods.WM_TRAYICON,
                hIcon = _hIcon,
                szTip = "CryoTweaks"
            };
            _iconAdded = NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_ADD, ref nid);
            if (_iconAdded)
            {
                nid.uTimeoutOrVersion = NativeMethods.NOTIFYICON_VERSION_4;
                NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_SETVERSION, ref nid);
            }
        }

        private IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == NativeMethods.WM_TRAYICON)
            {
                int ev = unchecked((int)(lParam.ToInt64() & 0xFFFF));
                if (ev == NativeMethods.WM_LBUTTONUP || ev == NativeMethods.WM_LBUTTONDBLCLK || ev == NativeMethods.NIN_SELECT)
                {
                    Application.Current?.Dispatcher.BeginInvoke(_showWindow);
                }
                else if (ev == NativeMethods.WM_RBUTTONUP || ev == NativeMethods.WM_CONTEXTMENU)
                {
                    Application.Current?.Dispatcher.BeginInvoke(ShowContextMenu);
                }
                return IntPtr.Zero;
            }
            return NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
        }

        private void ShowContextMenu()
        {
            var menu = new ContextMenu();
            var openItem = new MenuItem { Header = LocalizationService.Get("Tray_Open", "Open CryoTweaks") };
            openItem.Click += (_, _) => _showWindow();

            var uninstItem = new MenuItem { Header = LocalizationService.Get("Nav_Uninstaller", "Deep Uninstaller") };
            uninstItem.Click += (_, _) => _openUninstaller();

            var exitItem = new MenuItem { Header = LocalizationService.Get("Tray_Exit", "Exit completely") };
            exitItem.Click += (_, _) => _exitApp();

            menu.Items.Add(openItem);
            menu.Items.Add(uninstItem);
            menu.Items.Add(new Separator());
            menu.Items.Add(exitItem);
            menu.IsOpen = true;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_iconAdded && _hWnd != IntPtr.Zero)
            {
                var nid = new NativeMethods.NOTIFYICONDATA
                {
                    cbSize = Marshal.SizeOf<NativeMethods.NOTIFYICONDATA>(),
                    hWnd = _hWnd,
                    uID = 1
                };
                NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_DELETE, ref nid);
                _iconAdded = false;
            }
            if (_hIcon != IntPtr.Zero)
            {
                NativeMethods.DestroyIcon(_hIcon);
                _hIcon = IntPtr.Zero;
            }
            if (_hWnd != IntPtr.Zero)
            {
                NativeMethods.DestroyWindow(_hWnd);
                _hWnd = IntPtr.Zero;
            }
            NativeMethods.UnregisterClassW(WindowClassName, IntPtr.Zero);
        }
    }
}
