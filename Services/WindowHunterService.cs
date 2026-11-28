using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using CryoTweaks.Models;

namespace CryoTweaks.Services
{
    public sealed class HuntedWindowTarget
    {
        public uint ProcessId { get; init; }
        public string ProcessName { get; init; } = string.Empty;
        public string ExecutablePath { get; init; } = string.Empty;
        public string WindowTitle { get; init; } = string.Empty;
        public InstalledProgramEntry? MatchedProgram { get; init; }
    }

    /// <summary>
    /// Window Hunter: inspects any top-level window under cursor -> PID -> Exe path -> matched Uninstall entry.
    /// </summary>
    public static class WindowHunterService
    {
        public static HuntedWindowTarget? InspectWindowAtCursor(IReadOnlyList<InstalledProgramEntry> programs)
        {
            if (!NativeMethods.GetCursorPos(out var pt)) return null;
            IntPtr hWnd = NativeMethods.WindowFromPoint(pt);
            if (hWnd == IntPtr.Zero) return null;

            IntPtr root = NativeMethods.GetAncestor(hWnd, NativeMethods.GA_ROOT);
            if (root != IntPtr.Zero) hWnd = root;

            _ = NativeMethods.GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid == 0 || pid == (uint)Environment.ProcessId) return null;

            var titleSb = new StringBuilder(512);
            _ = NativeMethods.GetWindowTextW(hWnd, titleSb, titleSb.Capacity);

            string exePath = string.Empty;
            string procName = string.Empty;
            try
            {
                using var p = Process.GetProcessById((int)pid);
                procName = p.ProcessName;
            }
            catch { }

            IntPtr hProc = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc != IntPtr.Zero)
            {
                try
                {
                    var exeSb = new StringBuilder(1024);
                    int len = exeSb.Capacity;
                    if (NativeMethods.QueryFullProcessImageNameW(hProc, 0, exeSb, ref len))
                    {
                        exePath = exeSb.ToString();
                    }
                }
                finally
                {
                    NativeMethods.CloseHandle(hProc);
                }
            }

            InstalledProgramEntry? matched = MatchProgram(exePath, procName, programs);
            return new HuntedWindowTarget
            {
                ProcessId = pid,
                ProcessName = procName,
                ExecutablePath = exePath,
                WindowTitle = titleSb.ToString(),
                MatchedProgram = matched
            };
        }

        public static InstalledProgramEntry? MatchProgram(string exePath, string procName, IReadOnlyList<InstalledProgramEntry> programs)
        {
            if (!string.IsNullOrWhiteSpace(exePath))
            {
                string? exeDir = Path.GetDirectoryName(exePath);
                if (!string.IsNullOrWhiteSpace(exeDir))
                {
                    var byLocation = programs.FirstOrDefault(p =>
                        !string.IsNullOrWhiteSpace(p.InstallLocation) &&
                        exeDir.StartsWith(p.InstallLocation.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
                    if (byLocation != null) return byLocation;
                }
            }

            if (!string.IsNullOrWhiteSpace(procName) && procName.Length >= 4)
            {
                return programs.FirstOrDefault(p =>
                    p.DisplayName.Contains(procName, StringComparison.OrdinalIgnoreCase));
            }
            return null;
        }

        public static bool TerminateProcess(uint pid)
        {
            if (pid == 0 || pid == (uint)Environment.ProcessId) return false;
            try
            {
                using var p = Process.GetProcessById((int)pid);
                p.Kill(entireProcessTree: true);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
