// Archives .zip, Corbeille et repli Explorateur : uniquement des fichiers temporaires ; aucun processus lancé.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using WinlestiaFiles;
namespace Winlestia.Tests;
public class FilesArchiveTests
{
    static string Zip(TempDir t, string name, params (string Entry, string Text)[] entries)
    {
        string path = t.Combine(name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, text) in entries)
        {
            using var w = new StreamWriter(zip.CreateEntry(entry, CompressionLevel.NoCompression).Open());
            w.Write(text);
        }
        return path;
    }

    static ExtractResult Extract(string zip, string dest, ConflictChoice choice = ConflictChoice.Cancel, ArchiveLimits? limits = null,
        bool confirmed = false) => ArchiveExtractor.Run(ArchiveExtractor.Plan(zip, limits: limits), dest, confirmed, _ => choice);

    [Theory]
    [InlineData("../x")]
    [InlineData(@"a\..\..\x")]
    [InlineData("/abs")]
    [InlineData(@"\\srv\share\x")]
    [InlineData("C:/x")]
    [InlineData("a.txt:flux")]
    [InlineData("CON")]
    [InlineData("d/nul.txt")]
    [InlineData("COM1.tar.gz")]
    [InlineData("fin.")]
    [InlineData("fin ")]
    [InlineData("a*b")]
    public void UnsafeNamesAreRefused(string name) => Assert.Null(ArchiveNames.Normalize(name));

    [Fact]
    public void TraversalNeverLeavesDestination()
    {
        using var t = new TempDir();
        string zip = Zip(t, "a.zip", ("../evil.txt", "x"), ("ok/b.txt", "b"), ("x.txt:ads", "x"), ("NUL", "x"));
        var r = Extract(zip, t.Combine("out", "a"));
        Assert.Equal(1, r.Written);
        Assert.Equal(3, r.Rejected);
        Assert.False(File.Exists(t.Combine("out", "evil.txt")));
        Assert.Equal("b", File.ReadAllText(t.Combine("out", "a", "ok", "b.txt")));
        Assert.Empty(Directory.GetFiles(t.Path, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public void BombsNeedConfirmation()
    {
        using var t = new TempDir();
        string zip = Zip(t, "a.zip", ("a", "1234567890"), ("b", "1234567890"));
        var limits = new ArchiveLimits(Entries: 1);
        var error = Assert.Throws<ArchiveException>(() => Extract(zip, t.Combine("o"), limits: limits));
        Assert.Equal(ArchiveError.Suspicious, error.Kind);
        Assert.False(Directory.Exists(t.Combine("o")));
        Assert.Equal(2, Extract(zip, t.Combine("o"), limits: limits, confirmed: true).Written);
        Assert.True(ArchiveExtractor.Plan(zip, limits: new ArchiveLimits(TotalBytes: 5)).Suspicious);
        Assert.True(ArchiveExtractor.Plan(zip, limits: new ArchiveLimits(Ratio: 0, RatioFloor: 5)).Suspicious);
    }

    [Fact]
    public void ConflictsReplaceSkipKeepBothCancel()
    {
        using var t = new TempDir();
        string zip = Zip(t, "a.zip", ("f.txt", "neuf"));
        string dest = t.Combine("o"), file = t.Combine("o", "f.txt");
        Directory.CreateDirectory(dest);
        File.WriteAllText(file, "vieux");
        Assert.Equal(1, Extract(zip, dest, ConflictChoice.Skip).Skipped);
        Assert.Equal("vieux", File.ReadAllText(file));
        Assert.Throws<OperationCanceledException>(() => Extract(zip, dest, ConflictChoice.Cancel));
        Extract(zip, dest, ConflictChoice.KeepBoth);
        Assert.Equal("neuf", File.ReadAllText(t.Combine("o", "f (2).txt")));
        Extract(zip, dest, ConflictChoice.Replace);
        Assert.Equal("neuf", File.ReadAllText(file));
    }

    [Fact]
    public void CancelledExtractionLeavesNothing()
    {
        using var t = new TempDir();
        string zip = Zip(t, "a.zip", ("f", "x"));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => ArchiveExtractor.Run(ArchiveExtractor.Plan(zip), t.Combine("o"), false,
            _ => ConflictChoice.Skip, null, cts.Token));
        Assert.False(Directory.Exists(t.Combine("o")));
    }

    [Theory]
    [InlineData("...zip", "Archive")]
    [InlineData("..zip", "Archive")]
    [InlineData(".zip", "Archive")]
    [InlineData("....zip", "Archive")]
    [InlineData(" .zip", "Archive")]
    [InlineData("fin. .zip", "fin")]
    [InlineData("CON.zip", "_CON")]
    [InlineData("nul.tar.zip", "_nul.tar")]
    [InlineData("COM1.zip", "_COM1")]
    [InlineData("a?b*.zip", "a_b_")]
    [InlineData("photos.v2.zip", "photos.v2")]
    public void DestinationIsAlwaysADirectChild(string zipName, string expected)
    {
        using var t = new TempDir();
        Assert.Equal(expected, ArchiveNames.FolderName(zipName));
        Assert.Equal(t.Combine("in", expected), ArchiveNames.Destination(t.Combine("in"), zipName));
        Assert.Equal(@"C:\" + expected, ArchiveNames.Destination(@"C:\", zipName));
    }

    [Fact]
    public void DotDotZipExtractsBelowItsFolder()
    {
        using var t = new TempDir();
        Directory.CreateDirectory(t.Combine("p", "q"));
        string zip = Zip(t, @"p\q\...zip", ("f.txt", "x"));
        Extract(zip, ArchiveNames.Destination(t.Combine("p", "q"), zip));
        Assert.True(File.Exists(t.Combine("p", "q", "Archive", "f.txt")));
        Assert.Equal(2, Directory.GetFiles(t.Path, "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public void DeepNamesAreRefusedWithoutBlowingMemory()
    {
        using var t = new TempDir();
        string deep = string.Concat(Enumerable.Repeat("a/", 32_000));
        var entries = Enumerable.Range(0, 20).Select(i => (deep + i, "x")).Append(("ok/b.txt", "b")).ToArray();
        string zip = Zip(t, "a.zip", entries);
        long before = GC.GetAllocatedBytesForCurrentThread();
        var listing = ArchiveListing.Read(zip);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 64L << 20);
        Assert.Equal(20, listing.Rejected);
        Assert.Equal(new[] { "ok", @"ok\b.txt" }, listing.Entries.Select(e => e.Path).OrderBy(p => p.Length));
        Assert.NotNull(ArchiveNames.Normalize(string.Join('/', Enumerable.Repeat("a", ArchiveNames.MaxDepth))));
        Assert.Null(ArchiveNames.Normalize(string.Join('/', Enumerable.Repeat("a", ArchiveNames.MaxDepth + 1))));
    }

    [Fact]
    public void ImpliedFoldersAreCapped()
    {
        using var t = new TempDir();
        string zip = Zip(t, "a.zip", ("a/b/1", "x"), ("c/d/2", "x"), ("a/b/3", "x"), ("4", "x"));
        var byCount = ArchiveListing.Read(zip, maxFolders: 3);
        Assert.Equal(1, byCount.Rejected);
        Assert.False(byCount.HasFolder("c"));
        Assert.True(byCount.HasFolder(@"a\b"));
        Assert.Equal(1, ArchiveListing.Read(zip, maxFolderChars: 5).Rejected);
        Assert.Equal(1, ArchiveExtractor.Plan(Zip(t, "b.zip", ("../x", "x"), ("y", "y"))).Rejected);
        Assert.Equal(0, ArchiveListing.Read(zip).Rejected);
    }

    [Fact]
    public void FailureRemovesOnlyWhatThisExtractionCreated()
    {
        using var t = new TempDir();
        string zip = Zip(t, "a.zip", ("new/deep/1.txt", "un"), ("old/2.txt", "deux"), ("old/mine.txt", "neuf"), ("z.txt", "ABCDEFGH"));
        byte[] bytes = File.ReadAllBytes(zip);
        bytes[Encoding.Latin1.GetString(bytes).IndexOf("ABCD", StringComparison.Ordinal)] = (byte)'Z';
        File.WriteAllBytes(zip, bytes);
        Directory.CreateDirectory(t.Combine("o", "old"));
        Directory.CreateDirectory(t.Combine("o", "vide"));
        File.WriteAllText(t.Combine("o", "old", "mine.txt"), "vieux");
        File.WriteAllText(t.Combine("o", "autre.txt"), "autre");
        var journal = new ExtractJournal();
        Assert.Throws<ArchiveException>(() => ArchiveExtractor.Run(ArchiveExtractor.Plan(zip), t.Combine("o"), false,
            _ => ConflictChoice.KeepBoth, null, default, journal));
        Assert.Empty(journal.Replaced);
        Assert.Equal("vieux", File.ReadAllText(t.Combine("o", "old", "mine.txt")));
        Assert.Equal(new[] { "autre.txt", "old", @"old\mine.txt", "vide" }, Tree(t.Combine("o")));

        journal = new ExtractJournal();
        Assert.Throws<ArchiveException>(() => ArchiveExtractor.Run(ArchiveExtractor.Plan(zip), t.Combine("o"), false,
            _ => ConflictChoice.Replace, null, default, journal));
        Assert.Equal(t.Combine("o", "old", "mine.txt"), journal.Replaced.Single());
        Assert.Equal(new[] { "autre.txt", "old", @"old\mine.txt", "vide" }, Tree(t.Combine("o")));
    }

    static IEnumerable<string> Tree(string root) => Directory.GetFileSystemEntries(root, "*", SearchOption.AllDirectories)
        .Select(p => Path.GetRelativePath(root, p)).OrderBy(p => p, StringComparer.Ordinal);

    [Fact]
    public void CancellingMidwayRemovesFilesButKeepsForeignOnes()
    {
        using var t = new TempDir();
        string zip = Zip(t, "a.zip", ("d/1.txt", "un"), ("d/edited.txt", "deux"), ("d/3.txt", "trois"));
        Directory.CreateDirectory(t.Combine("o", "d"));
        File.WriteAllText(t.Combine("o", "d", "3.txt"), "avant");
        var journal = new ExtractJournal();
        Assert.Throws<OperationCanceledException>(() => ArchiveExtractor.Run(ArchiveExtractor.Plan(zip), t.Combine("o"), false, _ =>
        {
            File.WriteAllText(t.Combine("o", "d", "edited.txt"), "modifié par l'utilisateur");
            return ConflictChoice.Cancel;
        }, null, default, journal));
        Assert.Equal(new[] { "d", @"d\3.txt", @"d\edited.txt" }, Tree(t.Combine("o")));
        Assert.Equal("avant", File.ReadAllText(t.Combine("o", "d", "3.txt")));
        Assert.Equal(t.Combine("o", "d", "edited.txt"), journal.Left.Single());
    }

    static void InTempRoot(TempDir t, Action act)
    {
        string real = ArchiveTemp.Root;
        ArchiveTemp.Root = t.Combine("temp");
        try
        {
            act();
        }
        finally
        {
            ArchiveTemp.Release();
            ArchiveTemp.Root = real;
        }
    }

    [Fact]
    public void PurgeSparesActiveInstancesAndRecentFolders()
    {
        using var t = new TempDir();
        InTempRoot(t, () =>
        {
            string mine = ArchiveTemp.NewFolder();
            string Make(string name, bool old)
            {
                string dir = Path.Combine(ArchiveTemp.Root, name), sub = Path.Combine(dir, "x");
                Directory.CreateDirectory(sub);
                File.WriteAllText(Path.Combine(sub, "f.txt"), "x");
                File.SetAttributes(Path.Combine(sub, "f.txt"), FileAttributes.ReadOnly);
                File.WriteAllText(Path.Combine(dir, ArchiveTemp.LockName), "");
                if (old)
                {
                    Directory.SetCreationTimeUtc(sub, DateTime.UtcNow.AddDays(-3));
                    Directory.SetCreationTimeUtc(dir, DateTime.UtcNow.AddDays(-3));
                }
                return dir;
            }
            string dead = Make("dead", true), active = Make("active", true), recent = Make("recent", false);
            using (new FileStream(Path.Combine(active, ArchiveTemp.LockName), FileMode.Open, FileAccess.Write, FileShare.None))
                ArchiveTemp.Clean(TimeSpan.FromDays(1));
            Assert.False(Directory.Exists(dead));
            Assert.True(File.Exists(Path.Combine(active, "x", "f.txt")));
            Assert.True(Directory.Exists(recent));
            ArchiveTemp.Clean(TimeSpan.Zero);
            Assert.False(Directory.Exists(active));
            Assert.True(Directory.Exists(mine));
        });
    }

    [Fact]
    public void DragExtractsSmallSelectionsAndOffersVirtualFilesForLargeOrSlowOnes()
    {
        using var t = new TempDir();
        string small = Zip(t, "a.zip", ("d/f.txt", "x"), ("d/g.txt", "y"));
        string many = Zip(t, "b.zip", Enumerable.Range(0, ArchiveExtractor.MaxDragEntries + 1).Select(i => ("d/" + i, "x")).ToArray());
        string big = t.Combine("c.zip");
        using (var zip = ZipFile.Open(big, ZipArchiveMode.Create))
        using (var s = zip.CreateEntry("big").Open())
            s.Write(new byte[ArchiveExtractor.MaxDragBytes + 1]);
        InTempRoot(t, () =>
        {
            var wait = TimeSpan.FromSeconds(30);
            DragKind Kind(string zip, string pick, TimeSpan budget) => ArchiveExtractor.ForDrag(zip, new[] { pick }, "", budget).Kind;
            string made = ArchiveExtractor.ForDrag(small, new[] { @"d\f.txt" }, "d", wait).Files!.Single();
            Assert.Equal("x", File.ReadAllText(made));
            Assert.Equal(DragKind.Virtual, Kind(many, "d", wait));
            Assert.Equal(DragKind.Virtual, Kind(big, "big", wait));
            Assert.Equal(DragKind.Virtual, Kind(small, "d", TimeSpan.Zero));
            Assert.Equal(DragKind.Empty, Kind(small, "absent", wait));
            Assert.Equal(DragKind.Slow, ArchiveExtractor.ForDrag(small, new[] { "d" }, "", wait, TimeSpan.Zero).Kind);
            Assert.Equal(DragKind.Suspicious, ArchiveExtractor.ForDrag(small, new[] { "d" }, "", wait, wait, new ArchiveLimits(1)).Kind);
        });
    }

    [Fact]
    public void LyingCompressedSizesDoNotHideABomb()
    {
        using var t = new TempDir();
        string path = t.Combine("a.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        using (var s = zip.CreateEntry("zeros").Open())
            s.Write(new byte[1 << 20]);
        var limits = new ArchiveLimits(Ratio: 200, RatioFloor: 1 << 19);
        Assert.True(ArchiveExtractor.Plan(path, limits: limits).Suspicious);
        byte[] bytes = File.ReadAllBytes(path);
        int central = Encoding.Latin1.GetString(bytes).IndexOf("PK\u0001\u0002", StringComparison.Ordinal);
        BitConverter.GetBytes(1 << 20).CopyTo(bytes, central + 20);
        File.WriteAllBytes(path, bytes);
        Assert.True(ArchiveExtractor.Plan(path, limits: limits).Suspicious);
    }

    [Fact]
    public void SymbolicLinkEntriesBecomePlainFiles()
    {
        using var t = new TempDir();
        string path = t.Combine("a.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            var link = zip.CreateEntry("lien");
            link.ExternalAttributes = unchecked((int)0xA1FF0000);
            using (var w = new StreamWriter(link.Open()))
                w.Write("../dehors");
            using (var w = new StreamWriter(zip.CreateEntry("lien/x.txt").Open()))
                w.Write("x");
        }
        Extract(path, t.Combine("o"), ConflictChoice.KeepBoth);
        Assert.False(Directory.Exists(t.Combine("dehors")));
        Assert.All(Directory.GetFileSystemEntries(t.Combine("o"), "*", SearchOption.AllDirectories),
            p => Assert.Equal((FileAttributes)0, File.GetAttributes(p) & FileAttributes.ReparsePoint));
    }

    [Fact]
    public void LegacyNamesUseTheOemCodePage()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("fr-FR");
        try
        {
            using var t = new TempDir();
            string path = t.Combine("a.zip");
            using (var zip = new ZipArchive(File.Create(path), ZipArchiveMode.Create, false, ArchiveNames.Legacy(850)))
                zip.CreateEntry("été/à.txt");
            Assert.Contains(ArchiveListing.Read(path).Entries, e => e.Path == @"été\à.txt");
        }
        finally { CultureInfo.CurrentCulture = culture; }
    }

    [Fact]
    public void DamagedAndEncryptedArchivesAreReported()
    {
        using var t = new TempDir();
        string junk = t.Combine("junk.zip");
        File.WriteAllText(junk, "pas un zip");
        Assert.Equal(ArchiveError.Corrupt, Assert.Throws<ArchiveException>(() => ArchiveListing.Read(junk)).Kind);

        string bad = Zip(t, "crc.zip", ("f", "ABCDEFGH"));
        byte[] bytes = File.ReadAllBytes(bad);
        bytes[Encoding.Latin1.GetString(bytes).IndexOf("ABCD", StringComparison.Ordinal)] = (byte)'Z';
        File.WriteAllBytes(bad, bytes);
        Assert.Equal(ArchiveError.Corrupt, Assert.Throws<ArchiveException>(() => Extract(bad, t.Combine("o"))).Kind);
        Assert.False(Directory.Exists(t.Combine("o")));

        string locked = Zip(t, "enc.zip", ("f", "secret"));
        bytes = File.ReadAllBytes(locked);
        bytes[Encoding.Latin1.GetString(bytes).IndexOf("PK\u0001\u0002", StringComparison.Ordinal) + 8] |= 1;
        File.WriteAllBytes(locked, bytes);
        Assert.Equal(ArchiveError.Encrypted, Assert.Throws<ArchiveException>(() => Extract(locked, t.Combine("p"))).Kind);
    }

    [Fact]
    public void InternetMarkFollowsExtractedFiles()
    {
        using var t = new TempDir();
        string zip = Zip(t, "a.zip", ("setup.exe", "x"));
        Zone.Write(zip, "[ZoneTransfer]\r\nZoneId=3\r\n");
        Extract(zip, t.Combine("o"));
        Assert.Contains("ZoneId=3", Zone.Read(t.Combine("o", "setup.exe")));
        InTempRoot(t, () => Assert.Contains("ZoneId=3", Zone.Read(ArchiveExtractor.ForDrag(zip, new[] { "setup.exe" }, "",
            TimeSpan.FromSeconds(30))!.Files!.Single())));
        // Marque présente mais verrouillée : dans le doute, « Internet ».
        using (new FileStream(zip + ":Zone.Identifier", FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Contains("ZoneId=3", Zone.Read(zip));
        Assert.Null(Zone.Read(Zip(t, "b.zip", ("f", "x"))));
    }

    [Fact]
    public void CompressThenBrowse()
    {
        using var t = new TempDir();
        Directory.CreateDirectory(t.Combine("src", "vide"));
        File.WriteAllText(t.Combine("src", "é.txt"), "x");
        string zip = t.Combine("c.zip");
        ArchiveExtractor.Compress(new[] { t.Combine("src") }, zip);
        var listing = ArchiveListing.Read(zip);
        Assert.True(listing.HasFolder(@"src\vide"));
        Assert.Equal(new[] { "vide", "é.txt" }, listing.Children("src").Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal));
        Assert.True(ArchivePath.TrySplit(Path.Combine(zip, "src"), out var z, out var inner) && z == zip && inner == "src");
        Directory.CreateDirectory(t.Combine("dossier.zip"));
        Assert.False(ArchivePath.TrySplit(t.Combine("dossier.zip"), out _, out _));
    }

    [Fact]
    public void RecycleBinListRestoreDelete()
    {
        using var t = new TempDir();
        string bin = t.Combine("bin"), original = t.Combine("home", "note.txt");
        Directory.CreateDirectory(bin);
        void Put(string suffix, string path)
        {
            File.WriteAllText(Path.Combine(bin, "$R" + suffix), suffix);
            var info = new MemoryStream();
            var w = new BinaryWriter(info);
            w.Write(2L);
            w.Write(1L);
            w.Write(DateTime.Now.ToFileTime());
            w.Write(path.Length + 1);
            w.Write(Encoding.Unicode.GetBytes(path + "\0"));
            File.WriteAllBytes(Path.Combine(bin, "$I" + suffix), info.ToArray());
        }
        Put("A.txt", original);
        Put("B.txt", t.Combine("home", "autre.txt"));
        var recycle = new RecycleBinFiles(() => new[] { bin });
        var items = recycle.List().OrderBy(i => i.DataPath, StringComparer.Ordinal).ToList();
        Assert.Equal("note.txt", items[0].Name);
        recycle.Restore(items[0]);
        Assert.Equal("A.txt", File.ReadAllText(original));
        File.WriteAllText(items[1].OriginalPath, "occupé");
        Assert.Throws<IOException>(() => recycle.Restore(items[1]));
        recycle.Delete(items[1]);
        Assert.Empty(Directory.GetFileSystemEntries(bin));
    }

    [Fact]
    public void ArchivesNeverReachExplorerAndTheFallbackAnnouncesItself()
    {
        using var t = new TempDir();
        string zip = Zip(t, "a.zip", ("f", "x"));
        var started = new List<ProcessStartInfo>();
        var real = ExplorerFallback.Start;
        ExplorerFallback.Start = started.Add;
        try
        {
            PathRouter.FallbackToExplorer(zip, false);
            PathRouter.FallbackToExplorer(t.Combine("absent.zip"), false);
            Assert.Empty(started);
            PathRouter.LaunchExplorer(zip);
            Assert.StartsWith("/select,", started.Single().Arguments);
            started.Clear();
            PathRouter.LaunchExplorer("shell:ControlPanelFolder");
            Assert.Equal("shell:ControlPanelFolder", started.Single().ArgumentList.Single());
            Assert.True(EventWaitHandle.TryOpenExisting(ExplorerFallback.PassName, out var pass));
            using (pass)
                Assert.True(pass!.WaitOne(0));
        }
        finally { ExplorerFallback.Start = real; }
    }

    // ---- fichiers virtuels ----

    // Force la voie virtuelle quelle que soit la taille.
    static ArchiveDataObject Virtual(string zip, string baseInner, params string[] picks) =>
        ArchiveExtractor.ForDrag(zip, picks, baseInner, TimeSpan.Zero, TimeSpan.FromSeconds(30)).Data!;

    static (uint Flags, int Attributes, long Size, string Name)[] Described(ArchiveDataObject data)
    {
        byte[] b = ArchiveDataObject.ReadGlobal(data, ArchiveDataObject.Descriptors, 1 << 24)!;
        return Enumerable.Range(0, BitConverter.ToInt32(b)).Select(i =>
        {
            int at = 4 + i * ArchiveDataObject.DescriptorSize;
            return (BitConverter.ToUInt32(b, at), BitConverter.ToInt32(b, at + 36),
                ((long)BitConverter.ToUInt32(b, at + 64) << 32) | BitConverter.ToUInt32(b, at + 68),
                Encoding.Unicode.GetString(b, at + 72, 520).TrimEnd('\0'));
        }).ToArray();
    }

    static IStream Open(ArchiveDataObject data, int index)
    {
        var f = ArchiveDataObject.Etc(ArchiveDataObject.Contents, TYMED.TYMED_ISTREAM, index);
        data.GetData(ref f, out var medium);
        Assert.Equal(TYMED.TYMED_ISTREAM, medium.tymed);
        try
        {
            return (IStream)Marshal.GetUniqueObjectForIUnknown(medium.unionmember);
        }
        finally { Marshal.Release(medium.unionmember); }
    }

    static byte[] ReadSome(IStream s, int count)
    {
        var buffer = new byte[count];
        IntPtr n = Marshal.AllocCoTaskMem(4);
        try
        {
            s.Read(buffer, count, n);
            return buffer[..Marshal.ReadInt32(n)];
        }
        finally { Marshal.FreeCoTaskMem(n); }
    }

    [Fact]
    public void VirtualDescriptorsMatchTheArchive()
    {
        using var t = new TempDir();
        string zip = Zip(t, "a.zip", ("d/s/f.txt", "abc"), ("d/é.txt", "x"), ("autre.txt", "x"));
        var items = Described(Virtual(zip, "", "d"));
        Assert.Equal(2, items.Count(i => (i.Attributes & 0x10) != 0));
        Assert.Equal(new[] { "d", @"d\s", @"d\s\f.txt", @"d\é.txt" }, items.Select(i => i.Name));
        Assert.Equal(3, items[2].Size);
        Assert.All(items, i => Assert.NotEqual(0u, i.Flags & 0x80004000));
        Assert.Equal(new[] { "f.txt" }, Described(Virtual(zip, @"d\s", @"d\s\f.txt")).Select(i => i.Name));
    }

    [Fact]
    public void VirtualDescriptorsNeverCarryTrappedNames()
    {
        using var t = new TempDir();
        string zip = Zip(t, "a.zip", ("d/../../evil.txt", "x"), ("d/ok.txt", "x"), ("d/a.txt:flux", "x"), ("d/CON", "x"), ("/abs", "x"));
        Assert.Equal(new[] { "d", @"d\ok.txt" }, Described(Virtual(zip, "", "d")).Select(i => i.Name));
        string deep = string.Join("/", Enumerable.Repeat(new string('a', 100), 3)) + "/f";
        string big = Zip(t, "long.zip", (deep, "x"));
        Assert.Equal(DragKind.LongNames, ArchiveExtractor.ForDrag(big, new[] { new string('a', 100) }, "", TimeSpan.Zero).Kind);
    }

    [Fact]
    public void VirtualStreamsReadSeekAndRefuseWrites()
    {
        using var t = new TempDir();
        var data = Virtual(Zip(t, "a.zip", ("d/f.txt", "0123456789"), ("d/vide", "")), "", "d");
        var s = Open(data, 1);
        Assert.Equal("0123", Encoding.ASCII.GetString(ReadSome(s, 4)));
        Assert.Equal("456789", Encoding.ASCII.GetString(ReadSome(s, 100)));
        Assert.Empty(ReadSome(s, 10));
        s.Seek(2, 0, IntPtr.Zero);
        Assert.Equal("23", Encoding.ASCII.GetString(ReadSome(s, 2)));
        s.Seek(-1, 2, IntPtr.Zero);
        Assert.Equal("9", Encoding.ASCII.GetString(ReadSome(s, 5)));
        s.Stat(out var stat, 0);
        Assert.Equal(10, stat.cbSize);
        Assert.ThrowsAny<Exception>(() => s.Write(new byte[1], 1, IntPtr.Zero));
        Assert.Empty(ReadSome(Open(data, 2), 5));
        Assert.Throws<COMException>(() => Open(data, 0));         // un dossier n'a pas de contenu
        Assert.Throws<COMException>(() => Open(data, 3));
        data.Close();
    }

    // La décompression demandée par une autre application ne doit pas passer par le fil d'interface.
    [Fact]
    public void VirtualStreamsLiveOutsideTheInterfaceThread()
    {
        using var t = new TempDir();
        string zip = Zip(t, "a.zip", ("f", "abc"));
        bool proxied = false;
        string text = "";
        Exception? error = null;
        var sta = new Thread(() =>
        {
            try
            {
                var data = Virtual(zip, "", "f");
                var s = Open(data, 0);
                proxied = !(s is ArchiveEntryStream) && Marshal.IsComObject(s);
                text = Encoding.ASCII.GetString(ReadSome(s, 10));
                data.Close();
            }
            catch (Exception ex) { error = ex; }
        });
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        sta.Join();
        Assert.Null(error);
        Assert.True(proxied);
        Assert.Equal("abc", text);
    }

    [Fact]
    public void VirtualStreamsFailOnDamageOrReplacedArchive()
    {
        using var t = new TempDir();
        string zip = Zip(t, "a.zip", ("f", "0123456789"));
        byte[] bytes = File.ReadAllBytes(zip);
        bytes[Encoding.Latin1.GetString(bytes).IndexOf("0123456789", StringComparison.Ordinal) + 5] ^= 1;
        File.WriteAllBytes(zip, bytes);
        var damaged = Virtual(zip, "", "f");
        var s = Open(damaged, 0);
        Assert.Equal(4, ReadSome(s, 4).Length);
        Assert.ThrowsAny<Exception>(() => ReadSome(s, 100));
        Assert.ThrowsAny<Exception>(() => ReadSome(s, 1));
        damaged.Close();

        string other = Zip(t, "b.zip", ("f", "0123456789"));
        var data = Virtual(other, "", "f");
        File.Delete(other);
        Zip(t, "b.zip", ("f", "remplacé!"), ("g", "x"));
        Assert.ThrowsAny<Exception>(() => ReadSome(Open(data, 0), 4));
        data.Close();
    }

    [Fact]
    public void AbandonedVirtualCopyReleasesTheArchive()
    {
        using var t = new TempDir();
        string zip = Zip(t, "a.zip", ("f", new string('x', 500_000)));
        var data = Virtual(zip, "", "f");
        var states = new List<bool>();
        data.Operation = states.Add;
        data.GetAsyncMode(out int isAsync);
        Assert.Equal(1, isAsync);
        data.StartOperation(IntPtr.Zero);
        data.StartOperation(IntPtr.Zero);
        Assert.True(data.Busy);
        var s = Open(data, 0);
        Assert.Equal(1000, ReadSome(s, 1000).Length);
        Assert.Throws<IOException>(() => File.Open(zip, FileMode.Open, FileAccess.Write).Dispose());
        data.EndOperation(unchecked((int)0x80004004), IntPtr.Zero, 0);          // E_ABORT
        data.EndOperation(0, IntPtr.Zero, 0);
        Assert.False(data.Busy);
        Assert.Equal(new[] { true, false }, states);
        File.Open(zip, FileMode.Open, FileAccess.Write).Dispose();
        Assert.Equal(1000, ReadSome(s, 1000).Length);           // lecture tardive : reprise au bon endroit
        data.Close();
        File.Delete(zip);
    }

    [Fact]
    public void VirtualDataCarriesTheInternetMark()
    {
        using var t = new TempDir();
        string zip = Zip(t, "a.zip", ("d/f", "x"), ("d/g", "x"));
        Assert.Null(ArchiveDataObject.ReadGlobal(Virtual(zip, "", "d"), ArchiveDataObject.ZoneId, 64));
        Zone.Write(zip, "[ZoneTransfer]\r\nZoneId=4\r\nHostUrl=https://exemple.test/\r\n");
        // Une zone par élément (dossier compris) : le shell indexe ce tableau sans contrôle.
        byte[] zones = ArchiveDataObject.ReadGlobal(Virtual(zip, "", "d"), ArchiveDataObject.ZoneId, 64)!;
        Assert.True(zones.Length >= 3 * 4);
        Assert.Equal(new[] { 4, 4, 4 }, Enumerable.Range(0, 3).Select(i => BitConverter.ToInt32(zones, i * 4)));
        Assert.Equal(3, Zone.Id("abîmé"));
        Assert.Equal(3, Zone.Id("ZoneId=99"));
    }

    [Fact]
    public void ForgedPrivateFormatIsRefused()
    {
        using var t = new TempDir();
        string zip = Zip(t, "a.zip", ("d/f.txt", "x"));
        byte[] good = ArchiveDataObject.ReadGlobal(Virtual(zip, "d", @"d\f.txt"), ArchiveDataObject.Private, ArchiveDrop.MaxBytes)!;
        var drop = ArchiveDrop.Decode(good)!;
        Assert.Equal((zip, "d", @"d\f.txt"), (drop.Zip, drop.Base, drop.Picks.Single()));
        // Contenu modifié, tronqué, vide, longueur mensongère : signature fausse.
        for (int i = 0; i < 60; i++)
        {
            var bad = (byte[])good.Clone();
            bad[i] ^= 1;
            Assert.Null(ArchiveDrop.Decode(bad));
        }
        Assert.Null(ArchiveDrop.Decode(good.AsSpan(0, 50)));
        Assert.Null(ArchiveDrop.Decode(default));
        // Même correctement signé, un contenu faux est refusé.
        ArchiveDrop? Try(string z, string b, params string[] p) => ArchiveDrop.Decode(new ArchiveDrop(z, b, p).Encode());
        Assert.NotNull(Try(zip, "", "d"));
        Assert.Null(Try(zip, ""));
        Assert.Null(Try(zip, "", ".."));
        Assert.Null(Try(zip, "", @"d\f.txt"));
        Assert.Null(Try(zip, "d", @"d\..\..\x"));
        Assert.Null(Try(zip, "..", @"..\x"));
        Assert.Null(Try(zip, "", "f:flux"));
        Assert.Null(Try(zip + ":flux", "", "d"));
        Assert.Null(Try(@"\\?\" + zip, "", "d"));
        Assert.Null(Try("a.zip", "", "d"));
        Assert.Null(Try(t.Combine("absent.zip"), "", "d"));
        Assert.Null(Try(t.Combine("x", "..", "a.zip"), "", "d"));
        Assert.Null(Try(zip + @"\d", "", "d"));
    }
}
