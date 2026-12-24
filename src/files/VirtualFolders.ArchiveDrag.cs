// Glisser le contenu d'une archive sans l'extraire d'abord : fichiers virtuels décrits au shell (FileGroupDescriptorW) puis lus à la
// demande (FileContents), copie en arrière-plan par la cible (IDataObjectAsyncCapability), et format privé signé pour nos fenêtres.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ComIDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace WinlestiaFiles;

// Contenu du format privé. Rien n'est cru sur parole : signature propre au processus, puis chaque champ revérifié.
internal sealed record ArchiveDrop(string Zip, string Base, IReadOnlyList<string> Picks)
{
    internal const string FormatName = "Winlestia.Files.ArchiveDrop.1";
    internal const int MaxBytes = 64 << 20;
    const int Head = 4 + 32;
    // Une seule instance sert toutes les fenêtres : un autre programme ne peut pas fabriquer un dépôt valable, ni nous faire toucher
    // un chemin réseau de son choix.
    static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);

    sealed record Wire(string? Zip, string? Base, string?[]? Picks);

    // longueur du JSON, signature, JSON : un HGLOBAL peut être plus grand que demandé.
    internal byte[] Encode()
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(new Wire(Zip, Base, Picks.ToArray()));
        var data = new byte[Head + json.Length];
        BitConverter.TryWriteBytes(data, json.Length);
        HMACSHA256.HashData(Key, json).CopyTo(data, 4);
        json.CopyTo(data, Head);
        return data;
    }

    // null = falsifié, abîmé ou devenu faux.
    internal static ArchiveDrop? Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length is <= Head or > MaxBytes)
            return null;
        int length = BitConverter.ToInt32(data);
        if (length <= 0 || length > data.Length - Head)
            return null;
        var json = data.Slice(Head, length);
        if (!CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(Key, json), data.Slice(4, 32)))
            return null;
        try
        {
            return JsonSerializer.Deserialize<Wire>(json) is { Zip: { } zip, Base: { } inner, Picks: { } picks }
                && picks.All(p => p != null) && Valid(zip, inner, picks!) ? new ArchiveDrop(zip, inner, picks!) : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or ArgumentException or NotSupportedException) { return null; }
    }

    static bool Valid(string zip, string inner, string[] picks)
    {
        if (!Path.IsPathFullyQualified(zip) || zip.StartsWith(@"\\?\", StringComparison.Ordinal)
            || zip.StartsWith(@"\\.\", StringComparison.Ordinal) || zip.IndexOf(':', 2) >= 0 || Path.GetFullPath(zip) != zip)
            return false;
        if (inner.Length > 0 && ArchiveNames.Normalize(inner) != inner)
            return false;
        if (picks.Length is 0 or > ArchiveListing.HardMaxEntries)
            return false;
        // Enfants directs du dossier affiché, comme toute sélection.
        foreach (string p in picks)
            if (ArchiveNames.Normalize(p) != p || !string.Equals(Path.GetDirectoryName(p), inner, StringComparison.OrdinalIgnoreCase))
                return false;
        return ArchivePath.TrySplit(zip, out var found, out var rest) && rest.Length == 0 && found == zip;
    }
}

// Archive ouverte à la première lecture et refermée dès que la copie finit ; rouverte au besoin, si elle n'a pas changé.
internal sealed class ArchiveSource
{
    readonly string zip;
    readonly (long Size, DateTime Time) stamp;
    ZipArchive? archive;
    long lastUse = Environment.TickCount64;
    internal readonly object Gate = new();
    internal int Generation;

    internal ArchiveSource(string zip, (long, DateTime) stamp)
    {
        this.zip = zip;
        this.stamp = stamp;
    }

    internal static (long, DateTime) Stamp(string zip)
    {
        var info = new FileInfo(zip);
        return (info.Length, info.LastWriteTimeUtc);
    }

    internal TimeSpan IdleFor => TimeSpan.FromMilliseconds(Environment.TickCount64 - Interlocked.Read(ref lastUse));
    internal void Touch() => Interlocked.Exchange(ref lastUse, Environment.TickCount64);

    // Sous Gate.
    internal ZipArchiveEntry Entry(ArchiveEntry planned)
    {
        if (archive == null)
        {
            // Une fois ouverte, l'archive ne peut plus être réécrite (partage en lecture) : ce contrôle suffit.
            var opened = ArchiveListing.OpenZip(zip);
            if (Stamp(zip) != stamp)
            {
                opened.Dispose();
                throw new ArchiveException(ArchiveError.Corrupt);
            }
            archive = opened;
        }
        if (planned.Ordinal < 0 || planned.Ordinal >= archive.Entries.Count || archive.Entries[planned.Ordinal].Length != planned.Size)
            throw new ArchiveException(ArchiveError.Corrupt);
        return archive.Entries[planned.Ordinal];
    }

    internal void Close()
    {
        lock (Gate)
        {
            Generation++;
            archive?.Dispose();
            archive = null;
        }
    }
}

// Flux COM en lecture seule sur une entrée : jamais plus que la taille annoncée, somme de contrôle vérifiée avant de rendre la fin.
[ComVisible(true)]
internal sealed class ArchiveEntryStream : StandardOleMarshalObject, IStream
{
    const int AccessDenied = unchecked((int)0x80030005), ReadFault = unchecked((int)0x8003001E), BadSeek = unchecked((int)0x80030019),
        NotImplemented = unchecked((int)0x80004001);
    readonly ArchiveSource source;
    readonly ArchiveEntry entry;
    Stream? open;
    int generation;
    long position, reached;
    uint crc, expected;
    bool broken;

    internal ArchiveEntryStream(ArchiveSource source, ArchiveEntry entry)
    {
        this.source = source;
        this.entry = entry;
    }

    public void Read(byte[] pv, int cb, IntPtr pcbRead)
    {
        int n = 0;
        if (pcbRead != IntPtr.Zero)
            Marshal.WriteInt32(pcbRead, 0);
        lock (source.Gate)
        {
            source.Touch();
            if (broken)
                throw new COMException(null, ReadFault);
            try
            {
                n = Fill(pv.AsSpan(0, Math.Min(cb, pv.Length)));
            }
            catch (Exception ex) when (ex is InvalidDataException or ArchiveException)
            {
                broken = true;
                Drop();
                throw new COMException(ex.Message, ReadFault);
            }
        }
        if (pcbRead != IntPtr.Zero)
            Marshal.WriteInt32(pcbRead, n);
    }

    int Fill(Span<byte> buffer)
    {
        int want = (int)Math.Min(buffer.Length, Math.Max(0, entry.Size - position));
        if (want == 0)
            return 0;
        if (open == null || generation != source.Generation || reached > position)
        {
            Drop();
            var e = source.Entry(entry);
            generation = source.Generation;
            expected = e.Crc32;
            open = e.Open();
            reached = 0;
            crc = 0xFFFFFFFF;
        }
        Span<byte> skipped = stackalloc byte[reached < position ? 4096 : 0];
        while (reached < position)
            Next(skipped[..(int)Math.Min(skipped.Length, position - reached)]);
        for (int done = 0; done < want;)
            done += Next(buffer[done..want]);
        position += want;
        return want;
    }

    int Next(Span<byte> buffer)
    {
        int n = open!.Read(buffer);
        if (n == 0)
            throw new ArchiveException(ArchiveError.Corrupt);       // plus court qu'annoncé
        crc = ArchiveExtractor.Crc(crc, buffer[..n]);
        reached += n;
        if (reached == entry.Size && (~crc != expected || open.ReadByte() >= 0))
            throw new ArchiveException(ArchiveError.Corrupt);
        return n;
    }

    void Drop()
    {
        open?.Dispose();
        open = null;
    }

    public void Seek(long dlibMove, int dwOrigin, IntPtr plibNewPosition)
    {
        lock (source.Gate)
        {
            long from = dwOrigin switch
            {
                0 => 0,
                1 => position,
                2 => entry.Size,
                _ => throw new COMException(null, BadSeek)
            };
            if (dlibMove < -from || dlibMove > long.MaxValue - from)
                throw new COMException(null, BadSeek);
            position = from + dlibMove;
            if (plibNewPosition != IntPtr.Zero)
                Marshal.WriteInt64(plibNewPosition, position);
        }
    }

    public void CopyTo(IStream pstm, long cb, IntPtr pcbRead, IntPtr pcbWritten)
    {
        var buffer = new byte[81920];
        IntPtr count = Marshal.AllocCoTaskMem(4);
        long total = 0;
        try
        {
            while (total < cb)
            {
                Read(buffer, (int)Math.Min(buffer.Length, cb - total), count);
                int n = Marshal.ReadInt32(count);
                if (n == 0)
                    break;
                pstm.Write(buffer, n, IntPtr.Zero);
                total += n;
            }
        }
        finally { Marshal.FreeCoTaskMem(count); }
        if (pcbRead != IntPtr.Zero)
            Marshal.WriteInt64(pcbRead, total);
        if (pcbWritten != IntPtr.Zero)
            Marshal.WriteInt64(pcbWritten, total);
    }

    public void Stat(out STATSTG pstatstg, int grfStatFlag) => pstatstg = new STATSTG
    {
        type = 2 /* STGTY_STREAM */,
        cbSize = entry.Size,
        mtime = ArchiveDataObject.Time(entry.Modified),
        pwcsName = (grfStatFlag & 1) != 0 ? null! : entry.Name
    };

    public void Write(byte[] pv, int cb, IntPtr pcbWritten) => throw new COMException(null, AccessDenied);
    public void SetSize(long libNewSize) => throw new COMException(null, AccessDenied);
    public void Commit(int grfCommitFlags)
    {
    }
    public void Revert() => throw new COMException(null, NotImplemented);
    public void LockRegion(long libOffset, long cb, int dwLockType) => throw new COMException(null, NotImplemented);
    public void UnlockRegion(long libOffset, long cb, int dwLockType) => throw new COMException(null, NotImplemented);
    public void Clone(out IStream ppstm) => throw new COMException(null, NotImplemented);
}

[ComImport, Guid("3D8B0590-F691-11d2-8EA9-006097DF5BD4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDataObjectAsyncCapability
{
    [PreserveSig] int SetAsyncMode(int doAsync);
    [PreserveSig] int GetAsyncMode(out int isAsync);
    [PreserveSig] int StartOperation(IntPtr reserved);
    [PreserveSig] int InOperation(out int inOperation);
    [PreserveSig] int EndOperation(int result, IntPtr reserved, uint effects);
}

[ComVisible(true)]
internal sealed class ArchiveDataObject : ComIDataObject, IDataObjectAsyncCapability
{
    internal const int DescriptorSize = 592, NameOffset = 72, MaxName = 259;
    const int BadFormat = unchecked((int)0x80040064), BadIndex = unchecked((int)0x80040068), NoAdvise = unchecked((int)0x80040003),
        NotImplemented = unchecked((int)0x80004001), OutOfMemory = unchecked((int)0x8007000E);
    const int MaxForeign = 64;
    // Cible disparue sans prévenir : au-delà, l'archive est libérée (elle se rouvre si la lecture reprend).
    static readonly TimeSpan Abandoned = TimeSpan.FromMinutes(10);

    internal static readonly short Descriptors = Format("FileGroupDescriptorW"), Contents = Format("FileContents"),
        ZoneId = Format("ZoneIdentifier"), Preferred = Format("Preferred DropEffect"), Private = Format(ArchiveDrop.FormatName);

    readonly List<(ArchiveEntry Entry, string Relative)> items;
    readonly ArchiveSource source;
    readonly Dictionary<short, Func<byte[]>> own = new();
    // Ce que le shell et la cible déposent sur l'objet (image du glisser, description, effet réalisé...).
    readonly List<(FORMATETC Format, STGMEDIUM Medium)> foreign = new();
    bool async = true;
    Timer? watch;

    // Vrai au début de la copie en arrière-plan par la cible, faux à la fin (y compris abandon).
    internal Action<bool>? Operation;
    internal bool Busy => Volatile.Read(ref watch) != null;

    internal ArchiveDataObject(ExtractPlan plan, (long, DateTime) stamp, ArchiveDrop drop)
    {
        items = plan.Items;
        source = new ArchiveSource(plan.Zip, stamp);
        own[Descriptors] = () => Describe(items);
        own[Preferred] = () => BitConverter.GetBytes(1);        // DROPEFFECT_COPY
        own[Private] = drop.Encode;
        if (Zone.Read(plan.Zip) is { } mark)
        {
            // Un DWORD par élément : le shell actuel indexe ce tableau sans en vérifier la taille (un seul DWORD, comme le dit la
            // documentation, le fait lire hors limites et planter). Les anciens lecteurs prennent le premier.
            int zone = Zone.Id(mark);
            own[ZoneId] = () => MemoryMarshal.AsBytes(Enumerable.Repeat(zone, items.Count).ToArray().AsSpan()).ToArray();
        }
    }

    // Un nom trop long pour un descripteur ne serait pas copié : mieux vaut refuser que perdre un fichier en silence.
    internal static bool Fits(ExtractPlan plan) => plan.Items.TrueForAll(i => i.Relative.Length <= MaxName);

    internal static FILETIME Time(DateTime local)
    {
        long t = local.Year < 1602 ? 0 : local.ToFileTimeUtc();
        return new FILETIME { dwLowDateTime = (int)t, dwHighDateTime = (int)(t >> 32) };
    }

    // FILEGROUPDESCRIPTORW : cItems puis les FILEDESCRIPTORW (592 octets), noms relatifs déjà assainis.
    internal static byte[] Describe(IReadOnlyList<(ArchiveEntry Entry, string Relative)> items)
    {
        var data = new byte[4 + items.Count * DescriptorSize];
        BitConverter.TryWriteBytes(data, items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            var (entry, relative) = items[i];
            var d = data.AsSpan(4 + i * DescriptorSize, DescriptorSize);
            const uint attributes = 0x4, written = 0x20, size = 0x40, progress = 0x4000, unicode = 0x80000000;
            BitConverter.TryWriteBytes(d, attributes | written | progress | unicode | (entry.IsDir ? 0 : size));
            BitConverter.TryWriteBytes(d[36..], (int)(entry.IsDir ? FileAttributes.Directory : FileAttributes.Normal));
            var time = Time(entry.Modified);
            BitConverter.TryWriteBytes(d[56..], time.dwLowDateTime);
            BitConverter.TryWriteBytes(d[60..], time.dwHighDateTime);
            BitConverter.TryWriteBytes(d[64..], (int)(entry.Size >> 32));
            BitConverter.TryWriteBytes(d[68..], (int)entry.Size);
            Encoding.Unicode.GetBytes(relative, d[NameOffset..^2]);
        }
        return data;
    }

    // ---- IDataObject -----------------------------------------------------------------------------------------

    public int QueryGetData(ref FORMATETC format)
    {
        var f = format;
        if (own.ContainsKey(f.cfFormat))
            return (f.tymed & TYMED.TYMED_HGLOBAL) != 0 ? 0 : BadFormat;
        if (f.cfFormat == Contents)
            return (f.tymed & TYMED.TYMED_ISTREAM) != 0 ? 0 : BadFormat;
        lock (foreign)
            return foreign.Exists(x => Same(x.Format, f)) ? 0 : BadFormat;
    }

    public void GetData(ref FORMATETC format, out STGMEDIUM medium)
    {
        var f = format;
        medium = default;
        int hr = QueryGetData(ref f);
        if (hr != 0)
            throw new COMException(null, hr);
        source.Touch();
        if (own.TryGetValue(f.cfFormat, out var bytes))
        {
            medium.tymed = TYMED.TYMED_HGLOBAL;
            medium.unionmember = Global(bytes());
            return;
        }
        if (f.cfFormat == Contents)
        {
            int index = f.lindex == -1 && items.Count == 1 ? 0 : f.lindex;
            if (index < 0 || index >= items.Count || items[index].Entry.IsDir)
                throw new COMException(null, BadIndex);
            medium.tymed = TYMED.TYMED_ISTREAM;
            medium.unionmember = Background(new ArchiveEntryStream(source, items[index].Entry));
            return;
        }
        lock (foreign)
        {
            int at = foreign.FindIndex(x => Same(x.Format, f));
            if (at < 0)
                throw new COMException(null, BadFormat);
            var stored = foreign[at].Medium;
            Marshal.ThrowExceptionForHR(CopyStgMedium(ref stored, out medium));
        }
    }

    public void SetData(ref FORMATETC format, ref STGMEDIUM medium, bool release)
    {
        var f = format;
        if (own.ContainsKey(f.cfFormat) || f.cfFormat == Contents)
            throw new COMException(null, BadFormat);         // ce que nous décrivons ne se remplace pas
        lock (foreign)
        {
            int at = foreign.FindIndex(x => Same(x.Format, f));
            if (at < 0 && foreign.Count >= MaxForeign)
                throw new COMException(null, OutOfMemory);
            STGMEDIUM kept = medium;
            if (!release)
                Marshal.ThrowExceptionForHR(CopyStgMedium(ref medium, out kept));
            if (at >= 0)
            {
                var old = foreign[at].Medium;
                ReleaseStgMedium(ref old);
                foreign.RemoveAt(at);
            }
            foreign.Add((f, kept));
        }
    }

    static bool Same(FORMATETC a, FORMATETC b) => a.cfFormat == b.cfFormat && a.lindex == b.lindex && a.dwAspect == b.dwAspect
        && (a.tymed & b.tymed) != 0;

    public IEnumFORMATETC EnumFormatEtc(DATADIR direction)
    {
        if (direction != DATADIR.DATADIR_GET)
            throw new COMException(null, NotImplemented);
        var list = own.Keys.Select(k => Etc(k, TYMED.TYMED_HGLOBAL)).Append(Etc(Contents, TYMED.TYMED_ISTREAM)).ToList();
        lock (foreign)
            list.AddRange(foreign.Select(x => x.Format));
        Marshal.ThrowExceptionForHR(SHCreateStdEnumFmtEtc((uint)list.Count, list.ToArray(), out var formats));
        return formats;
    }

    internal static FORMATETC Etc(short format, TYMED tymed, int index = -1) => new()
    {
        cfFormat = format,
        dwAspect = DVASPECT.DVASPECT_CONTENT,
        lindex = index,
        tymed = tymed
    };

    public void GetDataHere(ref FORMATETC format, ref STGMEDIUM medium) => throw new COMException(null, NotImplemented);

    public int GetCanonicalFormatEtc(ref FORMATETC formatIn, out FORMATETC formatOut)
    {
        formatOut = formatIn;
        formatOut.ptd = IntPtr.Zero;
        return 0x00040130;         // DATA_S_SAMEFORMATETC
    }

    public int DAdvise(ref FORMATETC pFormatetc, ADVF advf, IAdviseSink adviseSink, out int connection)
    {
        connection = 0;
        return NoAdvise;
    }

    public void DUnadvise(int connection) => throw new COMException(null, NoAdvise);

    public int EnumDAdvise(out IEnumSTATDATA? enumAdvise)
    {
        enumAdvise = null;
        return NoAdvise;
    }

    // ---- IDataObjectAsyncCapability --------------------------------------------------------------------------

    public int SetAsyncMode(int doAsync)
    {
        async = doAsync != 0;
        return 0;
    }

    public int GetAsyncMode(out int isAsync)
    {
        isAsync = async ? 1 : 0;
        return 0;
    }

    public int StartOperation(IntPtr reserved)
    {
        source.Touch();
        var timer = new Timer(_ =>
        {
            if (source.IdleFor > Abandoned)
                Finish();
        });
        if (Interlocked.CompareExchange(ref watch, timer, null) != null)
        {
            timer.Dispose();
            return 0;
        }
        timer.Change(60_000, 60_000);
        Operation?.Invoke(true);
        return 0;
    }

    public int InOperation(out int inOperation)
    {
        inOperation = Busy ? 1 : 0;
        return 0;
    }

    public int EndOperation(int result, IntPtr reserved, uint effects)
    {
        Finish();
        return 0;
    }

    void Finish()
    {
        if (Interlocked.Exchange(ref watch, null) is not { } timer)
            return;
        timer.Dispose();
        Close();
        Operation?.Invoke(false);
    }

    // Libère l'archive et ce que le shell a déposé ; un flux encore lu rouvre l'archive de lui-même.
    internal void Close()
    {
        source.Close();
        lock (foreign)
        {
            foreach (var (_, medium) in foreign)
            {
                var m = medium;
                ReleaseStgMedium(ref m);
            }
            foreign.Clear();
        }
    }

    // ---- interop ---------------------------------------------------------------------------------------------

    // Octets d'un format HGLOBAL d'un objet quelconque ; null = absent ou plus gros que max.
    internal static byte[]? ReadGlobal(ComIDataObject data, short format, int max)
    {
        var f = Etc(format, TYMED.TYMED_HGLOBAL);
        try
        {
            if (data.QueryGetData(ref f) != 0)
                return null;
            data.GetData(ref f, out var medium);
            try
            {
                long size = medium.tymed == TYMED.TYMED_HGLOBAL ? (long)GlobalSize(medium.unionmember) : 0;
                if (size <= 0 || size > max)
                    return null;
                IntPtr p = GlobalLock(medium.unionmember);
                if (p == IntPtr.Zero)
                    return null;
                var bytes = new byte[size];
                Marshal.Copy(p, bytes, 0, bytes.Length);
                GlobalUnlock(medium.unionmember);
                return bytes;
            }
            finally { ReleaseStgMedium(ref medium); }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException or NotImplementedException)
        {
            return null;
        }
    }

    static IntPtr Global(byte[] bytes)
    {
        IntPtr h = GlobalAlloc(0x42 /* GHND */, (nuint)bytes.Length), p = h == IntPtr.Zero ? h : GlobalLock(h);
        if (p == IntPtr.Zero)
            throw new COMException(null, OutOfMemory);
        Marshal.Copy(bytes, 0, p, bytes.Length);
        GlobalUnlock(h);
        return h;
    }

    // Le flux est rattaché à l'appartement multithread : une autre application y lit et décompresse sans passer par le fil d'interface.
    static IntPtr Background(ArchiveEntryStream stream)
    {
        var iid = typeof(IStream).GUID;
        try
        {
            var packed = Task.Run(() =>
            {
                IntPtr p = Marshal.GetComInterfaceForObject(stream, typeof(IStream));
                try
                {
                    Marshal.ThrowExceptionForHR(CreateStreamOnHGlobal(IntPtr.Zero, true, out var s));
                    Marshal.ThrowExceptionForHR(CoMarshalInterface(s, ref iid, p, 0 /* MSHCTX_LOCAL */, IntPtr.Zero, 0));
                    s.Seek(0, 0, IntPtr.Zero);
                    return s;
                }
                finally { Marshal.Release(p); }
            }).GetAwaiter().GetResult();
            Marshal.ThrowExceptionForHR(CoUnmarshalInterface(packed, ref iid, out IntPtr proxy));
            return proxy;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return Marshal.GetComInterfaceForObject(stream, typeof(IStream));
        }
    }

    static short Format(string name) => unchecked((short)RegisterClipboardFormatW(name));

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormatW(string name);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr h);
    [DllImport("kernel32.dll")] static extern nuint GlobalSize(IntPtr h);
    [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref STGMEDIUM medium);
    [DllImport("ole32.dll")] static extern int CreateStreamOnHGlobal(IntPtr h, bool deleteOnRelease, out IStream stream);
    [DllImport("ole32.dll")]
    static extern int CoMarshalInterface(IStream stream, ref Guid iid, IntPtr unknown, uint context, IntPtr reserved, uint flags);
    [DllImport("ole32.dll")] static extern int CoUnmarshalInterface(IStream stream, ref Guid iid, out IntPtr result);
    [DllImport("urlmon.dll")] static extern int CopyStgMedium(ref STGMEDIUM source, out STGMEDIUM copy);
    [DllImport("shell32.dll")]
    static extern int SHCreateStdEnumFmtEtc(uint count, [In] FORMATETC[] formats, out IEnumFORMATETC result);
}
