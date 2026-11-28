using System;
using System.IO;
using System.Runtime.InteropServices;

namespace CryoTweaks.Services
{
    public static class AuthenticodeVerifier
    {
        private const uint WtdUiNone = 2;
        private const uint WtdRevokeNone = 0;
        private const uint WtdChoiceFile = 1;
        private const uint WtdStateActionVerify = 1;
        private const uint WtdStateActionClose = 2;
        private const int TrustENoSignature = unchecked((int)0x800B0100);
        private const int TrustEBadDigest = unchecked((int)0x80096010);

        private static readonly Guid WinTrustActionGenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

        public static void VerifyOrAllowUnsigned(string filePath)
        {
            if (!File.Exists(filePath)) throw new FileNotFoundException("Executable missing.", filePath);
            int result = Verify(filePath);
            if (result == TrustENoSignature) return;
            if (result == TrustEBadDigest) throw new InvalidOperationException("Authenticode digest mismatch.");
            if (result != 0) throw new InvalidOperationException($"Authenticode verification failed (0x{result:X8}).");
        }

        private static int Verify(string filePath)
        {
            IntPtr pathPtr = Marshal.StringToCoTaskMemUni(filePath);
            IntPtr infoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
            IntPtr dataPtr = IntPtr.Zero;
            try
            {
                var info = new WinTrustFileInfo
                {
                    cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
                    pcwszFilePath = pathPtr
                };
                Marshal.StructureToPtr(info, infoPtr, false);

                dataPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustData>());
                var data = new WinTrustData
                {
                    cbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
                    dwUIChoice = WtdUiNone,
                    fdwRevocationChecks = WtdRevokeNone,
                    dwUnionChoice = WtdChoiceFile,
                    pFile = infoPtr,
                    dwStateAction = WtdStateActionVerify
                };
                Marshal.StructureToPtr(data, dataPtr, false);

                Guid action = WinTrustActionGenericVerifyV2;
                int result = WinVerifyTrust(IntPtr.Zero, ref action, dataPtr);

                data = Marshal.PtrToStructure<WinTrustData>(dataPtr);
                data.dwStateAction = WtdStateActionClose;
                Marshal.StructureToPtr(data, dataPtr, false);
                WinVerifyTrust(IntPtr.Zero, ref action, dataPtr);
                return result;
            }
            finally
            {
                if (dataPtr != IntPtr.Zero) Marshal.FreeHGlobal(dataPtr);
                Marshal.FreeHGlobal(infoPtr);
                Marshal.FreeCoTaskMem(pathPtr);
            }
        }

        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid pgActionID, IntPtr pWVTData);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WinTrustFileInfo
        {
            public uint cbStruct;
            public IntPtr pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WinTrustData
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }
    }
}
