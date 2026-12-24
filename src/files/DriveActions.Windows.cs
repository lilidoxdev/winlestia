// Accès réel de DriveActions à Windows : lecture des lecteurs, éjection (gestionnaire de configuration ou plateau), dialogues.
// Seul fichier du moteur qui touche au matériel ; appelé hors du fil d'interface.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace WinlestiaFiles;

internal sealed class WindowsDrivePort : IDrivePort
{
    const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000, SHARE = 3, OPEN_EXISTING = 3;
    const uint IOCTL_STORAGE_GET_HOTPLUG_INFO = 0x2D0C14, IOCTL_STORAGE_GET_DEVICE_NUMBER = 0x2D1080,
        IOCTL_STORAGE_MEDIA_REMOVAL = 0x2D4804,
        IOCTL_STORAGE_EJECT_MEDIA = 0x2D4808, FSCTL_LOCK_VOLUME = 0x90018, FSCTL_DISMOUNT_VOLUME = 0x90020;
    const int LockTries = 8, LockPauseMs = 250;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags,
        IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? input, int inputSize, byte[]? output, int outputSize,
        out int returned, IntPtr overlapped);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SetVolumeLabelW(string root, string? label);
    [DllImport("shell32.dll")] static extern uint SHFormatDrive(IntPtr owner, uint drive, uint format, uint options);

    // ---- lecture ---------------------------------------------------------------------------------------------------

    public DriveFacts Read(string root)
    {
        var info = new DriveInfo(root);
        var type = info.DriveType;
        bool ready = false, ejectable = type is DriveType.Removable or DriveType.CDRom;
        string label = "", fs = "";
        // Un lecteur réseau n'est jamais sondé : son serveur peut être éteint.
        if (type is not (DriveType.Network or DriveType.NoRootDirectory or DriveType.Unknown))
        {
            try
            {
                if (info.IsReady)
                    (ready, label, fs) = (true, info.VolumeLabel, info.DriveFormat);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ready = false; }
            if (type == DriveType.Fixed)
                ejectable = HotPlug(root);
        }
        return new DriveFacts(root, type, ready, DriveActions.IsSystem(root), ejectable, label, fs);
    }

    static SafeFileHandle Open(string root, uint access) => CreateFileW(@"\\.\" + root[..2], access, SHARE, IntPtr.Zero, OPEN_EXISTING, 0,
        IntPtr.Zero);

    // Disque dur externe : « fixe » pour Windows, mais branché à chaud (STORAGE_HOTPLUG_INFO.DeviceHotplug, octet 6).
    static bool HotPlug(string root)
    {
        using var volume = Open(root, 0);
        var info = new byte[8];
        return !volume.IsInvalid && DeviceIoControl(volume, IOCTL_STORAGE_GET_HOTPLUG_INFO, null, 0, info, info.Length, out int n,
            IntPtr.Zero)
            && n >= 7 && info[6] != 0;
    }

    // ---- éjection --------------------------------------------------------------------------------------------------

    public EjectReply Eject(DriveFacts drive) =>
        drive.Type != DriveType.CDRom && HotPlug(drive.Root) ? EjectDevice(drive.Root) : EjectMedia(drive);

    // Lecteur optique ou carte mémoire : verrouille le volume (échoue s'il est utilisé), le démonte, puis sort le média.
    static EjectReply EjectMedia(DriveFacts drive)
    {
        using var volume = Open(drive.Root, drive.Type == DriveType.CDRom ? GENERIC_READ : GENERIC_READ | GENERIC_WRITE);
        if (volume.IsInvalid)
            return Failure(Marshal.GetLastWin32Error());
        // Sans disque dans le lecteur, il n'y a rien à verrouiller : on ouvre seulement le plateau.
        if (drive.Ready)
        {
            bool locked = false;
            for (int i = 0; i < LockTries && !locked; i++)
            {
                if (i > 0)
                    Thread.Sleep(LockPauseMs);
                locked = Control(volume, FSCTL_LOCK_VOLUME);
            }
            if (!locked)
                return new EjectReply(DriveOutcome.InUse);
            if (!Control(volume, FSCTL_DISMOUNT_VOLUME))
                return Failure(Marshal.GetLastWin32Error());
        }
        DeviceIoControl(volume, IOCTL_STORAGE_MEDIA_REMOVAL, new byte[] { 0 }, 1, null, 0, out _, IntPtr.Zero);
        return Control(volume, IOCTL_STORAGE_EJECT_MEDIA) ? new EjectReply(DriveOutcome.Done) : Failure(Marshal.GetLastWin32Error());
    }

    static bool Control(SafeFileHandle volume, uint code) => DeviceIoControl(volume, code, null, 0, null, 0, out _, IntPtr.Zero);

    static EjectReply Failure(int error) => new(error switch
    {
        5 => DriveOutcome.Denied,
        32 or 33 or 170 => DriveOutcome.InUse,
        1 or 50 => DriveOutcome.Unsupported,
        _ => DriveOutcome.Failed
    }, null, error);

    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey
    {
        public Guid Format; public uint Id;
    }
    static readonly Guid DiskInterface = new("53F56307-B6BF-11D0-94F2-00A0C91EFB8B");
    static readonly PropertyKey InstanceId = new() { Format = new("78c34fc8-104a-4aca-9ea4-524d52996e57"), Id = 256 };

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern int CM_Get_Device_Interface_List_SizeW(out uint length, in Guid kind, string? device, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern int CM_Get_Device_Interface_ListW(in Guid kind, string? device, [Out] char[] list, uint length, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern int CM_Get_Device_Interface_PropertyW(string path, in PropertyKey key, out uint type, [Out] byte[] value, ref uint size,
        uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_Parent(out uint parent, uint node, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern int CM_Request_Device_EjectW(uint node, out int veto, StringBuilder name, int length, uint flags);

    // Appareil USB : demande le retrait du parent du disque, comme « Retirer le périphérique en toute sécurité ».
    static EjectReply EjectDevice(string root)
    {
        int number;
        using (var volume = Open(root, 0))
            number = DeviceNumber(volume);
        if (number < 0 || FindDisk(number) is not { } id)
            return new EjectReply(DriveOutcome.Unsupported);
        int code = CM_Locate_DevNodeW(out uint disk, id, 0);
        if (code == 0)
            code = CM_Get_Parent(out disk, disk, 0);
        if (code != 0)
            return new EjectReply(DriveOutcome.Failed, null, code);
        var by = new StringBuilder(260);
        code = CM_Request_Device_EjectW(disk, out int veto, by, by.Capacity, 0);
        if (code == 0 && veto == 0)
            return new EjectReply(DriveOutcome.Done);
        // PNP_VETO_TYPE : 3 = application, 4 = service (nommés) ; 12 = droits insuffisants ; 8 à 11 = refus de l'appareil lui-même.
        return veto switch
        {
            3 or 4 => new EjectReply(DriveOutcome.InUse, by.ToString()),
            1 or 2 or 5 or 6 or 7 => new EjectReply(DriveOutcome.InUse),
            12 => new EjectReply(DriveOutcome.Denied),
            // CR_REMOVE_VETOED sans détail : presque toujours un fichier ouvert.
            _ => new EjectReply(code == 0x17 && veto == 0 ? DriveOutcome.InUse : DriveOutcome.Failed, null, code)
        };
    }

    static int DeviceNumber(SafeFileHandle handle)
    {
        var data = new byte[12];
        return !handle.IsInvalid && DeviceIoControl(handle, IOCTL_STORAGE_GET_DEVICE_NUMBER, null, 0, data, data.Length, out int n,
            IntPtr.Zero)
            && n >= 8 ? BitConverter.ToInt32(data, 4) : -1;
    }

    static string? FindDisk(int number)
    {
        if (CM_Get_Device_Interface_List_SizeW(out uint length, DiskInterface, null, 0) != 0 || length < 2)
            return null;
        var list = new char[length];
        if (CM_Get_Device_Interface_ListW(DiskInterface, null, list, length, 0) != 0)
            return null;
        foreach (var path in new string(list).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            using (var disk = CreateFileW(path, 0, SHARE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero))
            {
                if (DeviceNumber(disk) != number)
                    continue;
            }
            var value = new byte[1024];
            uint size = (uint)value.Length;
            return CM_Get_Device_Interface_PropertyW(path, InstanceId, out _, value, ref size, 0) == 0
                ? Encoding.Unicode.GetString(value, 0, (int)size).TrimEnd('\0') : null;
        }
        return null;
    }

    // ---- nom, outils et dialogues ----------------------------------------------------------------------------------

    public int SetLabel(string root, string label, bool elevated)
    {
        if (!elevated)
            return SetVolumeLabelW(root, label.Length == 0 ? null : label) ? 0 : Marshal.GetLastWin32Error();
        using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "label.exe"), root[..2] + " " + label)
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden
        });
        if (p == null)
            return 1;
        return !p.WaitForExit(30000) ? 1460 /* ERROR_TIMEOUT */ : p.ExitCode == 0 ? 0 : 5;
    }

    public DriveOutcome FormatDialog(IntPtr owner, string root) =>
        SHFormatDrive(owner, (uint)(root[0] - 'A'), 0xFFFF /* format par défaut */, 0) switch
        {
            0xFFFFFFFE => DriveOutcome.Cancelled,
            0xFFFFFFFF or 0xFFFFFFFD => DriveOutcome.Failed,
            _ => DriveOutcome.Done
        };

    // Par le shell : dfrgui et cleanmgr demandent eux-mêmes leur élévation.
    public void Launch(string systemProgram, string arguments)
    {
        using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, systemProgram),
            arguments)
        {
            UseShellExecute = true
        });
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NetResource
    {
        public uint Scope, Type, DisplayType, Usage; public string? LocalName, RemoteName, Comment, Provider;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ConnectDialogInfo
    {
        public uint Size; public IntPtr Owner, Resource; public uint Flags, Device;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DisconnectDialogInfo
    {
        public uint Size; public IntPtr Owner; public string? LocalName, RemoteName; public uint Flags;
    }
    const uint RESOURCETYPE_DISK = 1, DISC_UPDATE_PROFILE = 1;

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)] static extern int WNetConnectionDialog1W(ref ConnectDialogInfo info);
    [DllImport("mpr.dll", CharSet = CharSet.Unicode)] static extern int WNetDisconnectDialog1W(ref DisconnectDialogInfo info);

    public int DisconnectDialog(IntPtr owner, string local)
    {
        var info = new DisconnectDialogInfo
        {
            Size = (uint)Marshal.SizeOf<DisconnectDialogInfo>(),
            Owner = owner,
            LocalName = local,
            Flags = DISC_UPDATE_PROFILE
        };
        return WNetDisconnectDialog1W(ref info);
    }

    public int ConnectDialog(IntPtr owner, string? remote, out string? root)
    {
        root = null;
        var resource = Marshal.AllocHGlobal(Marshal.SizeOf<NetResource>());
        Marshal.StructureToPtr(new NetResource { Type = RESOURCETYPE_DISK, RemoteName = string.IsNullOrWhiteSpace(remote) ? null : remote },
            resource, false);
        try
        {
            var info = new ConnectDialogInfo { Size = (uint)Marshal.SizeOf<ConnectDialogInfo>(), Owner = owner, Resource = resource };
            int code = WNetConnectionDialog1W(ref info);
            if (code == 0 && info.Device is >= 1 and <= 26)
                root = (char)('A' + info.Device - 1) + @":\";
            return code;
        }
        finally
        {
            Marshal.DestroyStructure<NetResource>(resource);
            Marshal.FreeHGlobal(resource);
        }
    }
}
