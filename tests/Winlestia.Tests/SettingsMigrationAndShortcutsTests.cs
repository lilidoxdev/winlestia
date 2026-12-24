// Vérifications backend de la refonte des réglages : migration du schéma sur un vrai fichier de préférences hérité, et pipeline des
// raccourcis (catalogue, réservés, conflits, réassignation, retour arrière, réinitialisation).
// RegisterHotKey est remplacé par un faux en mémoire (GlobalShortcut.TestRegister) : aucun vrai raccourci du shell en cours n'est touché.
// Les données vivent sous %TEMP%\WinlestiaSettingsRefonte.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using PanneauxGlass;
namespace Winlestia.Tests;
public class SettingsMigrationAndShortcutsTests
{
    static void Check(bool ok, string name) => Assert.True(ok, name);
    static bool Same(JsonElement a, JsonElement b)
    {
        bool boolA = a.ValueKind is JsonValueKind.True or JsonValueKind.False,
            boolB = b.ValueKind is JsonValueKind.True or JsonValueKind.False;
        if (a.ValueKind != b.ValueKind)
            return false;
        switch (a.ValueKind)
        {
            case JsonValueKind.Object:
                {
                    var pa = a.EnumerateObject().ToList();
                    var pb = b.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
                    return pa.Count == pb.Count && pa.All(p => pb.TryGetValue(p.Name, out var v) && Same(p.Value, v));
                }
            case JsonValueKind.Array:
                {
                    var la = a.EnumerateArray().ToList();
                    var lb = b.EnumerateArray().ToList();
                    return la.Count == lb.Count && la.Zip(lb).All(t => Same(t.First, t.Second));
                }
            case JsonValueKind.Number:
                return a.GetDouble() == b.GetDouble();
            case JsonValueKind.String:
                return a.GetString() == b.GetString();
            default:
                return true;
        }
    }
    static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "src", "backend", "Bridge", "QtShellBridge.cs")))
                return d.FullName;
        throw new DirectoryNotFoundException("racine du depot introuvable depuis " + AppContext.BaseDirectory);
    }
    static JsonDocument Doc(string file) => JsonDocument.Parse(File.ReadAllText(file));
    [Fact]
    public void AllChecks()
    {
        string root = Path.Combine(Path.GetTempPath(), "WinlestiaSettingsRefonte");
        if (Directory.Exists(root))
            Directory.Delete(root, true);
        Directory.CreateDirectory(root);
        // Fixture : fichier de preferences pre-refonte. WINLESTIA_LEGACY_PREFS peut pointer vers une vraie sauvegarde ;
        // sinon un fichier synthetique minimal est genere (sans SettingsSchema ni DockVisible).
        string legacy = Environment.GetEnvironmentVariable("WINLESTIA_LEGACY_PREFS") ?? "";
        if (!File.Exists(legacy))
        {
            legacy = Path.Combine(root, "legacy-preferences-glass.json");
            File.WriteAllText(legacy, "{\"ReplaceTaskbar\":true,\"TopActivationMargin\":5}");
        }
        try
        {
            Migration(root, legacy);
            Shortcuts();
        }
        finally { TempDir.Delete(root); }
    }
    static void Migration(string root, string legacy)
    {
        string data = Path.Combine(root, "data");
        Directory.CreateDirectory(data);
        Environment.SetEnvironmentVariable("WINLESTIA_DATA_DIR", data);
        string file = Path.Combine(data, "preferences-glass.json");
        File.Copy(legacy, file);
        using var before = Doc(file);
        Check(!before.RootElement.TryGetProperty("SettingsSchema", out _) && !before.RootElement.TryGetProperty("DockVisible", out _),
              "(m) fixture is a pre-refonte file (no SettingsSchema / DockVisible)");
        Store.Load();
        var s = Store.State;
        bool replace = before.RootElement.GetProperty("ReplaceTaskbar").GetBoolean();
        Check(s.SettingsSchema == 3, "(m) schema becomes 3");
        Check(s.DockVisible == replace, "(m) DockVisible = legacy ReplaceTaskbar (" + replace + ")");
        Check(s.ReplaceTaskbar == replace, "(m) ReplaceTaskbar unchanged");
        Check(s.BookmarksRailVisible && s.SocialRailVisible, "(m) rails visible by default");
        Check(s.SettingsShortcut.Modifiers == 9 && s.SettingsShortcut.Key == 0x53, "(m) SettingsShortcut default Win+Alt+S");
        Store.Save();
        using var after = Doc(file);
        var changed = new List<string>();
        var dropped = new List<string>();
        foreach (var p in before.RootElement.EnumerateObject())
        {
            if (!after.RootElement.TryGetProperty(p.Name, out var now))
            {
                dropped.Add(p.Name);
                continue;
            }
            if (!Same(p.Value, now))
                changed.Add(p.Name);
        }
        Check(changed.Count == 0, "(m) every pre-existing key keeps its value after load+save");
        Check(dropped.Count == 0, "(m) no pre-existing key dropped from the JSON");
        Check(after.RootElement.GetProperty("SettingsSchema").GetInt32() == 3
            && after.RootElement.GetProperty("DockVisible").GetBoolean() == replace,
              "(m) new keys written");
        string text1 = File.ReadAllText(file);
        Store.Load();
        Store.Save();
        string text2 = File.ReadAllText(file);
        Check(text1 == text2, "(m) save/reload round-trip is byte-stable");
        Check(Store.State.DockVisible == replace && Store.State.SettingsSchema == 3, "(m) reload keeps migrated values");
        Store.State.DockVisible = !replace;
        Store.Save();
        Store.Load();
        Check(Store.State.DockVisible == !replace && Store.State.ReplaceTaskbar == replace,
            "(m) DockVisible and ReplaceTaskbar are independent and persisted");
        var p2 = new Preferences { ReplaceTaskbar = false };
        Store.MigrateSettings(p2);
        Check(p2.SettingsSchema == 3 && !p2.DockVisible, "(m) legacy ReplaceTaskbar=false -> DockVisible=false");
        var p3 = new Preferences { SettingsSchema = 2, ReplaceTaskbar = true, DockVisible = false };
        Store.MigrateSettings(p3);
        Check(!p3.DockVisible, "(m) schema 2 is never migrated again");
        var p4 = new Preferences();
        p4.SettingsShortcut = new()
        {
            Modifiers = 0,
            Key = 0x10   // une touche modificatrice ne peut pas être la touche principale
        };
        p4.Normalize();
        Check(p4.SettingsShortcut.Modifiers == 9 && p4.SettingsShortcut.Key == 0x53,
            "(m) invalid SettingsShortcut repaired to the default");
        var bare = new Preferences();
        bare.SettingsShortcut = new() { Modifiers = 0, Key = 0x41 };
        bare.Normalize();
        Check(bare.SettingsShortcut.Modifiers == 0 && bare.SettingsShortcut.Key == 0x41 && bare.SettingsShortcut.Extra.Length == 0,
            "(m) a bare key is a valid shortcut (no forced modifier)");
        var legacyJson = JsonSerializer.Deserialize<ShortcutPreferences>("{\"Modifiers\":2,\"Key\":113,\"View\":\"home\"}")!;
        legacyJson.Normalize();
        Check(legacyJson.Modifiers == 2 && legacyJson.Key == 0x71 && legacyJson.Extra.Length == 0,
            "(m) saved shortcut without Extra still loads unchanged");
        var chordPref = new ShortcutPreferences { Modifiers = 2, Key = 0x31, Extra = new uint[] { 0x32 } };
        chordPref.Normalize();
        Check(chordPref.Extra.SequenceEqual(new uint[] { 0x32 }) && chordPref.Key == 0x31, "(m) chord preference survives Normalize");
    }
    // ---- raccourcis, avec un RegisterHotKey en mémoire
    static readonly Dictionary<int, (uint m, uint k)> reg = new();
    static readonly HashSet<(uint, uint)> foreign = new();
    static (GlobalShortcut g, ShortcutManager m, Preferences p, int[] saves) Rig()
    {
        reg.Clear();
        foreign.Clear();
        GlobalShortcut.TestRegister = (w, id, m, k) =>
        {
            var key = (m & ~0x4000u, k);
            if (foreign.Contains(key) || reg.ContainsKey(id) || reg.Values.Contains(key))
                return 1409;
            reg[id] = key;
            return 0;
        };
        GlobalShortcut.TestUnregister = (w, id) => reg.Remove(id);
        var p = new Preferences();
        var g = new GlobalShortcut(IntPtr.Zero, p.Shortcut, p.PaletteShortcut, p.PinShortcut, p.CaptureShortcut, p.WallpaperShortcut,
            p.SettingsShortcut);
        var saves = new[] { 0 };
        var m = new ShortcutManager(g, () => p, () => saves[0]++);
        return (g, m, p, saves);
    }
    static string Combo(ShortcutManager m, string id)
    {
        foreach (dynamic o in m.List())
        {
            if ((string)o.id == id)
                return (string)o.combo;
        }
        return "?";
    }
    static int KeyOf(uint mods, uint key) => reg.First(kv => kv.Value == (mods, key)).Key;
    static void Shortcuts()
    {
        var (g, m, p, saves) = Rig();
        var ids = m.List().Select(o => (string)((dynamic)o).id).ToArray();
        Check(string.Join(",",
                          ids) == "dashboard,dashboardFixed,settings,lock,palette,wallpaper,overview,capture,pin,music,dictation,rescue,"
                          + "tileFocus,tileSwap,tileFloat,tileGrow,tileShrink,tileExclude",
              "(s) catalogue ids and order");
        Check(Combo(m, "dashboard") == "Ctrl+F1"
            && Combo(m, "settings") == "Win+Alt+S"
            && Combo(m, "wallpaper") == "Win+Alt+W"
            && Combo(m, "capture") == "Ctrl+F3"
            && Combo(m, "pin") == "Ctrl+F8"
            && Combo(m, "palette") == "Ctrl+F2",
              "(s) default combos displayed");
        Check(Combo(m, "dictation") == "AltGr" && Combo(m, "rescue") == "Ctrl+Alt+Backspace"
            && Combo(m, "dashboardFixed") == "Ctrl+Alt+Espace",
              "(s) dictation / rescue / fixed dashboard displayed");
        Check(g.SettingsActive && g.MatchesSettings(KeyOf(9, 0x53)), "(s) settings hotkey registered at startup and dispatched");
        Check(ShortcutCombo.TryParse("ctrl+shift+f5", out var pm, out var pk) && pm == 6 && pk == 0x74
            && ShortcutCombo.Format(pm, pk) == "Ctrl+Maj+F5",
              "(s) parse/format Ctrl+Maj+F5");
        Check(ShortcutCombo.TryParse("Ctrl+Alt+Space", out pm, out pk) && pm == 3 && pk == 0x20, "(s) Space accepted");
        Check(!ShortcutCombo.TryParse("Ctrl+", out _, out _) && !ShortcutCombo.TryParse("", out _, out _)
            && !ShortcutCombo.TryParse("Ctrl+Alt", out _, out _) && !ShortcutCombo.TryParse("Ctrl+Bogus", out _, out _),
              "(s) malformed combos refused");
        Check(ShortcutCombo.TryParse("K", out pm, out pk) && pm == 0 && pk == 0x4B && ShortcutCombo.Format(pm, pk) == "K",
              "(s) a bare key parses and formats");
        Check(ShortcutCombo.TryParse("Ctrl+2+1", out pm, out pk, out var px) && pm == 2 && pk == 0x31
            && px.SequenceEqual(new uint[] { 0x32 })
            && ShortcutCombo.Format(pm, pk, px) == "Ctrl+1+2" && !ShortcutCombo.TryParse("Ctrl+1+2", out _, out _),
              "(s) a chord keeps sorted keys; the 3-argument parse refuses chords");
        Check(ShortcutCombo.TryParse("Ctrl+0x2D", out pm, out pk) && pk == 0x2D && ShortcutCombo.Format(pm, pk) == "Ctrl+Inser",
              "(s) hex token for keys without a name");
        Check(GlobalShortcut.Valid(0, 0x50) && GlobalShortcut.Valid(0, 0x20) && GlobalShortcut.Valid(7, 0x70)
            && !GlobalShortcut.Valid(0, 0x10)
            && !GlobalShortcut.Valid(0, 0x5B) && !GlobalShortcut.Valid(0, 0x7B) && !GlobalShortcut.Valid(0, 0x1B)
                && GlobalShortcut.Valid(2, 0x1B)
            && !GlobalShortcut.Valid(3, 0x08) && !GlobalShortcut.Valid(16, 0x41) && GlobalShortcut.Valid(0, 0x2D),
              "(s) Valid: no modifier required; modifier keys, F12, bare Esc and the rescue combo refused");
        Check(GlobalShortcut.ValidCombo(2, 0x31, new uint[] { 0x32 }) && !GlobalShortcut.ValidCombo(2, 0x31, new uint[] { 0x31 })
            && !GlobalShortcut.ValidCombo(2, 0x31, new uint[] { 0x10 })
                && !GlobalShortcut.ValidCombo(2, 0x31, new uint[] { 0x32, 0x33, 0x34, 0x35 }),
              "(s) ValidCombo: chords of distinct valid keys, at most four");
        foreach (var (id, c) in new[]
        {
            ("settings", "Win+L"),
            ("settings", "Win+1"),
            ("wallpaper", "Win+Alt+R"),
            ("settings", "Win+Ctrl+Left"),
            ("settings", "Win+Shift+S"),
            ("wallpaper", "Win+Alt+PrtSc"),
            ("capture", "Alt+F4"),
            ("settings", "Win+Tab"),
            ("settings", "Win+Alt+D")
        })
        {
            var r = m.Apply(id, c);
            Check(!r.Ok && r.Message == "Combinaison réservée par Windows.", $"(s) reserved rejected: {id} <- {c}");
        }
        Check(m.Apply("settings", "Win+Alt+Q").Ok && reg.Values.Contains((9u, 0x51u)) && !reg.Values.Contains((9u, 0x53u)),
              "(s) Win+Alt+Q is not reserved; settings rebound (old released, new registered)");
        Check(m.Apply("settings", "Win+Alt+S").Ok, "(s) settings back to Win+Alt+S");
        Check(m.Apply("dashboard", "Win+Alt+Q").Ok && m.Apply("dashboard", "Ctrl+F1").Ok,
            "(s) Win accepted for the dashboard shortcut (same rules as the other actions)");
        int baseSaves = saves[0];
        var bad = m.Apply("dashboard", "Ctrl+Alt+Backspace");
        Check(!bad.Ok, "(s) rescue combo refused for the dashboard shortcut (" + bad.Message + ")");
        Check(!m.Apply("pin", "Ctrl+F12").Ok, "(s) F12 refused");
        var c1 = m.Apply("palette", "Ctrl+F1");
        Check(!c1.Ok
            && c1.ConflictId == "dashboard"
            && c1.Message == "Déjà utilisé par « Ouvrir le tableau de bord ». Choisissez une autre combinaison ou modifiez d’abord « " +
                "Ouvrir le tableau de bord ».",
              "(s) conflict with configurable dashboard, exact message");
        var c2 = m.Apply("capture", "Ctrl+Alt+Space");
        Check(!c2.Ok && c2.ConflictId == "dashboardFixed", "(s) conflict with the fixed dashboard shortcut");
        var c3 = m.Apply("pin", "Ctrl+Alt+Maj+F");
        Check(!c3.Ok && c3.ConflictId == "tileFloat", "(s) conflict with tiling float");
        var c4 = m.Apply("pin", "Ctrl+Alt+Maj+6");
        Check(!c4.Ok && c4.ConflictId == "tileShrink", "(s) conflict with tiling shrink (digit 6)");
        Check(m.FindConflict("pin", 3, 0x25)?.Id == "tileFocus"
            && m.FindConflict("pin", 7, 0x28)?.Id == "tileSwap"
            && m.FindConflict("pin", 7, 0xBB)?.Id == "tileGrow"
            && m.FindConflict("pin", 3, 0x08)?.Id == "rescue",
              "(s) tiling arrows / plus and rescue detected by FindConflict");
        var c5 = m.Apply("capture", "Ctrl+F8");
        Check(!c5.Ok && c5.ConflictId == "pin", "(s) conflict capture/pin");
        var c6 = m.Apply("wallpaper", "Win+Alt+S");
        Check(!c6.Ok && c6.ConflictId == "settings", "(s) conflict wallpaper/settings");
        Check(saves[0] == baseSaves && p.PaletteShortcut.Key == 0x71, "(s) failed attempts neither saved nor changed prefs");
        int before = saves[0];
        var ok = m.Apply("palette", "Ctrl+Alt+K");
        Check(ok.Ok && Combo(m, "palette") == "Ctrl+Alt+K" && p.PaletteShortcut.Modifiers == 3 && p.PaletteShortcut.Key == 0x4B
            && saves[0] == before + 1,
              "(s) palette -> Ctrl+Alt+K saved");
        Check(reg.Values.Contains((3u, 0x4Bu)) && !reg.Values.Contains((2u, 0x71u)) && g.MatchesPalette(KeyOf(3, 0x4B)),
              "(s) old palette hotkey released, new registered and dispatched");
        Check(m.Apply("palette", "Ctrl+Alt+K").Ok && saves[0] == before + 1, "(s) same combo is a no-op (no save)");
        Check(m.Apply("capture", "Ctrl+F2").Ok && reg.Values.Contains((2u, 0x71u)), "(s) freed combo reusable");
        var rc = m.Reset("palette");
        Check(!rc.Ok && rc.ConflictId == "capture", "(s) reset blocked by the action now using the default combo");
        Check(m.Reset("capture").Ok && Combo(m, "capture") == "Ctrl+F3", "(s) reset capture -> Ctrl+F3");
        var rp = m.Reset("palette");
        Check(rp.Ok && Combo(m, "palette") == "Ctrl+F2" && p.PaletteShortcut.Modifiers == 2 && p.PaletteShortcut.Key == 0x71,
            "(s) reset palette -> Ctrl+F2");
        Check(!m.Reset("rescue").Ok && !m.Apply("rescue", "Ctrl+F5").Ok && !m.Apply("dictation", "Ctrl+F5").Ok
            && !m.Apply("tileFloat", "Ctrl+F5").Ok,
              "(s) non-configurable actions refuse changes");
        foreign.Add((3u, 0x4Au));
        int nonceBefore = (int)((dynamic)m.Status()).nonce;
        before = saves[0];
        var fail = m.Apply("pin", "Ctrl+Alt+J");
        Check(!fail.Ok && fail.Message == "Une autre application utilise déjà cette combinaison." && fail.ConflictId == "",
              "(s) 1409 -> French message, no conflict id");
        Check(reg.Values.Contains((2u, 0x77u))
            && !reg.Values.Contains((3u, 0x4Au))
            && p.PinShortcut.Key == 0x77
            && p.PinShortcut.Modifiers == 2
            && saves[0] == before
            && Combo(m, "pin") == "Ctrl+F8",
              "(s) rollback: old pin hotkey still registered, prefs and save untouched");
        Check(g.MatchesPin(KeyOf(2, 0x77)), "(s) old pin hotkey still dispatches after rollback");
        dynamic st = m.Status();
        Check((int)st.nonce == nonceBefore + 1 && (string)st.id == "pin" && !(bool)st.ok,
            "(s) shortcutStatus nonce increments, carries id/ok");
        GlobalShortcut.TestRegister = (w, id, mm, k) => (mm & ~0x4000u) == 3 && k == 0x4E ? 5 : 0;
        var denied = m.Apply("capture", "Ctrl+Alt+N");
        Check(!denied.Ok && denied.Message.Contains("(5)") && Combo(m, "capture") == "Ctrl+F3",
            "(s) other Win32 error reported, previous binding kept");
        Bare();
        Chords();
        Inactive();
        Collision();
        Dock();
        GlobalShortcut.TestRegister = null;
        GlobalShortcut.TestUnregister = null;
    }
    // Touche seule : RegisterHotKey sans modificateur, jamais d'exigence de Ctrl/Alt.
    static void Bare()
    {
        var (g, m, p, saves) = Rig();
        var r = m.Apply("pin", "P");
        Check(r.Ok && Combo(m, "pin") == "P" && reg.Values.Contains((0u, 0x50u)) && p.PinShortcut.Modifiers == 0
            && p.PinShortcut.Key == 0x50
            && g.MatchesPin(KeyOf(0, 0x50)), "(b) bare key P registered without modifier and dispatched");
        var c = m.Apply("capture", "P");
        Check(!c.Ok && c.ConflictId == "pin", "(b) bare key conflict reported");
        Check(m.Apply("pin", "Ctrl+F8").Ok && !reg.Values.Contains((0u, 0x50u)), "(b) back to a modifier combo releases the bare key");
        Check(m.Apply("lock", "0x60").Ok && reg.Values.Contains((0u, 0x60u)), "(b) any valid virtual key, by hex token");
        Check(!m.Apply("lock", "Escape").Ok && !m.Apply("lock", "Shift").Ok, "(b) bare Esc and modifier-only combos refused");
    }
    // Accords à plusieurs touches : ni RegisterHotKey ni retour arrière, le hook clavier les porte (ChordMatcher).
    static void Chords()
    {
        ChordMatcher.Shared.Clear();
        ChordMatcher.Shared.HookActive = false;
        var (g, m, p, saves) = Rig();
        var r = m.Apply("palette", "Ctrl+1+2");
        Check(r.Ok && Combo(m, "palette") == "Ctrl+1+2" && p.PaletteShortcut.Modifiers == 2 && p.PaletteShortcut.Key == 0x31
            && p.PaletteShortcut.Extra.SequenceEqual(new uint[] { 0x32 }), "(c) chord saved with sorted extra keys");
        Check(!reg.Values.Contains((2u, 0x71u)) && !reg.Values.Contains((2u, 0x31u)) && !g.IsActive("palette")
            && ChordMatcher.Shared.Has("palette"), "(c) chord leaves RegisterHotKey and stays inactive while no hook runs");
        ChordMatcher.Shared.HookActive = true;
        Check(g.IsActive("palette"), "(c) chord active once the hook runs");
        ChordMatcher.Shared.HookActive = false;
        var clash = m.Apply("pin", "Ctrl+2+1");
        Check(!clash.Ok && clash.ConflictId == "palette", "(c) chord conflict reported whatever the key order");
        Check(m.Apply("pin", "Ctrl+1").Ok && m.Apply("pin", "Ctrl+F8").Ok, "(c) a prefix of a chord is a different combination");
        Check(m.Apply("palette", "Ctrl+F2").Ok && reg.Values.Contains((2u, 0x71u)) && !ChordMatcher.Shared.Has("palette")
            && p.PaletteShortcut.Extra.Length == 0, "(c) chord replaced by a classic shortcut releases the matcher");
        Check(!m.Apply("palette", "Ctrl+1+2+3+4+5").Ok && !m.Apply("palette", "Ctrl+1+Bogus").Ok, "(c) invalid chords refused");
        Check(!m.Apply("settings", "A+B").Ok && !m.Apply("settings", "1+2").Ok && m.Apply("settings", "P").Ok,
            "(c) a chord needs a modifier, a single bare key does not");
        Check(!GlobalShortcut.ValidCombo(0, 0x41, new uint[] { 0x42 }) && GlobalShortcut.ValidCombo(2, 0x41, new uint[] { 0x42 })
            && GlobalShortcut.ValidCombo(0, 0x41, null), "(c) ValidCombo requires a modifier only when extra keys exist");
        p.Shortcut.View = "pc";
        Check(m.Apply("dashboard", "Ctrl+Alt+F9").Ok && p.Shortcut.View == "pc" && p.Shortcut.Key == 0x78,
            "(c) rebinding the dashboard keeps its target view");
        Check(!m.Apply("settings", "Win+L+1").Ok, "(c) reserved Windows combos refused inside a chord");
        // Au démarrage, une préférence en accord ne passe pas par RegisterHotKey.
        reg.Clear();
        ChordMatcher.Shared.Clear();
        var q = new Preferences();
        q.PinShortcut = new() { Modifiers = 2, Key = 0x31, Extra = new uint[] { 0x32 } };
        var g2 = new GlobalShortcut(IntPtr.Zero, q.Shortcut, q.PaletteShortcut, q.PinShortcut, q.CaptureShortcut, q.WallpaperShortcut,
            q.SettingsShortcut);
        Check(ChordMatcher.Shared.Has("pin") && !reg.Values.Contains((2u, 0x31u)) && !reg.Values.Contains((2u, 0x77u)),
            "(c) startup routes a saved chord to the matcher");
        ChordMatcher.Shared.Clear();
        // Pause pendant l'enregistrement : tout est libéré puis reposé sans doublon.
        int before = reg.Count;
        g2.SetSuspended(true);
        Check(reg.Count == 1 && reg.ContainsKey(2), "(c) suspend releases every RegisterHotKey binding except the rescue");
        g2.SetSuspended(false);
        Check(reg.Count == before && reg.Values.Contains((2u, 0x71u)), "(c) resume registers them again, once each");
    }
    // ChordMatcher : déclenche une fois à l'instant où l'ensemble des touches tenues égale l'accord, avale la touche qui le complète.
    [Theory]
    [InlineData(true, "dock")]
    [InlineData(false, null)]
    public void ASwallowedWinStaysInTheChordWhileRetained(bool retained, string? expected)
    {
        var c = new ChordMatcher { IsPhysicallyDown = k => k != 0x5B, RetainsWin = () => retained };
        c.Set("dock", 8, new uint[] { 0x31, 0x32 });
        c.Feed(0x5B, false);
        c.Feed(0x31, false);
        Assert.Equal(expected, c.Feed(0x32, false).Id);
    }

    // Une touche avalée se lit « relâchée » : elle doit pourtant rester dans l'accord tant que ses voisines sont tenues.
    [Fact]
    public void AKeyTheMatcherSwallowedStaysHeld()
    {
        var down = new HashSet<uint> { 0x11 };
        var c = new ChordMatcher { IsPhysicallyDown = down.Contains };
        c.Set("a", 2, new uint[] { 0x31, 0x32 });
        c.Feed(0x11, false);
        down.Add(0x31);
        c.Feed(0x31, false);
        // 2 est avalée : le système ne la voit jamais enfoncée.
        Assert.Equal(("a", true), c.Feed(0x32, false));
        c.Feed(0x31, true);
        down.Remove(0x31);
        Assert.Equal(("a", true), c.Feed(0x31, false));
        Assert.Equal((null, true), c.Feed(0x32, true));
        // Tous les relâchements perdus : plus rien n'ancre la touche avalée, elle est oubliée.
        down.Clear();
        c.Feed(0x41, false);
        Assert.Equal((null, false), c.Feed(0x32, false));
    }

    // La politique abandonne une Win périmée après que le matcher a vu la touche : l'accord ne doit pas partir.
    [Theory]
    [InlineData(true, false, 1)]
    [InlineData(false, false, 0)]
    [InlineData(false, true, 1)]
    public void AStaleWinNeverFiresAChord(bool stillRetained, bool releasedByUser, int fired)
    {
        bool retained = true;
        var c = new ChordMatcher { IsPhysicallyDown = k => k != 0x5B, RetainsWin = () => retained };
        int count = 0;
        c.Fired = _ => count++;
        c.Set("dock", 8, new uint[] { 0x70 });
        c.Feed(0x5B, false);
        string id = c.Feed(0x70, false).Id!;
        retained = stillRetained;
        if (releasedByUser)
            c.Feed(0x5B, true);
        c.Fired!(id);
        Assert.Equal(fired, count);
    }

    [Theory]
    [InlineData("Win+1+2")]
    [InlineData("Win+Ctrl+1+A")]
    [InlineData("Win+Shift+A+S")]
    public void WinChordsOverKeysWindowsAlreadyOwnsAreRefused(string combo)
    {
        Assert.True(ShortcutCombo.TryParse(combo, out uint m, out uint k, out uint[] extra));
        Assert.True(ShortcutCombo.ChordTakenByWindows(m, k, extra));
        Assert.False(ShortcutCombo.ChordTakenByWindows(2, 0x31, new uint[] { 0x32 }));
        Assert.False(ShortcutCombo.ChordTakenByWindows(8 | 2, 0x41, new uint[] { 0x42 }));
    }

    [Fact]
    public void ChordMatcherFiresOnceAndSwallowsLastKey()
    {
        var c = new ChordMatcher { IsPhysicallyDown = null };
        c.Set("palette", 2, new uint[] { 0x31, 0x32 });
        Check(c.Feed(0xA2, false) == (null, false), "(k) Ctrl alone: nothing");
        Check(c.Feed(0x31, false) == (null, false), "(k) Ctrl+1 is only a prefix, passes through");
        Check(c.Feed(0x32, false) == ("palette", true), "(k) Ctrl+1+2 fires and swallows the completing key");
        Check(c.Feed(0x32, false) == (null, true), "(k) auto-repeat of the swallowed key stays swallowed, no second fire");
        Check(c.Feed(0x32, true) == (null, true), "(k) its release is swallowed too");
        Check(c.Feed(0x32, false) == ("palette", true), "(k) pressing 2 again while 1 and Ctrl are held fires again");
        Check(c.Feed(0x32, true) == (null, true) && c.Feed(0x31, true) == (null, false) && c.Feed(0xA2, true) == (null, false),
            "(k) releases");
        Check(c.Feed(0x32, false) == (null, false) && c.Feed(0x31, false) == (null, false) && c.Feed(0xA3, false) == ("palette", false),
            "(k) modifier pressed last fires and is never swallowed; right Ctrl counts as Ctrl");
        c.Feed(0xA3, true);
        c.Feed(0x31, true);
        c.Feed(0x32, true);
        Check(c.Feed(0xA2, false) == (null, false) && c.Feed(0xA0, false) == (null, false) && c.Feed(0x31, false) == (null, false)
            && c.Feed(0x32, false) == (null, false), "(k) an extra modifier (Ctrl+Shift+1+2) does not match Ctrl+1+2");
        c.Feed(0x32, true);
        c.Feed(0x31, true);
        c.Feed(0xA0, true);
        c.Feed(0xA2, true);
        c.Suspended = true;
        Check(c.Feed(0xA2, false) == (null, false) && c.Feed(0x31, false) == (null, false) && c.Feed(0x32, false) == (null, false),
            "(k) suspended: never fires and never swallows");
        c.Suspended = false;
        c.Remove("palette");
        Check(!c.Has("palette") && c.Feed(0x31, false) == (null, false), "(k) removed chord no longer matches");
    }
    [Fact]
    public void ChordMatcherForgetsKeysThatAreNoLongerDown()
    {
        var down = new HashSet<uint>();
        var c = new ChordMatcher { IsPhysicallyDown = k => down.Contains(k) };
        c.Set("lock", 0, new uint[] { 0x31, 0x32 });
        down.Add(0x31);
        c.Feed(0x31, false);
        down.Clear();   // relâchement perdu (par exemple pendant Win+L)
        down.Add(0x32);
        Check(c.Feed(0x32, false) == (null, false), "(k) a stale key does not complete a chord");
        down.Add(0x31);
        Check(c.Feed(0x31, false) == ("lock", true), "(k) the chord fires once both keys are really down");
    }
    // (a) un raccourci dont l'enregistrement au démarrage a échoué est signalé inactif, et réappliquer la même combinaison réessaie au lieu
    // de
    // dire « inchangé ».
    static void Inactive()
    {
        var (g0, m0, p0, s0) = Rig();
        g0.Dispose();
        reg.Clear();
        foreign.Clear();
        foreign.Add((2u, 0x77u));   // une autre appli possède Ctrl+F8 au démarrage
        var p = new Preferences();
        var g = new GlobalShortcut(IntPtr.Zero, p.Shortcut, p.PaletteShortcut, p.PinShortcut, p.CaptureShortcut, p.WallpaperShortcut,
            p.SettingsShortcut);
        var saves = new[] { 0 };
        var m = new ShortcutManager(g, () => p, () => saves[0]++);
        Func<string, bool?> active = id =>
            m.List().Select(o => (dynamic)o).Where(o => (string)o.id == id).Select(o => (bool?)(bool)o.active).FirstOrDefault();
        Check(active("pin") == false && active("palette") == true && active("rescue") == true,
            "(a) failed registration listed active=false, others true");
        var r = m.Apply("pin", "Ctrl+F8");
        Check(!r.Ok && r.Message == "Une autre application utilise déjà cette combinaison.",
              "(a) same combo while inactive retries and reports the real error, not 'inchangé'");
        foreign.Clear();
        var r2 = m.Apply("pin", "Ctrl+F8");
        Check(r2.Ok && r2.Message != "Raccourci inchangé." && active("pin") == true,
              "(a) retry succeeds once the combo is free and the shortcut becomes active");
        Check(m.Apply("pin", "Ctrl+F8").Message == "Raccourci inchangé.", "(a) active shortcut with same combo is 'inchangé'");
    }
    // (b) Normalize : un raccourci de Réglages égal à une autre combinaison configurée est déplacé vers le premier défaut libre.
    static void Collision()
    {
        var p = new Preferences();
        p.WallpaperShortcut = new()
        {
            Modifiers = 9,
            Key = 0x53
        };
        p.Normalize();
        Check(p.SettingsShortcut.Modifiers == 3 && p.SettingsShortcut.Key == 0x79, "(c) Settings = Wallpaper combo -> Ctrl+Alt+F10");
        var q = new Preferences();
        q.WallpaperShortcut = new()
        {
            Modifiers = 9,
            Key = 0x53
        };
        q.PinShortcut = new()
        {
            Modifiers = 3,
            Key = 0x79
        };
        q.Normalize();
        Check(q.SettingsShortcut.Modifiers == 3 && q.SettingsShortcut.Key == 0x7A, "(c) F10 also taken -> Ctrl+Alt+F11");
        var ok = new Preferences();
        ok.Normalize();
        Check(ok.SettingsShortcut.Modifiers == 9 && ok.SettingsShortcut.Key == 0x53, "(c) no collision keeps Win+Alt+S");
    }
    static void Dock()
    {
        // La mise en page du source ne fait pas partie du contrat : comparer sans aucun espace blanc.
        string src = System.Text.RegularExpressions.Regex.Replace(
            File.ReadAllText(Path.Combine(RepoRoot(), "src", "backend", "Bridge", "QtShellBridge.Actions.Settings.cs")),
            @"\s+",
            "");
        Check(src.Contains("case\"dockVisible\":Store.State.DockVisible=Flag(c.Args,\"enabled\");"
                  + "if(!Store.State.DockVisible&&owner.TaskbarEnabled)owner.SetTaskbar(false);"),
              "(d) hiding the dock while it replaces the Windows bar restores the Windows bar");
    }
}
