using System;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;

namespace CryoTweaks.Services
{
    /// <summary>
    /// Hardened elevated update/rollback storage under %ProgramData%\CryoTweaks with ACL and reparse-point checks.
    /// </summary>
    public static class UpdateStorage
    {
        private const string DevModeMarkerFile = "dev-mode";
        private const long MaxLogBytes = 256 * 1024;
        private static readonly object RootGate = new();
        private static string? _testRootOverride;
        private static string? _securedRollbackRoot;

        private static readonly SecurityIdentifier AdministratorsSid = new(WellKnownSidType.BuiltinAdministratorsSid, null);
        private static readonly SecurityIdentifier LocalSystemSid = new(WellKnownSidType.LocalSystemSid, null);
        private static readonly SecurityIdentifier UsersSid = new(WellKnownSidType.BuiltinUsersSid, null);
        private static readonly SecurityIdentifier WorldSid = new(WellKnownSidType.WorldSid, null);
        private static readonly SecurityIdentifier AuthenticatedUsersSid = new(WellKnownSidType.AuthenticatedUserSid, null);
        private static readonly SecurityIdentifier TrustedInstallerSid = new("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");

        private const FileSystemRights DangerousWriteRights =
            FileSystemRights.WriteData |
            FileSystemRights.AppendData |
            FileSystemRights.WriteExtendedAttributes |
            FileSystemRights.WriteAttributes |
            FileSystemRights.Delete |
            FileSystemRights.DeleteSubdirectoriesAndFiles |
            FileSystemRights.ChangePermissions |
            FileSystemRights.TakeOwnership;

        public static string Root
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(_testRootOverride)) return _testRootOverride;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "CryoTweaks");
            }
        }

        public static string UpdateRoot => Path.Combine(Root, "Update");
        public static string DownloadsRoot => Path.Combine(UpdateRoot, "Downloads");
        public static string RollbackRoot => Path.Combine(Root, "Rollback");
        public static string CompletionStatePath => Path.Combine(UpdateRoot, "last-update.json");
        public static string LogPath => Path.Combine(UpdateRoot, "update.log");

        public static bool IsDeveloperModeEnabled
        {
            get
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CRYOTWEAKS_DEV_MODE"))) return true;
                    string baseDir = AppContext.BaseDirectory;
                    return File.Exists(Path.Combine(baseDir, DevModeMarkerFile));
                }
                catch { return false; }
            }
        }

        internal static void SetTestRoot(string? path)
        {
            lock (RootGate)
            {
                _testRootOverride = string.IsNullOrWhiteSpace(path) ? null : Path.GetFullPath(path);
                _securedRollbackRoot = null;
            }
        }

        public static void EnsureUpdateRoot()
        {
            lock (RootGate)
            {
                bool rootWasTrusted = PathExists(Root) && IsTrustedDirectory(Root);
                SecureDirectory(Root);
                if (!rootWasTrusted) _securedRollbackRoot = null;
                SecureDirectory(UpdateRoot);
                SecureDirectory(DownloadsRoot);
                RotateLogIfNeeded();
            }
        }

        public static void EnsureRollbackRoot()
        {
            lock (RootGate)
            {
                string root = Root;
                if (string.Equals(_securedRollbackRoot, root, StringComparison.OrdinalIgnoreCase)) return;
                SecureDirectory(Root);
                SecureDirectory(RollbackRoot);
                _securedRollbackRoot = root;
            }
        }

        public static bool IsDirectoryProtected(string path)
        {
            try { return Directory.Exists(path) && IsTrustedDirectory(path); }
            catch { return false; }
        }

        public static bool IsSafeApplicationLocation(string applicationDirectory)
        {
            try
            {
                string fullPath = Path.GetFullPath(applicationDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (!Directory.Exists(fullPath)) return false;
                EnsureNoReparsePoints(fullPath);
                if (!IsApplicationDirectorySafe(fullPath)) return false;

                string? current = Path.GetDirectoryName(fullPath);
                while (!string.IsNullOrEmpty(current))
                {
                    if (PathExists(current) && (!Directory.Exists(current) || !IsDirectorySafeForElevation(current)))
                    {
                        return false;
                    }
                    string? parent = Path.GetDirectoryName(current);
                    if (string.Equals(parent, current, StringComparison.OrdinalIgnoreCase)) break;
                    current = parent;
                }
                return true;
            }
            catch { return false; }
        }

        public static void EnsureNoReparsePoints(string path)
        {
            string fullPath = Path.GetFullPath(path);
            string? current = fullPath;
            while (!string.IsNullOrEmpty(current))
            {
                if (PathExists(current) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new InvalidOperationException($"Reparse point rejected at '{current}'.");
                }
                current = Path.GetDirectoryName(current);
            }
        }

        public static void SecureDirectory(string path, bool clearUntrusted = true)
        {
            EnsureNoReparsePoints(path);
            bool existed = PathExists(path);
            if (existed && !Directory.Exists(path)) throw new IOException($"{path} is not a directory.");
            bool trusted = existed && IsTrustedDirectory(path);
            Directory.CreateDirectory(path);
            EnsureNoReparsePoints(path);
            if (existed && clearUntrusted && !trusted) ClearDirectoryContents(path);
            ApplyDirectorySecurity(path, grantUsersRead: false);
        }

        public static void EnsureApplicationDirectoryProtected(string applicationDirectory)
        {
            EnsureNoReparsePoints(applicationDirectory);
            if (!Directory.Exists(applicationDirectory)) throw new DirectoryNotFoundException(applicationDirectory);
            ApplyDirectorySecurity(applicationDirectory, grantUsersRead: true);
            foreach (string entry in Directory.EnumerateFileSystemEntries(applicationDirectory))
            {
                FileAttributes attr = File.GetAttributes(entry);
                if ((attr & FileAttributes.ReparsePoint) != 0)
                {
                    throw new InvalidOperationException("Reparse point detected inside application directory.");
                }
                if ((attr & FileAttributes.Directory) != 0)
                {
                    EnsureApplicationDirectoryProtected(entry);
                }
                else
                {
                    ApplyFileSecurity(entry, grantUsersRead: true);
                }
            }
        }

        private static bool IsTrustedDirectory(string path)
        {
            var sec = new DirectoryInfo(path).GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
            var owner = sec.GetOwner(typeof(SecurityIdentifier));
            return sec.AreAccessRulesProtected &&
                   owner != null &&
                   (owner.Equals(AdministratorsSid) || owner.Equals(LocalSystemSid));
        }

        private static bool IsDirectorySafeForElevation(string path) => IsDirectoryWritableOnlyByAdmin(path);
        private static bool IsApplicationDirectorySafe(string path) => IsDirectoryWritableOnlyByAdmin(path);

        private static bool IsDirectoryWritableOnlyByAdmin(string path)
        {
            var sec = new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
            var owner = sec.GetOwner(typeof(SecurityIdentifier));
            if (owner == null || (!owner.Equals(AdministratorsSid) && !owner.Equals(LocalSystemSid) && !owner.Equals(TrustedInstallerSid)))
            {
                return false;
            }
            foreach (FileSystemAccessRule rule in sec.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            {
                if (rule.AccessControlType != AccessControlType.Allow ||
                    !IsUnprivileged(rule.IdentityReference) ||
                    rule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly))
                {
                    continue;
                }
                if ((rule.FileSystemRights & DangerousWriteRights) != 0) return false;
            }
            return true;
        }

        private static bool IsUnprivileged(IdentityReference id) =>
            id.Equals(UsersSid) || id.Equals(WorldSid) || id.Equals(AuthenticatedUsersSid);

        private static void ApplyDirectorySecurity(string path, bool grantUsersRead)
        {
            var sec = new DirectorySecurity();
            sec.SetOwner(AdministratorsSid);
            sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            sec.AddAccessRule(new FileSystemAccessRule(AdministratorsSid, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            sec.AddAccessRule(new FileSystemAccessRule(LocalSystemSid, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            if (grantUsersRead)
            {
                sec.AddAccessRule(new FileSystemAccessRule(UsersSid, FileSystemRights.ReadAndExecute, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            }
            new DirectoryInfo(path).SetAccessControl(sec);
        }

        private static void ApplyFileSecurity(string path, bool grantUsersRead)
        {
            var sec = new FileSecurity();
            sec.SetOwner(AdministratorsSid);
            sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            sec.AddAccessRule(new FileSystemAccessRule(AdministratorsSid, FileSystemRights.FullControl, AccessControlType.Allow));
            sec.AddAccessRule(new FileSystemAccessRule(LocalSystemSid, FileSystemRights.FullControl, AccessControlType.Allow));
            if (grantUsersRead)
            {
                sec.AddAccessRule(new FileSystemAccessRule(UsersSid, FileSystemRights.ReadAndExecute, AccessControlType.Allow));
            }
            new FileInfo(path).SetAccessControl(sec);
        }

        private static void ClearDirectoryContents(string path)
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(path))
            {
                if ((File.GetAttributes(entry) & FileAttributes.Directory) != 0)
                {
                    ClearDirectoryContents(entry);
                    Directory.Delete(entry, false);
                }
                else
                {
                    File.Delete(entry);
                }
            }
        }

        private static bool PathExists(string path)
        {
            try { File.GetAttributes(path); return true; }
            catch { return false; }
        }

        private static void RotateLogIfNeeded()
        {
            try
            {
                var log = new FileInfo(LogPath);
                if (log.Exists && log.Length > MaxLogBytes) File.Move(LogPath, LogPath + ".1", true);
            }
            catch { }
        }
    }
}
