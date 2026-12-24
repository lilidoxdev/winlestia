// language: C# 12, file: JumpListReader.cs, target: Windows 11 / .NET 8. Lecture des listes de raccourcis natives (CustomDestinations) :
// catégories personnalisées (« Lancés récemment »), tâches, récents/fréquents. AutomaticDestinations : à faire plus tard.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace PanneauxGlass;

internal sealed record JumpItem(string Title, string Target, string Arguments, string Directory, bool Separator);
// Kind : 0 personnalisée (nom du fichier), 1 récents/fréquents, 2 tâches (nom vide : traduit par le frontend).
internal sealed record JumpCategory(string Name, int Kind, JumpItem[] Items);

internal static class JumpListReader
{
    internal const int MaxItems = 10;
    static readonly byte[] LinkHeader = { 0x4C, 0, 0, 0, 0x01, 0x14, 0x02, 0 };
    static readonly byte[] Footer = { 0xAB, 0xFB, 0xBF, 0xBA };
    const int ClsidSize = 16;

    // CRC-64 des jump lists : polynôme 0x92C64265D32139A4 (réfléchi), init tout à 1, xorout 0, sur l'AUMID en majuscules UTF-16LE.
    // Vérifié : « Valve.Steam.Client » → d356105fac5527ef.
    static readonly ulong[] Table = BuildTable();
    static ulong[] BuildTable()
    {
        var table = new ulong[256];
        for (uint i = 0; i < 256; i++)
        {
            ulong c = i;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? (c >> 1) ^ 0x92C64265D32139A4UL : c >> 1;
            table[i] = c;
        }
        return table;
    }
    internal static string AppIdHash(string aumid)
    {
        ulong crc = ulong.MaxValue;
        foreach (byte b in Encoding.Unicode.GetBytes(aumid.ToUpperInvariant()))
            crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc.ToString("x16");
    }

    static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows",
        "Recent", "CustomDestinations");

    // Découpe pure du fichier : (type, nom, entrées ShellLink sérialisées) par catégorie.
    internal sealed record RawCategory(int Kind, string Name, List<byte[]> Entries);
    internal static List<RawCategory> Split(byte[] data)
    {
        var result = new List<RawCategory>();
        int pos = 12;
        while (pos + 8 <= data.Length)
        {
            int end = IndexOf(data, Footer, pos);
            if (end < 0)
                end = data.Length;
            int at = pos;
            int kind = BitConverter.ToInt32(data, at);
            at += 4;
            string name = "";
            if (kind == 0)
            {
                if (at + 2 > end)
                    break;
                int chars = BitConverter.ToUInt16(data, at);
                at += 2;
                if (at + chars * 2 > end)
                    break;
                name = Encoding.Unicode.GetString(data, at, chars * 2);
                at += chars * 2;
            }
            if (at + 4 > end)
                break;
            at += 4; // nombre d'entrées déclaré : les bornes réelles viennent des en-têtes ShellLink
            var starts = new List<int>();
            for (int p = IndexOf(data, LinkHeader, at); p >= 0 && p < end; p = IndexOf(data, LinkHeader, p + LinkHeader.Length))
                starts.Add(p);
            var entries = new List<byte[]>();
            for (int i = 0; i < starts.Count; i++)
            {
                int stop = i + 1 < starts.Count ? starts[i + 1] - ClsidSize : end;
                if (stop > starts[i])
                    entries.Add(data[starts[i]..stop]);
            }
            result.Add(new(kind, name, entries));
            pos = end + Footer.Length;
        }
        return result;
    }
    static int IndexOf(byte[] data, byte[] pattern, int from)
    {
        if (from < 0 || from > data.Length)
            return -1;
        int i = data.AsSpan(from).IndexOf(pattern);
        return i < 0 ? -1 : from + i;
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    class ShellLinkObject
    {
    }
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW
    {
        [PreserveSig] int GetPath([MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr data, uint flags);
        [PreserveSig] int GetIDList(out IntPtr pidl);
        [PreserveSig] int SetIDList(IntPtr pidl);
        [PreserveSig] int GetDescription([MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int max);
        [PreserveSig] int SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        [PreserveSig] int GetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int max);
        [PreserveSig] int SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        [PreserveSig] int GetArguments([MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int max);
    }
    [ComImport, Guid("00000109-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPersistStream
    {
        [PreserveSig] int GetClassID(out Guid id);
        [PreserveSig] int IsDirty();
        [PreserveSig] int Load(IStream stream);
    }
    [StructLayout(LayoutKind.Sequential, Size = 24)]
    struct PropVariant
    {
        public ushort Type, R1, R2, R3; public IntPtr A, B;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct PropKey
    {
        public Guid Format; public uint Id;
    }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropKey key);
        [PreserveSig] int GetValue(ref PropKey key, out PropVariant value);
        [PreserveSig] int SetValue(ref PropKey key, ref PropVariant value);
        [PreserveSig] int Commit();
    }
    [DllImport("shlwapi.dll")] static extern IntPtr SHCreateMemStream(byte[] data, uint size);
    [DllImport("propsys.dll", CharSet = CharSet.Unicode)]
    static extern int PropVariantToStringAlloc(ref PropVariant value,
        out IntPtr text);
    [DllImport("propsys.dll")] static extern int PropVariantToBoolean(ref PropVariant value, out bool result);
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant value);

    static JumpItem? Load(byte[] entry)
    {
        IntPtr raw = SHCreateMemStream(entry, (uint)entry.Length);
        if (raw == IntPtr.Zero)
            return null;
        object? link = null, stream = null;
        try
        {
            stream = Marshal.GetObjectForIUnknown(raw);
            link = new ShellLinkObject();
            if (((IPersistStream)link).Load((IStream)stream) != 0)
                return null;
            var sb = new StringBuilder(1024);
            string Get(Func<StringBuilder, int> read)
            {
                sb.Clear();
                return read(sb) == 0 ? sb.ToString() : "";
            }
            var shell = (IShellLinkW)link;
            string target = Get(b => shell.GetPath(b, b.Capacity, IntPtr.Zero, 4)), args = Get(b => shell.GetArguments(b, b.Capacity));
            string dir = Get(b => shell.GetWorkingDirectory(b, b.Capacity)), description = Get(b => shell.GetDescription(b, b.Capacity));
            string title = "";
            bool separator = false;
            if (link is IPropertyStore store)
            {
                title = ReadString(store, new Guid("F29F85E0-4FF9-1068-AB91-08002B27B3D9"), 2);
                var key = new PropKey { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 6 };
                if (store.GetValue(ref key, out var flag) == 0)
                {
                    try
                    {
                        separator = PropVariantToBoolean(ref flag, out bool yes) == 0 && yes;
                    }
                    finally { PropVariantClear(ref flag); }
                }
            }
            if (separator)
                return new("", "", "", "", true);
            if (title.Length == 0)
                title = description;
            if (title.Length == 0 && target.Length > 0)
                title = Path.GetFileNameWithoutExtension(target);
            if (title.Length == 0 || target.Length == 0 && args.Length == 0)
                return null;
            return new(title, Environment.ExpandEnvironmentVariables(target), args, Environment.ExpandEnvironmentVariables(dir), false);
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            if (link != null)
                Marshal.ReleaseComObject(link);
            if (stream != null)
                Marshal.ReleaseComObject(stream);
            Marshal.Release(raw);
        }
    }
    static string ReadString(IPropertyStore store, Guid format, uint id)
    {
        var key = new PropKey { Format = format, Id = id };
        if (store.GetValue(ref key, out var value) != 0)
            return "";
        try
        {
            if (value.Type != 31 || PropVariantToStringAlloc(ref value, out IntPtr text) != 0 || text == IntPtr.Zero)
                return "";
            try
            {
                return Marshal.PtrToStringUni(text) ?? "";
            }
            finally { Marshal.FreeCoTaskMem(text); }
        }
        finally { PropVariantClear(ref value); }
    }

    const long MaxFileBytes = 4 * 1024 * 1024;
    static byte[]? ReadFile(string file)
    {
        for (int attempt = 0; attempt < 2; attempt++)
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (stream.Length > MaxFileBytes)
                    return null;
                var data = new byte[stream.Length];
                stream.ReadExactly(data);
                return data;
            }
            catch (IOException) when (attempt == 0)
            {
                System.Threading.Thread.Sleep(50);
            }
            catch (Exception)
            {
                return null;
            }
        return null;
    }

    // Le COM des ShellLink veut un thread STA : un thread court par lot, aucun coût au repos.
    internal static JumpCategory[] Parse(byte[] data)
    {
        JumpCategory[] result = Array.Empty<JumpCategory>();
        var thread = new System.Threading.Thread(() =>
        {
            try
            {
                result = ParseCore(data);
            }
            catch (Exception) { }
        })
        {
            IsBackground = true,
            Name = "JumpListSta"
        };
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
        thread.Join();
        return result;
    }

    static JumpCategory[] ParseCore(byte[] data)
    {
        var result = new List<JumpCategory>();
        foreach (var raw in Split(data))
        {
            var items = new List<JumpItem>();
            foreach (var entry in raw.Entries)
            {
                var item = Load(entry);
                if (item == null || item.Separator && (items.Count == 0 || items[^1].Separator))
                    continue;
                if (!item.Separator && items.Count(i => !i.Separator) >= MaxItems)
                    break;
                items.Add(item);
            }
            while (items.Count > 0 && items[^1].Separator)
                items.RemoveAt(items.Count - 1);
            if (items.Count == 0)
                continue;
            string name = raw.Name.StartsWith('@') ? WindowIdentity.LoadIndirect(raw.Name) : raw.Name;
            result.Add(new(name, raw.Kind, items.ToArray()));
        }
        return result.ToArray();
    }

    sealed record Parsed(DateTime Stamp, JumpCategory[] Categories);
    sealed record Lookup(string File, DateTime At);
    static readonly object gate = new();
    static readonly Dictionary<string, Parsed> files = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, Lookup> lookups = new(StringComparer.OrdinalIgnoreCase);
    // exécutable visé par un raccourci → fichier ; reconstruit au plus une fois par minute, seulement quand l'AUMID ne suffit pas.
    static Dictionary<string, string> byExe = new(StringComparer.OrdinalIgnoreCase);
    static DateTime byExeAt = DateTime.MinValue;

    static JumpCategory[] Cached(string file)
    {
        DateTime stamp;
        try
        {
            stamp = File.GetLastWriteTimeUtc(file);
        }
        catch { return Array.Empty<JumpCategory>(); }
        lock (gate)
            if (files.TryGetValue(file, out var hit) && hit.Stamp == stamp)
                return hit.Categories;
        var data = ReadFile(file);
        var categories = data == null ? Array.Empty<JumpCategory>() : Parse(data);
        lock (gate)
            files[file] = new(stamp, categories);
        return categories;
    }

    static bool scanning;
    // Le balayage de tous les fichiers tourne en arrière-plan ; vide tant qu'il n'est pas fini, puis mis en cache (au plus une fois par
    // minute).
    static string FindByExe(string exe)
    {
        bool rebuild;
        lock (gate)
        {
            rebuild = !scanning && DateTime.UtcNow - byExeAt > TimeSpan.FromMinutes(1);
            if (rebuild)
            {
                byExeAt = DateTime.UtcNow;
                scanning = true;
            }
        }
        if (rebuild)
            System.Threading.Tasks.Task.Run(() =>
            {
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    foreach (string file in Directory.EnumerateFiles(Folder, "*.customDestinations-ms"))
                        foreach (var category in Cached(file))
                            foreach (var item in category.Items)
                                if (item.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                                    map.TryAdd(item.Target, file);
                }
                catch (Exception) { }
                lock (gate)
                {
                    byExe = map;
                    byExeAt = DateTime.UtcNow;
                    scanning = false;
                }
            });
        lock (gate)
            return byExe.GetValueOrDefault(exe) ?? "";
    }

    // Listes de l'application : fichier de l'AppId (hash de l'AUMID), à défaut fichier dont un raccourci vise l'exécutable.
    internal static JumpCategory[] For(string aumid, string exe)
    {
        try
        {
            string key = aumid + "|" + exe, file = "";
            bool known;
            lock (gate)
            {
                known = lookups.TryGetValue(key, out var seen) && (seen.File.Length > 0
                    || DateTime.UtcNow - seen.At < TimeSpan.FromSeconds(30));
                file = known ? lookups[key].File : "";
            }
            if (!known)
            {
                if (aumid.Length > 0)
                {
                    string candidate = Path.Combine(Folder, AppIdHash(aumid) + ".customDestinations-ms");
                    if (File.Exists(candidate))
                        file = candidate;
                }
                if (file.Length == 0 && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && Path.IsPathRooted(exe))
                    file = FindByExe(exe);
                lock (gate)
                    lookups[key] = new(file, DateTime.UtcNow);
            }
            return file.Length == 0 || !File.Exists(file) ? Array.Empty<JumpCategory>() : Cached(file);
        }
        catch (Exception)
        {
            return Array.Empty<JumpCategory>();
        }
    }
}
