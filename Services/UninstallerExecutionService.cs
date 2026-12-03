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

        public static (string FileName, string Arguments, string DetectedKind) ResolveSilentCommand(
            InstalledProgramEntry program,
            bool preferQuiet,
            Func<string, string?>? fileProductHintProvider = null)
        {
            if (preferQuiet && !string.IsNullOrWhiteSpace(program.QuietUninstallString))
            {
                if (program.IsWindowsInstaller || program.QuietUninstallString.Contains("msiexec", StringComparison.OrdinalIgnoreCase))
                {
                    return ("msiexec.exe", BuildMsiSilentArgs(program.QuietUninstallString, preferSilent: true), "MSI");
                }
                var (qf, qa) = ParseCommand(program.QuietUninstallString);
                return (qf, qa, "QuietRegistered");
            }

            string? rawCmd = program.UninstallString;
            if (string.IsNullOrWhiteSpace(rawCmd)) return (string.Empty, string.Empty, "None");

            if (program.IsWindowsInstaller || rawCmd.Contains("msiexec", StringComparison.OrdinalIgnoreCase))
            {
                return ("msiexec.exe", BuildMsiSilentArgs(rawCmd, preferQuiet), "MSI");
            }

            var (file, args) = ParseCommand(rawCmd);
            if (!preferQuiet || string.IsNullOrWhiteSpace(file))
            {
                return (file, args, "Standard");
            }

            string fileNameOnly = Path.GetFileName(file);
            string hint = fileProductHintProvider != null
                ? (fileProductHintProvider(file) ?? string.Empty)
                : ReadExeProductHint(file);

            if (hint.Contains("Nullsoft", StringComparison.OrdinalIgnoreCase) ||
                hint.Contains("NSIS", StringComparison.OrdinalIgnoreCase))
            {
                if (!args.Contains("/S", StringComparison.Ordinal))
                {
                    args = $"{args} /S".Trim();
                }
                return (file, args, "NSIS");
            }

            bool looksLikeInnoExe = fileNameOnly.StartsWith("unins", StringComparison.OrdinalIgnoreCase) &&
                                    !fileNameOnly.StartsWith("uninstall", StringComparison.OrdinalIgnoreCase);
            if (hint.Contains("Inno Setup", StringComparison.OrdinalIgnoreCase) || looksLikeInnoExe)
            {
                if (!args.Contains("/SILENT", StringComparison.OrdinalIgnoreCase) &&
                    !args.Contains("/VERYSILENT", StringComparison.OrdinalIgnoreCase))
                {
                    args = $"{args} /VERYSILENT /SUPPRESSMSGBOXES /NORESTART".Trim();
                }
                return (file, args, "InnoSetup");
            }

            if (fileNameOnly.Equals("Update.exe", StringComparison.OrdinalIgnoreCase) &&
                args.Contains("--uninstall", StringComparison.OrdinalIgnoreCase))
            {
                if (!args.Contains(" -s", StringComparison.OrdinalIgnoreCase) &&
                    !args.EndsWith("-s", StringComparison.OrdinalIgnoreCase))
                {
                    args = $"{args} -s".Trim();
                }
                return (file, args, "Squirrel");
            }

            return (file, args, "Standard");
        }

        private static string ReadExeProductHint(string filePath)
        {
            try
            {
                if (!File.Exists(filePath)) return string.Empty;
                var info = FileVersionInfo.GetVersionInfo(filePath);
                return $"{info.FileDescription} {info.ProductName} {info.Comments} {info.LegalCopyright}";
            }
            catch
            {
                return string.Empty;
            }
        }

        public async Task<UninstallRunResult> UninstallAndScanAsync(
            InstalledProgramEntry program,
            LeftoverScanDepth depth,
            bool preferQuiet,
            bool forceSkipNative,
            bool tryRestorePoint,
            IReadOnlyList<InstalledProgramEntry> allPrograms,
            bool deprovisionAppx = false,
            InstallTraceRecord? installTrace = null,
            CancellationToken ct = default)
        {
            if (tryRestorePoint)
            {
                SnapshotService.TryCreateSystemRestorePoint($"CryoTweaks Uninstall: {program.DisplayName}", out _);
            }

            if (program.SourceKind == ProgramSourceKind.MicrosoftStoreAppx && !string.IsNullOrWhiteSpace(program.PackageFullName))
            {
                bool ok = await AppxManagerService.Instance.RemovePackageAsync(program.PackageFullName, deprovisionAppx, ct);
                return new UninstallRunResult
                {
                    NativeUninstallerRan = true,
                    ExitCode = ok ? 0 : 1,
                    ErrorMessage = ok ? null : "AppX removal returned non-zero status.",
                    LeftoverScan = DeepLeftoverScanner.Instance.Scan(program, depth, allPrograms, installTrace: installTrace)
                };
            }

            bool nativeRan = false;
            int exitCode = 0;
            string? err = null;

            if (!forceSkipNative)
            {
                var (file, args, _) = ResolveSilentCommand(program, preferQuiet);
                if (!string.IsNullOrWhiteSpace(file))
                {
                    try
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
                () => DeepLeftoverScanner.Instance.Scan(program, depth, allPrograms, installTrace: installTrace), ct);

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
