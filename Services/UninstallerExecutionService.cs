using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CryoTweaks.Models;

namespace CryoTweaks.Services
{
    public sealed class UninstallRunResult
    {
        public bool NativeUninstallerRan { get; init; }
        public int ExitCode { get; init; }
        public bool ForceUninstallUsed { get; init; }
        public string? ErrorMessage { get; init; }
        public LeftoverScanResult? LeftoverScan { get; init; }
    }

    /// <summary>
    /// Executes Win32/MSI/Store native uninstallers, Force Uninstalls, and Batch Uninstall queues.
    /// </summary>
    public sealed class UninstallerExecutionService
    {
        public static UninstallerExecutionService Instance { get; } = new();

        private UninstallerExecutionService() { }

        public static (string FileName, string Arguments) ParseCommand(string commandLine)
        {
            if (string.IsNullOrWhiteSpace(commandLine)) return (string.Empty, string.Empty);
            string trimmed = Environment.ExpandEnvironmentVariables(commandLine.Trim());

            if (trimmed.StartsWith('"'))
            {
                int closing = trimmed.IndexOf('"', 1);
                if (closing > 1)
                {
                    string exe = trimmed[1..closing];
                    string args = closing + 1 < trimmed.Length ? trimmed[(closing + 1)..].Trim() : string.Empty;
                    return (exe, args);
                }
            }

            // Detect unquoted .exe path followed by switches
            int exeIdx = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIdx > 0)
            {
                int split = exeIdx + 4;
                string exe = trimmed[..split];
                string args = split < trimmed.Length ? trimmed[split..].Trim() : string.Empty;
                return (exe, args);
            }

            int spaceIdx = trimmed.IndexOf(' ');
            if (spaceIdx > 0)
            {
                return (trimmed[..spaceIdx], trimmed[(spaceIdx + 1)..].Trim());
            }

            return (trimmed, string.Empty);
        }

        public static string BuildMsiSilentArgs(string? rawCommand, bool preferSilent)
        {
            if (string.IsNullOrWhiteSpace(rawCommand)) return string.Empty;
            string norm = rawCommand.Replace("/I{", "/X{", StringComparison.OrdinalIgnoreCase);
            var (_, args) = ParseCommand(norm);
            if (preferSilent && !args.Contains("/q", StringComparison.OrdinalIgnoreCase))
            {
                args = $"{args} /qn /norestart".Trim();
            }
            return args;
        }

        public async Task<UninstallRunResult> UninstallAndScanAsync(
            InstalledProgramEntry program,
            LeftoverScanDepth depth,
            bool preferQuiet,
            bool forceSkipNative,
            bool tryRestorePoint,
            IReadOnlyList<InstalledProgramEntry> allPrograms,
            CancellationToken ct = default)
        {
            if (tryRestorePoint)
            {
                SnapshotService.TryCreateSystemRestorePoint($"CryoTweaks Uninstall: {program.DisplayName}", out _);
            }

            if (program.SourceKind == ProgramSourceKind.MicrosoftStoreAppx && !string.IsNullOrWhiteSpace(program.PackageFullName))
            {
                bool ok = await AppxManagerService.Instance.RemovePackageAsync(program.PackageFullName, deprovision: false, ct);
                return new UninstallRunResult
                {
                    NativeUninstallerRan = true,
                    ExitCode = ok ? 0 : 1,
                    ErrorMessage = ok ? null : "AppX removal returned non-zero status.",
                    LeftoverScan = DeepLeftoverScanner.Instance.Scan(program, depth, allPrograms)
                };
            }

            bool nativeRan = false;
            int exitCode = 0;
            string? err = null;

            if (!forceSkipNative)
            {
                string? rawCmd = preferQuiet && !string.IsNullOrWhiteSpace(program.QuietUninstallString)
                    ? program.QuietUninstallString
                    : program.UninstallString;

                if (!string.IsNullOrWhiteSpace(rawCmd))
                {
                    try
                    {
                        string file;
                        string args;
                        if (program.IsWindowsInstaller || rawCmd.Contains("msiexec", StringComparison.OrdinalIgnoreCase))
                        {
                            file = "msiexec.exe";
                            args = BuildMsiSilentArgs(rawCmd, preferQuiet);
                        }
                        else
                        {
                            (file, args) = ParseCommand(rawCmd);
                        }

                        if (!string.IsNullOrWhiteSpace(file))
                        {
                            using var proc = Process.Start(new ProcessStartInfo
                            {
                                FileName = file,
                                Arguments = args,
                                UseShellExecute = true
                            });

                            if (proc != null)
                            {
                                nativeRan = true;
                                await proc.WaitForExitAsync(ct);
                                exitCode = proc.ExitCode;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        err = ex.Message;
                    }
                }
            }

            // Close lingering process locks if force mode
            if (forceSkipNative && !string.IsNullOrWhiteSpace(program.InstallLocation))
            {
                TerminateProcessesInDirectory(program.InstallLocation);
            }

            var leftovers = await Task.Run(
                () => DeepLeftoverScanner.Instance.Scan(program, depth, allPrograms), ct);

            ActivityLogService.Instance.Log(
                "Uninstaller",
                $"Uninstalled '{program.DisplayName}' (native={nativeRan}, exit={exitCode}, leftovers={leftovers.Items.Count}).",
                ActivitySeverity.Info);

            return new UninstallRunResult
            {
                NativeUninstallerRan = nativeRan,
                ExitCode = exitCode,
                ForceUninstallUsed = forceSkipNative,
                ErrorMessage = err,
                LeftoverScan = leftovers
            };
        }

        private static void TerminateProcessesInDirectory(string dir)
        {
            string fullDir = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
            foreach (var proc in Process.GetProcesses())
            {
                using (proc)
                {
                    try
                    {
                        string? exe = proc.MainModule?.FileName;
                        if (!string.IsNullOrWhiteSpace(exe) &&
                            exe.StartsWith(fullDir, StringComparison.OrdinalIgnoreCase))
                        {
                            proc.Kill(entireProcessTree: true);
                        }
                    }
                    catch
                    {
                        // Protected process or already exited.
                    }
                }
            }
        }
    }
}
