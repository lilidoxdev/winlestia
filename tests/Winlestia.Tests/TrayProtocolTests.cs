// C#12 / TrayProtocol : lecture d'un SHELLTRAYDATA, suivi des icônes et messages de menu contextuel.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using PanneauxGlass;
namespace Winlestia.Tests;
public class TrayProtocolTests
{
    [Fact]
    public void OnlyDeadIconsAreRemoved()
    {
        var icons = new System.Collections.Generic.Dictionary<(long, uint), TrayIcon>
        {
            [(1, 1)] = new TrayIcon { Window = (IntPtr)1, Id = 1, Icon = (IntPtr)11 },
            [(2, 1)] = new TrayIcon { Window = (IntPtr)2, Id = 1, Icon = (IntPtr)22 }
        };
        var freed = new System.Collections.Generic.List<IntPtr>();
        Assert.False(TrayProtocol.RemoveDead(icons, _ => true, freed.Add));
        Assert.Equal(2, icons.Count);
        Assert.True(TrayProtocol.RemoveDead(icons, i => i.Window == (IntPtr)1, freed.Add));
        Assert.True(icons.ContainsKey((1, 1)) && icons.Count == 1);
        Assert.Equal(new[] { (IntPtr)22 }, freed);
    }

    [Theory]
    [InlineData(7u, 100L, true, true)]      // même processus
    [InlineData(8u, 100L, false, false)]    // hWnd réutilisé par un autre processus
    [InlineData(7u, 200L, false, false)]    // PID réutilisé
    [InlineData(7u, 0L, true, false)]       // heure illisible : gardée, mais jamais arrêtée
    [InlineData(0u, 100L, false, false)]    // fenêtre détruite
    public void WindowAndProcessMustStillMatch(uint windowPid, long started, bool alive, bool killable)
    {
        var icon = new TrayIcon { Window = (IntPtr)1, Pid = 7, Started = 100 };
        Assert.Equal(alive, TrayProtocol.Alive(icon, _ => windowPid, _ => started));
        Assert.Equal(killable, TrayProtocol.SameOwner(icon, _ => windowPid, _ => started));
    }

    [Fact]
    public void GuidIconSurvivesItsWindowOnlyWhileItsProcessRuns()
    {
        var guid = Guid.NewGuid();
        var icons = new System.Collections.Generic.Dictionary<(long, uint), TrayIcon>
        {
            [(1, 1)] = new TrayIcon { Window = (IntPtr)1, Id = 1, Pid = 7, Started = 100, Guid = guid }
        };
        long running = 100;
        bool Keep(TrayIcon i) => TrayProtocol.Retained(i, w => w == (IntPtr)2 ? 7u : 0u, _ => running);
        // La fenêtre 1 est détruite, puis NIM_MODIFY rattache le GUID à la fenêtre 2 : Apply précède la purge.
        var moved = new TrayIcon { Window = (IntPtr)2, Id = 1, Pid = 7, Started = 100, Guid = guid };
        Assert.False(TrayProtocol.RemoveDead(icons, Keep, _ => { }));
        Assert.True(TrayProtocol.Apply(icons, TrayProtocol.Modify, moved, TrayProtocol.FlagGuid));
        Assert.False(TrayProtocol.RemoveDead(icons, Keep, _ => { }));
        Assert.Equal((IntPtr)2, icons[(2, 1)].Window);
        running = 0;
        icons[(2, 1)].Window = (IntPtr)3;
        Assert.True(TrayProtocol.RemoveDead(icons, Keep, _ => { }));
        Assert.Empty(icons);
    }

    [Fact]
    public void MovingAGuidOntoATakenKeyReleasesThatIcon()
    {
        var guid = Guid.NewGuid();
        var icons = new System.Collections.Generic.Dictionary<(long, uint), TrayIcon>
        {
            [(1, 1)] = new TrayIcon { Window = (IntPtr)1, Id = 1, Icon = (IntPtr)11, Guid = guid },
            [(2, 1)] = new TrayIcon { Window = (IntPtr)2, Id = 1, Icon = (IntPtr)22 }
        };
        var freed = new System.Collections.Generic.List<IntPtr>();
        var moved = new TrayIcon { Window = (IntPtr)2, Id = 1, Guid = guid };
        Assert.True(TrayProtocol.Apply(icons, TrayProtocol.Modify, moved, TrayProtocol.FlagGuid, freed.Add));
        Assert.Equal(new[] { (IntPtr)22 }, freed);
        Assert.Equal((IntPtr)11, Assert.Single(icons).Value.Icon);
    }

    [Fact]
    public void ProcessIdentityIsReadAndPinned()
    {
        uint pid = (uint)Environment.ProcessId;
        long started = TrayHost.StartedAt(pid);
        Assert.NotEqual(0, started);
        Assert.Equal(IntPtr.Zero, TrayHost.Pin(pid, started + 1));
        IntPtr pin = TrayHost.Pin(pid, started);
        Assert.NotEqual(IntPtr.Zero, pin);
        TrayHost.Unpin(pin);
    }

    static byte[] Buffer(int message, int window, uint id, uint flags, uint callback, string tip, uint version)
    {
        var b = new byte[960];
        BitConverter.GetBytes(TrayProtocol.Signature).CopyTo(b, 0);
        BitConverter.GetBytes(message).CopyTo(b, 4);
        BitConverter.GetBytes(window).CopyTo(b, 12);
        BitConverter.GetBytes(id).CopyTo(b, 16);
        BitConverter.GetBytes(flags).CopyTo(b, 20);
        BitConverter.GetBytes(callback).CopyTo(b, 24);
        Encoding.Unicode.GetBytes(tip).CopyTo(b, 32);
        BitConverter.GetBytes(version).CopyTo(b, 808);
        return b;
    }
    [Fact]
    public void ParseAndTrack()
    {
        var icons = new Dictionary<(long, uint), TrayIcon>();
        Assert.True(TrayProtocol.TryParse(Buffer(0, 0x1234, 7, 5, 0x8001, "Tip", 0), out int m, out var icon, out uint f), "parse");
        Assert.True(m == 0 && icon.Window == (IntPtr)0x1234 && icon.Id == 7 && icon.Callback == 0x8001 && icon.Tip == "Tip", "fields");
        Assert.True(TrayProtocol.Apply(icons, m, icon, f) && icons.Count == 1, "add");
        TrayProtocol.TryParse(Buffer(4, 0x1234, 7, 0, 0, "", 4), out m, out icon, out f);
        Assert.True(TrayProtocol.Apply(icons, m, icon, f) && icons[(0x1234, 7)].Version == 4, "version");
        TrayProtocol.TryParse(Buffer(1, 0x1234, 7, 4, 0, "New", 0), out m, out icon, out f);
        TrayProtocol.Apply(icons, m, icon, f);
        Assert.True(icons[(0x1234, 7)].Tip == "New" && icons[(0x1234, 7)].Callback == 0x8001, "modifyKeepsCallback");
        TrayProtocol.TryParse(Buffer(2, 0x1234, 7, 0, 0, "", 0), out m, out icon, out f);
        Assert.True(TrayProtocol.Apply(icons, m, icon, f) && icons.Count == 0, "delete");
        var bad = Buffer(0, 1, 1, 0, 0, "", 0);
        bad[0] = 0;
        Assert.True(!TrayProtocol.TryParse(bad, out _, out _, out _) && !TrayProtocol.TryParse(new byte[8], out _, out _, out _), "reject");
    }
    static byte[] WithIconState(byte[] b, int icon, uint state, uint mask)
    {
        BitConverter.GetBytes(icon).CopyTo(b, 28);
        BitConverter.GetBytes(state).CopyTo(b, 288);
        BitConverter.GetBytes(mask).CopyTo(b, 292);
        return b;
    }
    [Fact]
    public void FlagsAndIconLifecycle()
    {
        var icons = new Dictionary<(long, uint), TrayIcon>();
        var freed = new List<IntPtr>();
        // Add : icône + tip + état masqué + message, avec NIF_SHOWTIP.
        uint addFlags = 1 | 2 | 4 | 8 | 0x80;
        Assert.True(TrayProtocol.TryParse(WithIconState(Buffer(0, 0x50, 3, addFlags, 0x8002, "Steam", 0), 0x77, 1, 1), out int m,
            out var icon, out uint f));
        Assert.True(icon.RawIcon == (IntPtr)0x77 && icon.State == 1 && icon.StateMask == 1, "parsedIconState");
        icon.Icon = (IntPtr)0x1000;
        Assert.True(TrayProtocol.Apply(icons, m, icon, f, freed.Add), "add");
        var kept = icons[(0x50, 3)];
        Assert.True(kept.Hidden && kept.ShowTip && kept.Tip == "Steam" && kept.Icon == (IntPtr)0x1000 && kept.IconRev == 1, "addFields");
        // Modify sans NIF_ICON ni NIF_STATE : icône et état conservés.
        TrayProtocol.TryParse(Buffer(1, 0x50, 3, 4, 0, "Steam 2", 0), out m, out icon, out f);
        TrayProtocol.Apply(icons, m, icon, f, freed.Add);
        Assert.True(kept.Tip == "Steam 2" && kept.Hidden && kept.Icon == (IntPtr)0x1000 && freed.Count == 0, "modifyKeepsIconState");
        // Modify NIF_STATE : le masque limite les bits touchés.
        TrayProtocol.TryParse(WithIconState(Buffer(1, 0x50, 3, 8, 0, "", 0), 0, 0, 1), out m, out icon, out f);
        TrayProtocol.Apply(icons, m, icon, f, freed.Add);
        Assert.True(!kept.Hidden, "unhide");
        TrayProtocol.TryParse(WithIconState(Buffer(1, 0x50, 3, 8, 0, "", 0), 0, 1, 0), out m, out icon, out f);
        TrayProtocol.Apply(icons, m, icon, f, freed.Add);
        Assert.True(!kept.Hidden, "emptyMaskChangesNothing");
        // Modify NIF_ICON : l'ancien HICON copié est libéré, la révision avance.
        TrayProtocol.TryParse(WithIconState(Buffer(1, 0x50, 3, 2, 0, "", 0), 0x78, 0, 0), out m, out icon, out f);
        icon.Icon = (IntPtr)0x2000;
        TrayProtocol.Apply(icons, m, icon, f, freed.Add);
        Assert.True(kept.Icon == (IntPtr)0x2000 && kept.IconRev == 2 && freed.Count == 1 && freed[0] == (IntPtr)0x1000, "iconReplaced");
        // Modify d'une icône inconnue : ignoré.
        TrayProtocol.TryParse(Buffer(1, 0x99, 1, 4, 0, "x", 0), out m, out icon, out f);
        Assert.True(!TrayProtocol.Apply(icons, m, icon, f, freed.Add), "unknownModify");
        // Delete : libère l'icône.
        TrayProtocol.TryParse(Buffer(2, 0x50, 3, 0, 0, "", 0), out m, out icon, out f);
        Assert.True(TrayProtocol.Apply(icons, m, icon, f, freed.Add) && icons.Count == 0 && freed.Count == 2
            && freed[1] == (IntPtr)0x2000, "delete");
        // Add sans NIF_MESSAGE / NIF_TIP / NIF_STATE : rien n'est hérité du tampon.
        TrayProtocol.TryParse(WithIconState(Buffer(0, 0x51, 1, 0, 0x8003, "Ghost", 0), 0, 1, 1), out m, out icon, out f);
        TrayProtocol.Apply(icons, m, icon, f, freed.Add);
        var bare = icons[(0x51, 1)];
        Assert.True(bare.Callback == 0 && bare.Tip == "" && !bare.Hidden && bare.Icon == IntPtr.Zero, "maskedFlags");
    }
    [Fact]
    public void ClickSequences()
    {
        var v4 = new TrayIcon { Window = (IntPtr)1, Id = 9, Callback = 0x8001, Version = 4 };
        IntPtr point = (IntPtr)((200 << 16) | 100);
        IntPtr Lp(uint e) => (IntPtr)((9 << 16) | (int)e);
        var left = TrayProtocol.ClickMessages(v4, "left", 100, 200);
        Assert.True(left.Select(x => x.LParam).SequenceEqual(new[] { Lp(0x201), Lp(0x202), Lp(0x400) })
            && left.All(x => x.Message == 0x8001 && x.WParam == point), "v4left");
        var dbl = TrayProtocol.ClickMessages(v4, "double", 100, 200);
        Assert.True(dbl.Select(x => x.LParam).SequenceEqual(new[] { Lp(0x203), Lp(0x202) }), "v4double");
        var right = TrayProtocol.ClickMessages(v4, "right", 100, 200);
        Assert.True(right.Select(x => x.LParam).SequenceEqual(new[] { Lp(0x204), Lp(0x205), Lp(0x7B) }), "v4right");
        var old = new TrayIcon { Window = (IntPtr)1, Id = 9, Callback = 0x8001, Version = 0 };
        var legacy = TrayProtocol.ClickMessages(old, "left", 1, 2);
        Assert.True(legacy.Select(x => x.LParam).SequenceEqual(new[] { (IntPtr)0x201, (IntPtr)0x202 })
            && legacy.All(x => x.WParam == (IntPtr)9), "legacyLeft");
        Assert.True(TrayProtocol.ClickMessages(old, "double", 1, 2).Select(x => x.LParam)
            .SequenceEqual(new[] { (IntPtr)0x203, (IntPtr)0x202 }), "legacyDouble");
        Assert.True(TrayProtocol.ClickMessages(old, "right", 1, 2).Select(x => x.LParam)
            .SequenceEqual(new[] { (IntPtr)0x204, (IntPtr)0x205 }), "legacyRight");
        Assert.True(TrayProtocol.ClickMessages(v4, "middle", 1, 2).Length == 0, "unknownKind");
        // Coordonnées négatives (moniteur à gauche) : 16 bits chacune, sans déborder sur l'autre mot.
        Assert.True(TrayProtocol.ClickMessages(v4, "left", -1, 5)[0].WParam == (IntPtr)((5 << 16) | 0xFFFF), "negativeX");
    }
    [Fact]
    public void OwnershipMatching()
    {
        string steam = @"C:\Games\Steam\steam.exe";
        var own = new TrayIcon { Exe = steam, Pid = 10 };
        Assert.True(TrayProtocol.Owns(own, steam.ToUpperInvariant()) && TrayProtocol.Owns(own, "", 10)
            && !TrayProtocol.Owns(own, @"C:\Other\app.exe", 11) && !TrayProtocol.Owns(own, ""), "exeAndPid");
        var helper = new TrayIcon { Exe = @"C:\Games\Steam\bin\cef\cef.win64\steamwebhelper.exe", Pid = 20 };
        Assert.True(TrayProtocol.Owns(helper, steam), "helperInstallFolder");
        Assert.True(!TrayProtocol.Owns(helper, @"C:\Other\steam.exe"), "helperOtherFolder");
        var viaParent = new TrayIcon { Exe = @"D:\x\crashpad_handler.exe", Ancestor = steam, Pid = 30 };
        Assert.True(TrayProtocol.Owns(viaParent, steam), "helperAncestor");
        var plain = new TrayIcon { Exe = @"C:\Games\Steam\other.exe", Pid = 40 };
        Assert.True(!TrayProtocol.Owns(plain, steam), "plainSiblingNotMatched");
    }
    [Fact]
    public void ForwardDecision()
    {
        const uint created = 0xC123;
        // Commandes de la barre (Afficher le bureau 419, Exécuter 401), paramètres, raccourcis, menu système, messages privés.
        foreach (uint m in new uint[] { 0x111, 0x1A, 0x312, 0x112, 0x0400, 0x8001, 0xC124, 0xFFFF, 0x0E })
            Assert.True(TrayProtocol.ShouldForward(m, created), "forwarded " + m.ToString("X"));
        // Gestion de notre propre fenêtre, WM_COPYDATA (traité à part) et TaskbarCreated : jamais relayés.
        foreach (uint m in new uint[] { 1, 2, 0x81, 0x82, 0x46, 0x47, 3, 5, 0x18, 6, 0x1C, 0x86, 0x83, 0x24, 0x113, 0x4A, created })
            Assert.True(!TrayProtocol.ShouldForward(m, created), "excluded " + m.ToString("X"));
        Assert.True(TrayProtocol.ShouldForward(0xC123, 0), "no registered id");
    }
    static byte[] WithGuid(byte[] b, Guid guid)
    {
        guid.ToByteArray().CopyTo(b, 944);
        return b;
    }
    static void Run(Dictionary<(long, uint), TrayIcon> icons, byte[] data, uint pid = 0, string exe = "")
    {
        Assert.True(TrayProtocol.TryParse(data, out int m, out var icon, out uint f));
        icon.Pid = pid;
        icon.Exe = exe;
        TrayProtocol.Apply(icons, m, icon, f);
    }
    [Fact]
    public void DedupeByGuid()
    {
        var icons = new Dictionary<(long, uint), TrayIcon>();
        var guid = Guid.NewGuid();
        uint flags = 0x20 | 1 | 4;
        Run(icons, WithGuid(Buffer(0, 0x100, 1, flags, 0x8001, "App", 0), guid));
        // Fenêtre recréée après TaskbarCreated : même GUID, nouveau hWnd -> une seule entrée.
        Run(icons, WithGuid(Buffer(0, 0x200, 1, flags, 0x8001, "App", 0), guid));
        Assert.True(icons.Count == 1 && icons.ContainsKey((0x200, 1)), "guidCollapsed");
        Run(icons, WithGuid(Buffer(0, 0x300, 2, flags, 0x8001, "Other", 0), Guid.NewGuid()));
        Assert.True(icons.Count == 2, "otherGuidKept");
        // NIM_DELETE par GUID retire la bonne entrée, même avec un autre hWnd.
        Run(icons, WithGuid(Buffer(2, 0x999, 9, 0x20, 0, "", 0), guid));
        Assert.True(icons.Count == 1 && icons.ContainsKey((0x300, 2)), "deleteByGuid");
    }
    [Fact]
    public void DedupeByWindowAndId()
    {
        var icons = new Dictionary<(long, uint), TrayIcon>();
        Run(icons, Buffer(0, 0x10, 1, 5, 0x8001, "A", 0));
        Run(icons, Buffer(0, 0x10, 1, 5, 0x8001, "A", 0));
        Run(icons, Buffer(0, 0x10, 2, 5, 0x8001, "B", 0));
        Run(icons, Buffer(0, 0x20, 1, 5, 0x8001, "C", 0));
        Assert.True(icons.Count == 3, "sameKeyOnce");
        Run(icons, Buffer(2, 0x10, 1, 0, 0, "", 0));
        Assert.True(icons.Count == 2 && !icons.ContainsKey((0x10, 1)) && icons.ContainsKey((0x10, 2)) && icons.ContainsKey((0x20, 1)),
            "deleteRightEntry");
        Assert.True(!TrayProtocol.Apply(icons, TrayProtocol.Delete, new TrayIcon { Window = (IntPtr)0x77, Id = 1 }, 0), "deleteUnknown");
    }
    [Fact]
    public void ReAddAfterTaskbarCreated()
    {
        var icons = new Dictionary<(long, uint), TrayIcon>();
        string exe = @"C:\Appspp.exe";
        Run(icons, Buffer(0, 0x10, 1, 5, 0x8001, "Mon app", 0), 42, exe);
        // Nouvelle fenêtre, même processus, même exécutable, même info-bulle : réenregistrement.
        Run(icons, Buffer(0, 0x20, 1, 5, 0x8001, "Mon app", 0), 42, exe);
        Assert.True(icons.Count == 1 && icons.ContainsKey((0x20, 1)), "collapsed");
        // Autre info-bulle et autre uID : icône distincte du même programme.
        Run(icons, Buffer(0, 0x20, 2, 5, 0x8002, "Autre", 0), 42, exe);
        Assert.True(icons.Count == 2, "distinctKept");
        // Autre processus, même info-bulle : jamais fusionné.
        Run(icons, Buffer(0, 0x30, 3, 5, 0x8001, "Mon app", 0), 43, exe);
        Assert.True(icons.Count == 3, "otherPid");
    }
    [Fact]
    public void VersionPersists()
    {
        var icons = new Dictionary<(long, uint), TrayIcon>();
        Run(icons, Buffer(0, 0x10, 1, 5, 0x8001, "A", 0));
        Run(icons, Buffer(4, 0x10, 1, 0, 0, "", 4));
        Run(icons, Buffer(1, 0x10, 1, 4, 0, "A2", 0));
        Assert.True(icons[(0x10, 1)].Version == 4, "modifyKeeps");
        Run(icons, Buffer(0, 0x10, 1, 5, 0x8001, "A", 0));
        Assert.True(icons[(0x10, 1)].Version == 4, "reAddKeeps");
        Run(icons, Buffer(4, 0x10, 1, 0, 0, "", 3));
        Assert.True(icons[(0x10, 1)].Version == 3, "setVersionOverrides");
    }
    [Fact]
    public void PointPacking()
    {
        var v4 = new TrayIcon { Window = (IntPtr)1, Id = 0x1234, Callback = 0x8001, Version = 4 };
        var m = TrayProtocol.ClickMessages(v4, "right", -100, -5);
        Assert.True(m.All(x => x.WParam == (IntPtr)(nint)0xFFFBFF9Cu), "negativeBoth");
        Assert.True(m[1].LParam == (IntPtr)((0x1234 << 16) | 0x205) && m[2].LParam == (IntPtr)((0x1234 << 16) | 0x7B), "lparam");
        Assert.True(TrayProtocol.PackPoint(1920, 1080) == (IntPtr)((1080 << 16) | 1920), "positive");
        Assert.True(TrayProtocol.ClickMessages(v4, "key", 0, 0)[0].LParam == (IntPtr)((0x1234 << 16) | 0x401), "keySelect");
        var legacy = new TrayIcon { Window = (IntPtr)1, Id = 7, Callback = 0x8001, Version = 0 };
        Assert.True(TrayProtocol.ClickMessages(legacy, "right", -100, -5).All(x => x.WParam == (IntPtr)7), "legacyWParam");
    }
    [Fact]
    public void LiveSiblingsStayDistinct()
    {
        var icons = new Dictionary<(long, uint), TrayIcon>();
        string exe = @"C:\Appspp.exe";
        void Add(byte[] data, Func<IntPtr, bool> alive)
        {
            TrayProtocol.TryParse(data, out int m, out var icon, out uint f);
            icon.Pid = 42;
            icon.Exe = exe;
            TrayProtocol.Apply(icons, m, icon, f, null, alive);
        }
        Add(Buffer(0, 0x10, 1, 5, 0x8001, "Mon app", 0), _ => true);
        Add(Buffer(0, 0x11, 2, 5, 0x8002, "Mon app", 0), _ => true);
        Assert.True(icons.Count == 2, "twoLiveIcons");
        // Ancienne fenêtre morte, nouvelle fenêtre, même info-bulle : réenregistrement fusionné (une seule entrée de 0x10 remplacée).
        Add(Buffer(0, 0x20, 7, 5, 0x8009, "Mon app", 0), w => w != (IntPtr)0x10);
        Assert.True(icons.Count == 2 && icons.ContainsKey((0x20, 7)) && icons.ContainsKey((0x11, 2)), "deadOldMerged");
    }
    [Fact]
    public void ModifyByGuidRekeys()
    {
        var icons = new Dictionary<(long, uint), TrayIcon>();
        var guid = Guid.NewGuid();
        Run(icons, WithGuid(Buffer(0, 0x100, 1, 0x20 | 1, 0x8001, "", 0), guid));
        Run(icons, WithGuid(Buffer(1, 0x200, 5, 0x20 | 1, 0x8005, "", 0), guid));
        Assert.True(icons.Count == 1 && icons.TryGetValue((0x200, 5), out var moved) && moved.Window == (IntPtr)0x200 && moved.Id == 5
            && moved.Callback == 0x8005 && moved.Key == "200:5", "rekeyed");
    }
}
