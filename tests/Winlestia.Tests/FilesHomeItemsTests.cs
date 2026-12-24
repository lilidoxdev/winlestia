using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using WinlestiaFiles;
using Xunit;

namespace Winlestia.Tests;

public sealed class FilesHomeItemsTests : IDisposable
{
    sealed class Fake : IHomePort
    {
        internal string? Dir;
        internal readonly Dictionary<string, LinkTarget?> Links = new();
        internal readonly List<string> Probed = new(), Verbs = new();
        internal List<HomeFolder> List = new();
        internal ManualResetEventSlim? Block;
        internal bool Obey = true;
        public string? RecentDir() => Dir;
        public LinkTarget? ReadLink(string file) => Links.TryGetValue(Path.GetFileName(file), out var t) ? t
            : throw new COMException("abîmé");
        public bool IsNetwork(string path) => path.StartsWith(@"\\") || path.StartsWith("N:");
        public bool Exists(string path)
        {
            Probed.Add(path);
            return !path.Contains("absent");
        }
        public IReadOnlyList<HomeFolder> Folders()
        {
            Block?.Wait();
            return List;
        }
        public void SetPinned(string path, bool pinned)
        {
            Verbs.Add((pinned ? "+" : "-") + path);
            if (!Obey)
                return;
            List = List.Where(f => f.Path != path).ToList();
            if (pinned)
                List.Add(new(path, "n", true));
        }
    }

    readonly IHomePort before = HomeItems.Port;
    readonly TimeSpan timeout = HomeItems.Timeout;
    readonly Fake fake = new();
    readonly TempDir dir = new();
    public FilesHomeItemsTests()
    {
        HomeItems.Port = fake;
        fake.Dir = dir.Path;
    }
    public void Dispose()
    {
        (HomeItems.Port, HomeItems.Timeout) = (before, timeout);
        dir.Dispose();
    }

    int age;
    void Link(string? target, bool folder = false)
    {
        string name = $"l{age}.lnk";
        File.WriteAllText(dir.Combine(name), "");
        File.SetLastWriteTimeUtc(dir.Combine(name), new DateTime(2026, 1, 1).AddMinutes(-age++));
        if (target != "!")
            fake.Links[name] = target == null ? null : new LinkTarget(target, folder);
    }

    [Fact]
    public async Task Recents_tries_dedoublonnes_sans_sonder_le_reseau()
    {
        Link(@"C:\a.txt");
        Link(@"C:\dossier", true);
        Link(@"c:\A.TXT");
        Link("!");
        Link(null);
        Link(@"C:\absent.txt");
        Link(@"\\srv\p\r.txt");
        Link(@"N:\s.txt");
        Link(@"C:\b.txt");
        var all = await HomeItems.RecentAsync();
        Assert.Equal(new[] { "a.txt", "r.txt", "s.txt", "b.txt" }, all.Select(r => r.Name));
        Assert.Equal(new[] { true, false, false, true }, all.Select(r => r.Checked));
        Assert.DoesNotContain(fake.Probed, p => fake.IsNetwork(p));
        Assert.Equal(2, (await HomeItems.RecentAsync(2)).Count);
        fake.Dir = dir.Combine("nulle part");
        Assert.Empty(await HomeItems.RecentAsync());
    }

    [Fact]
    public async Task Dossiers_epingles_d_abord()
    {
        fake.List = new() { new(@"C:\f", "f", false), new(@"C:\p2", "p2", true), new(@"C:\p1", "p1", true), new(@"C:\F\", "f", false) };
        Assert.Equal(new[] { @"C:\p2", @"C:\p1", @"C:\f" }, (await HomeItems.FoldersAsync()).Select(f => f.Path));
    }

    [Fact]
    public async Task Epingler_verifie_l_etat_et_ne_bascule_pas()
    {
        Assert.True(await HomeItems.PinAsync(@"C:\p", true));
        Assert.True(await HomeItems.PinAsync(@"C:\p\", true));
        Assert.True(await HomeItems.PinAsync(@"C:\p", false));
        Assert.True(await HomeItems.PinAsync(@"C:\p", false));
        Assert.False(await HomeItems.PinAsync(@"C:\absent", true));
        Assert.Equal(new[] { @"+C:\p", @"-C:\p" }, fake.Verbs);
        fake.Obey = false;
        Assert.False(await HomeItems.PinAsync(@"C:\q", true));
    }

    [Fact]
    public async Task Shell_bloque_rend_une_liste_vide_et_l_annulation_leve()
    {
        using var block = fake.Block = new ManualResetEventSlim();
        HomeItems.Timeout = TimeSpan.FromMilliseconds(100);
        Assert.Empty(await HomeItems.FoldersAsync());
        HomeItems.Timeout = TimeSpan.FromSeconds(30);
        using var stop = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => HomeItems.FoldersAsync(stop.Token));
        block.Set();
        await Task.Delay(50);
    }

    // Lecture seule du vrai accès rapide.
    [Fact, Trait("Category", "Desktop")]
    public async Task Acces_rapide_reel_lisible()
    {
        HomeItems.Port = new WindowsHomePort();
        HomeItems.Timeout = TimeSpan.FromSeconds(20);
        var folders = await HomeItems.FoldersAsync();
        Assert.Contains(folders, f => f.Pinned);
        Assert.NotEmpty(await HomeItems.RecentAsync());
    }
}
