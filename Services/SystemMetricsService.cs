using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace CryoTweaks.Services
{
    public sealed class SystemMetricsSnapshot
    {
        public uint ProcessCount { get; init; }
        public uint ThreadCount { get; init; }
        public uint HandleCount { get; init; }
        public double PhysicalTotalMb { get; init; }
        public double PhysicalUsedMb { get; init; }
        public double PhysicalUsedPercent { get; init; }
        public double CommitUsedMb { get; init; }
        public double CommitLimitMb { get; init; }
        public uint BuildNumber { get; init; }
        public string EditionId { get; init; } = "Unknown";
        public string ProductName { get; init; } = "Windows";
        public string DisplayVersion { get; init; } = string.Empty;
        public bool SupportsLowTelemetryPolicy { get; init; }
    }

    /// <summary>
    /// Reads live Windows kernel telemetry (Processes, Threads, Handles, Commit, Physical RAM, OS Edition/Build).
    /// </summary>
    public static class SystemMetricsService
    {
        private static readonly Lazy<(uint Build, string Edition, string Product, string DisplayVersion, bool SupportsLowTelemetry)> OsInfoLazy =
            new(ReadOsInfo);

        public static SystemMetricsSnapshot Capture()
        {
            var perf = new NativeMethods.PERFORMANCE_INFORMATION
            {
                cb = (uint)Marshal.SizeOf<NativeMethods.PERFORMANCE_INFORMATION>()
            };
            bool hasPerf = NativeMethods.GetPerformanceInfo(out perf, perf.cb);

            var mem = new NativeMethods.MEMORYSTATUSEX
            {
                dwLength = (uint)Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>()
            };
            bool hasMem = NativeMethods.GlobalMemoryStatusEx(ref mem);

            double totalMb = hasMem ? mem.ullTotalPhys / (1024d * 1024d) : 0;
            double availMb = hasMem ? mem.ullAvailPhys / (1024d * 1024d) : 0;
            double usedMb = Math.Max(0, totalMb - availMb);
            double pageMb = hasPerf ? perf.PageSize.ToUInt64() / (1024d * 1024d) : (4096d / (1024d * 1024d));

            var os = OsInfoLazy.Value;

            return new SystemMetricsSnapshot
            {
                ProcessCount = hasPerf ? perf.ProcessCount : 0,
                ThreadCount = hasPerf ? perf.ThreadCount : 0,
                HandleCount = hasPerf ? perf.HandleCount : 0,
                PhysicalTotalMb = Math.Round(totalMb, 1),
                PhysicalUsedMb = Math.Round(usedMb, 1),
                PhysicalUsedPercent = totalMb > 0 ? Math.Round(usedMb * 100.0 / totalMb, 1) : 0,
                CommitUsedMb = hasPerf ? Math.Round(perf.CommitTotal.ToUInt64() * pageMb, 1) : 0,
                CommitLimitMb = hasPerf ? Math.Round(perf.CommitLimit.ToUInt64() * pageMb, 1) : 0,
                BuildNumber = os.Build,
                EditionId = os.Edition,
                ProductName = os.Product,
                DisplayVersion = os.DisplayVersion,
                SupportsLowTelemetryPolicy = os.SupportsLowTelemetry
            };
        }

        private static (uint Build, string Edition, string Product, string DisplayVersion, bool SupportsLowTelemetry) ReadOsInfo()
        {
            uint build = 0;
            try
            {
                var ver = new NativeMethods.OSVERSIONINFOEXW
                {
                    dwOSVersionInfoSize = (uint)Marshal.SizeOf<NativeMethods.OSVERSIONINFOEXW>()
                };
                if (NativeMethods.RtlGetVersion(ref ver) == 0)
                {
                    build = ver.dwBuildNumber;
                }
            }
            catch
            {
                build = (uint)Environment.OSVersion.Version.Build;
            }

            string edition = "Unknown";
            string product = "Windows";
            string displayVersion = string.Empty;
            try
            {
                using var key = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)
                    .OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
                if (key != null)
                {
                    edition = key.GetValue("EditionID")?.ToString() ?? edition;
                    product = key.GetValue("ProductName")?.ToString() ?? product;
                    displayVersion = key.GetValue("DisplayVersion")?.ToString() ?? string.Empty;
                    if (build >= 22000 && product.Contains("Windows 10", StringComparison.OrdinalIgnoreCase))
                    {
                        product = product.Replace("Windows 10", "Windows 11", StringComparison.OrdinalIgnoreCase);
                    }
                }
            }
            catch
            {
                // Ignore registry probe failures.
            }

            bool lowTelemetrySupported = edition.Contains("Enterprise", StringComparison.OrdinalIgnoreCase)
                || edition.Contains("Education", StringComparison.OrdinalIgnoreCase)
                || edition.Contains("LTSC", StringComparison.OrdinalIgnoreCase)
                || edition.Contains("Server", StringComparison.OrdinalIgnoreCase);

            return (build, edition, product, displayVersion, lowTelemetrySupported);
        }

        public static string FormatMemoryMb(double mb)
        {
            if (mb >= 1024d)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0} GB", mb / 1024d);
            }
            return string.Format(CultureInfo.InvariantCulture, "{0:0} MB", mb);
        }

        public static double RecommendedSvcHostThresholdKb(double totalPhysicalMb)
        {
            if (totalPhysicalMb <= 0)
            {
                return 3800000;
            }

            // Windows 10/11 compares SvcHostSplitThresholdInKB against physical RAM in KB.
            // Setting it to exact total physical RAM (KB) with safe minimum floors keeps svchost unified.
            double totalKb = Math.Round(totalPhysicalMb * 1024d);
            return Math.Max(3800000d, totalKb);
        }
    }
}
