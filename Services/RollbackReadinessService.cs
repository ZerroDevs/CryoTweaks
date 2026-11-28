using System;
using System.Linq;

namespace CryoTweaks.Services
{
    public sealed record RollbackReadinessResult(
        bool Ready,
        int FileCount,
        long SizeBytes,
        string? ErrorKey,
        bool ApplicationLocationSafe = true);

    public static class RollbackReadinessService
    {
        public static RollbackReadinessResult Verify()
        {
            return VerifyCore(verifyApplicationLocation: ShouldVerifyApplicationLocation());
        }

        internal static RollbackReadinessResult VerifyForTest() => VerifyCore(verifyApplicationLocation: false);

        private static bool ShouldVerifyApplicationLocation()
        {
#if DEBUG
            return false;
#else
            return !UpdateStorage.IsDeveloperModeEnabled;
#endif
        }

        private static RollbackReadinessResult VerifyCore(bool verifyApplicationLocation)
        {
            UpdateBackupInfo? backup = UpdateBackupService.GetCurrent();
            if (backup == null) return Fail("Update_ReadinessNoBackup");
            if (!UpdateStorage.IsDirectoryProtected(backup.Path)) return Fail("Update_ReadinessAcl");
            if (!UpdateBackupService.VerifyBackup(backup)) return Fail("Update_ReadinessCorrupt");
            if (!backup.Files.ContainsKey("CryoTweaks.exe") || !backup.Files.ContainsKey("CryoTweaks.dll"))
            {
                return Fail("Update_ReadinessIncomplete");
            }

            bool appLocationSafe = UpdateStorage.IsSafeApplicationLocation(AppContext.BaseDirectory);
            if (verifyApplicationLocation && !appLocationSafe) return Fail("Update_ReadinessAppLocation", appLocationSafe);

            long size = UpdateBackupService.GetSizeBytes(backup);
            if (size <= 0) return Fail("Update_ReadinessIncomplete");

            return new RollbackReadinessResult(true, backup.Files.Count, size, null, appLocationSafe);
        }

        private static RollbackReadinessResult Fail(string key, bool appSafe = true) =>
            new(false, 0, 0, key, appSafe);
    }
}
