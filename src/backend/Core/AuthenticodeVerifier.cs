// language: C# 12, file: AuthenticodeVerifier.cs, target: Windows 11 / .NET 8, vérification de la signature Authenticode d'un fichier
// (WinVerifyTrust)
using System;
using System.Runtime.InteropServices;

namespace PanneauxGlass;

internal static class AuthenticodeVerifier
{
    static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WintrustFileInfo
    {
        public uint cbStruct;
        public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WintrustData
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

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
    static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WintrustData data);

    // 0 = signature valide et chaîne de confiance ; sinon code HRESULT de WinVerifyTrust (ex. 0x800B0100 : non signé).
    internal static int Verify(string path)
    {
        var info = new WintrustFileInfo { cbStruct = (uint)Marshal.SizeOf<WintrustFileInfo>(), pcwszFilePath = path };
        IntPtr pInfo = Marshal.AllocHGlobal(Marshal.SizeOf<WintrustFileInfo>());
        try
        {
            Marshal.StructureToPtr(info, pInfo, false);
            var data = new WintrustData
            {
                cbStruct = (uint)Marshal.SizeOf<WintrustData>(),
                dwUIChoice = 2,          // WTD_UI_NONE
                dwUnionChoice = 1,       // WTD_CHOICE_FILE
                pFile = pInfo,
                dwStateAction = 0,       // WTD_STATEACTION_IGNORE
                dwProvFlags = 0x00000080 // WTD_REVOCATION_CHECK_NONE : pas d'accès réseau
            };
            var action = GenericVerifyV2;
            return WinVerifyTrust(new IntPtr(-1), ref action, ref data);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return unchecked((int)0x80004005);
        }
        finally
        {
            Marshal.DestroyStructure<WintrustFileInfo>(pInfo);
            Marshal.FreeHGlobal(pInfo);
        }
    }
}
