// C# 12 / AudioDeviceName.cs / Lit la seule propriété « nom convivial » d'un périphérique. MMDevice.FriendlyName de NAudio
// énumère tout le magasin de propriétés (mesuré : environ 100 ms par périphérique, à chaque lecture).
using System;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
namespace PanneauxGlass;

internal static class AudioDeviceName
{
    [StructLayout(LayoutKind.Sequential)]
    struct Key
    {
        public Guid Format; public int Id;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Variant
    {
        public ushort Type, R1, R2, R3; public IntPtr Data, Extra;
    }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumerator
    {
        void EnumAudioEndpoints();
        void GetDefaultAudioEndpoint();
        void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice device);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice
    {
        void Activate();
        void OpenPropertyStore(int access, out IStore store);
    }
    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IStore
    {
        void GetCount();
        void GetAt();
        void GetValue(ref Key key, out Variant value);
    }
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref Variant value);
    static readonly Guid EnumeratorClass = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    internal static readonly Guid Format = new("a45c254e-df1c-4efd-8020-67d146a850e0");
    internal const int Id = 14;

    // Nom convivial (14) ou description (2) : les deux changent quand on renomme un périphérique.
    internal static bool IsNameKey(Guid format, int id) => format == Format && id is Id or 2;

    internal static string Of(MMDevice device)
    {
        try
        {
            var enumerator = (IEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(EnumeratorClass)!)!;
            enumerator.GetDevice(device.ID, out var native);
            native.OpenPropertyStore(0, out var store);
            var key = new Key { Format = Format, Id = Id };
            store.GetValue(ref key, out var value);
            try
            {
                if (value.Type == 31) // VT_LPWSTR
                    return Marshal.PtrToStringUni(value.Data) ?? "";
            }
            finally
            {
                PropVariantClear(ref value);
                Marshal.ReleaseComObject(store);
                Marshal.ReleaseComObject(native);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // Lecture directe refusée : on retombe sur NAudio ci-dessous.
        }
        return device.FriendlyName;
    }
}
