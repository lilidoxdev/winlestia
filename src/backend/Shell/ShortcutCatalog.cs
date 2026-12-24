// C# 12, fichier ShortcutCatalog.cs, cible Windows 11 / .NET 8, vue de la page de réglages de tous les raccourcis clavier : catalogue,
// texte des combinaisons, rejet des réservées à Windows, conflits, reliaison avec retour arrière
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("SettingsRefonte")]
namespace PanneauxGlass;
// Texte de combinaison partagé avec la page QML : "Win+Alt+W", "Ctrl+F1", "Ctrl+Alt+Maj+F". Ordre de sortie Win, Ctrl, Alt, Maj ;
// l'analyse
// accepte n'importe quel ordre, "Shift"/"Maj", "Space"/"Espace".
// Les bits de modificateur sont ceux de RegisterHotKey : Alt 1, Ctrl 2, Maj 4, Win 8.
internal static class ShortcutCombo
{
    internal static string Format(uint modifiers, uint key) => Format(modifiers, key, null);
    // Touches supplémentaires : un accord à plusieurs touches (« Ctrl+1+2 ») garde les modificateurs puis les touches par code croissant.
    internal static string Format(uint modifiers, uint key, IEnumerable<uint>? extra) => string.Join("+", new[] { (modifiers & 8) != 0
        ? "Win" : "", (modifiers & 2) != 0 ? "Ctrl" : "", (modifiers & 1) != 0 ? "Alt" : "", (modifiers & 4) != 0 ? "Maj" : "",
        KeyText(key) }.Concat((extra ?? Array.Empty<uint>()).Select(KeyText)).Where(t => t.Length > 0));
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint MapVirtualKeyW(uint code, uint type);
    internal static string KeyText(uint key) => key switch
    {
        >= 0x70 and <= 0x87 => "F" + (key - 0x6F),
        0x20 => "Espace",
        0x08 => "Backspace",
        0x09 => "Tab",
        0x0D => "Entrée",
        0x1B => "Échap",
        0x25 => "←",
        0x26 => "↑",
        0x27 => "→",
        0x28 => "↓",
        0x2C => "Impr. écran",
        0x2D => "Inser",
        0x2E => "Suppr",
        0x24 => "Début",
        0x23 => "Fin",
        0x21 => "Page préc.",
        0x22 => "Page suiv.",
        >= 0x60 and <= 0x69 => "Num " + (key - 0x60),
        0x6A => "Num *",
        0x6B => "Num Plus",
        0x6D => "Num Moins",
        0x6E => "Num .",
        0x6F => "Num /",
        0xBB => "Plus",
        0xBD => "Moins",
        >= 0xBA and <= 0xC0 or >= 0xDB and <= 0xDF or 0xE2 => OemText(key),
        _ => key is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A ? ((char)key).ToString() : "0x" + key.ToString("X2")
    };
    // Caractère de la touche dans la disposition active ; « 0xNN » si Windows n'en connaît pas.
    static string OemText(uint key)
    {
        try
        {
            uint c = MapVirtualKeyW(key, 2) & 0x7FFF;
            if (c > 0x20 && c != '+')
                return ((char)c).ToString();
        }
        catch (Exception) { }
        return "0x" + key.ToString("X2");
    }
    static uint KeyFrom(string token)
    {
        string t = token.Trim().ToLowerInvariant();
        if (t.Length == 1 && (t[0] is >= 'a' and <= 'z'))
            return (uint)char.ToUpperInvariant(t[0]);
        if (t.Length == 1 && t[0] is >= '0' and <= '9')
            return t[0];
        if (t.Length >= 2 && t[0] == 'f' && int.TryParse(t[1..], out int f) && f is >= 1 and <= 24)
            return (uint)(0x6F + f);
        if (t.Length is >= 3 and <= 4 && t.StartsWith("0x") && uint.TryParse(t[2..], System.Globalization.NumberStyles.HexNumber, null,
            out uint hex) && GlobalShortcut.ValidKey(hex))
            return hex;
        return t switch
        {
            "space" or "espace" => 0x20u,
            "esc" or "escape" or "échap" or "echap" => 0x1Bu,
            "insert" or "inser" => 0x2Du,
            "delete" or "suppr" => 0x2Eu,
            "home" or "début" or "debut" => 0x24u,
            "end" or "fin" => 0x23u,
            "pageup" or "page préc." => 0x21u,
            "pagedown" or "page suiv." => 0x22u,
            "backspace" or "retour arrière" or "retour arriere" => 0x08u,
            "tab" => 0x09u,
            "enter" or "entrée" or "entree" or "retour" => 0x0Du,
            "left" or "gauche" or "←" => 0x25u,
            "up" or "haut" or "↑" => 0x26u,
            "right" or "droite" or "→" => 0x27u,
            "down" or "bas" or "↓" => 0x28u,
            "printscreen" or "prtsc" or "impr. écran" or "impr. ecran" => 0x2Cu,
            "plus" or "+" => 0xBBu,
            "moins" or "minus" or "-" => 0xBDu,
            _ => 0u
        };
    }
    internal static bool TryParse(string? text, out uint modifiers, out uint key)
        => TryParse(text, out modifiers, out key, out var extra) && extra.Length == 0;
    // Aucun modificateur n'est exigé : « P » seul est une combinaison. Plusieurs touches non modificatrices forment un accord
    // (« Ctrl+1+2 ») : la plus petite est rendue dans `key`, les autres (triées, sans doublon) dans `extra`.
    internal static bool TryParse(string? text, out uint modifiers, out uint key, out uint[] extra)
    {
        modifiers = 0;
        key = 0;
        extra = Array.Empty<uint>();
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var parts = text.Trim().Split('+').Select(p => p.Trim()).ToList();
        if (parts.Count >= 2 && parts[^1].Length == 0 && parts[^2].Length == 0)
        {
            parts.RemoveRange(parts.Count - 2, 2);
            parts.Add("+");
        }
        var keys = new SortedSet<uint>();
        foreach (var part in parts)
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "control" or "ctl":
                    modifiers |= 2;
                    break;
                case "alt":
                    modifiers |= 1;
                    break;
                case "shift" or "maj" or "majuscule":
                    modifiers |= 4;
                    break;
                case "win" or "windows" or "meta" or "super":
                    modifiers |= 8;
                    break;
                default:
                    uint found = KeyFrom(part);
                    if (found == 0)
                        return false;
                    keys.Add(found);
                    break;
            }
        }
        if (keys.Count == 0)
            return false;
        key = keys.Min;
        extra = keys.Skip(1).ToArray();
        return true;
    }
    // Accord à plusieurs touches avec Win dont une touche est déjà prise par Windows (chiffres de la barre des tâches compris) : la
    // première touche partirait à Windows avant que l'accord soit complet.
    internal static bool ChordTakenByWindows(uint modifiers, uint key, uint[] extra) => extra.Length > 0 && (modifiers & 8) != 0
        && extra.Append(key).Any(k => k is >= 0x30 and <= 0x39 || IsWindowsReserved(modifiers, k));
    internal const string ChordTakenMessage =
        "Windows utiliserait l’une de ces touches avant la fin de l’accord. Choisis une autre combinaison.";
    // Combinaisons que Windows (ou l'application utilisée) possède d'office. Un refus ici n'atteint jamais RegisterHotKey.
    internal static bool IsWindowsReserved(uint modifiers, uint key)
    {
        if ((modifiers & 8) == 0)
            return modifiers == 1 && key is 0x73 or 0x20;   // Alt+F4, Alt+Espace (menu système)
        uint rest = modifiers & ~8u;
        bool arrow = key is >= 0x25 and <= 0x28;
        return rest switch
        {
            // Win + n'importe quoi : Démarrer, Recherche, Explorateur, Exécuter, Paramètres, ancrage, widgets, chiffres…
            0 => true,
            // Win+Ctrl : bureaux virtuels, narrateur, nouveau bureau, fermer le bureau
            2 => arrow || key is 0x44 or 0x73 or 0x0D,
            // Win+Maj : capture d'écran, restauration, déplacement de fenêtre
            4 => key is 0x53 or 0x4D || arrow,
            // Win+Alt : enregistrement, Game Bar, HDR, diffusion, agenda, capture d'écran, média
            1 => key is 0x52 or 0x47 or 0x42 or 0x4B or 0x44 or 0x2C or 0x0D,
            _ => false
        };
    }
}
internal sealed record ShortcutDef(string Id, string Group, string Label, string Scope, bool Configurable, string Reason,
    uint DefaultModifiers, uint DefaultKey, string FixedCombo, (uint m, uint k)[] Fixed);
internal sealed record ShortcutResult(bool Ok, string Message, string ConflictId);
internal static class ShortcutCatalog
{
    const string TileReason = "Fixe pour l’instant ; actif uniquement quand la disposition automatique est activée.";
    static (uint, uint)[] Keys(uint m, params uint[] k) => k.Select(x => (m, x)).ToArray();
    internal static readonly ShortcutDef[] All ={
        new("dashboard","Shell","Ouvrir le tableau de bord","global",true,"",2,0x70,"",Array.Empty<(uint,uint)>()),
        new("dashboardFixed","Shell","Tableau de bord (secours)","global",false,"Raccourci de secours fixe : il ouvre toujours le " +
            "tableau de bord, même si l’autre raccourci est réassigné.",3,0x20,"Ctrl+Alt+Espace",Keys(3,0x20)),
        new("settings","Shell","Ouvrir les paramètres","global",true,"",9,0x53,"",Array.Empty<(uint,uint)>()),
        new("lock","Shell","Verrouiller l’écran","global",true,"",3,0x4C,"",Array.Empty<(uint,uint)>()),
        new("palette","Shell","Commande rapide","global",true,"",2,0x71,"",Array.Empty<(uint,uint)>()),
        new("wallpaper","Apparence","Changer de fond d’écran","global",true,"",9,0x57,"",Array.Empty<(uint,uint)>()),
        new("overview","Shell","Vue d’ensemble des fenêtres","global",false,"Fixe : Win+Alt+Tab, ou Win+Alt+V si Windows refuse " +
            "la première combinaison.",9,0x09,"Win+Alt+Tab",Keys(9,0x09,0x56)),
        new("capture","Outils","Capturer l’écran","global",true,"",2,0x72,"",Array.Empty<(uint,uint)>()),
        new("pin","Outils","Épingler au premier plan","global",true,"",2,0x77,"",Array.Empty<(uint,uint)>()),
        new("music","Outils","Reconnaître la musique","global",true,"",3,0x4D,"",Array.Empty<(uint,uint)>()),
        new("dictation","Outils","Dictée (touche maintenue)","global",false,
            "Se règle dans Médias et audio › Dictée (touche maintenue).",0,
            0,"",Array.Empty<(uint,uint)>()),
        new("rescue","Secours","Restaurer le bureau","global",false,
            "Réservé à la restauration du bureau : il doit fonctionner même si " +
            "Winlestia ne répond plus.",3,0x08,"Ctrl+Alt+Backspace",Keys(3,0x08)),
        new("tileFocus","Disposition automatique","Passer le focus à la fenêtre voisine","tiling",false,TileReason,3,0,
            "Ctrl+Alt+Flèches",
            Keys(3,0x25,0x26,0x27,0x28)),
        new("tileSwap","Disposition automatique","Échanger avec la fenêtre voisine","tiling",false,TileReason,7,0,
            "Ctrl+Alt+Maj+Flèches",
            Keys(7,0x25,0x26,0x27,0x28)),
        new("tileFloat","Disposition automatique","Basculer la fenêtre en flottant","tiling",false,TileReason,7,0x46,"Ctrl+Alt+Maj+F",
            Keys(
            7,0x46)),
        new("tileGrow","Disposition automatique","Agrandir la zone de la fenêtre","tiling",false,TileReason,7,0xBB,"Ctrl+Alt+Maj+Plus",
            Keys(
            7,0xBB,0x6B)),
        new("tileShrink","Disposition automatique","Réduire la zone de la fenêtre","tiling",false,TileReason,7,0xBD,"Ctrl+Alt+Maj+Moins",
            Keys(7,0xBD,0x6D,0x36)),
        new("tileExclude","Disposition automatique","Exclure l’application de la disposition","tiling",false,TileReason,7,0x58,
            "Ctrl+Alt+Maj+X",Keys(7,0x58)),
    };
    internal static ShortcutDef? Find(string id) => All.FirstOrDefault(d => d.Id == id);
    // Nom affiché de la touche de dictée (code de touche virtuelle).
    internal static string DictationKeyName(int vk) => vk switch
    {
        0xA5 => "AltGr",
        0xA4 => "Alt gauche",
        0xA2 => "Ctrl gauche",
        0xA3
        => "Ctrl droit",
        0xA0 => "Maj gauche",
        0xA1 => "Maj droit",
        0x5B => "Win gauche",
        0x5C => "Win droit",
        0x14 => "Verr. maj.",
        >= 0x70 and <= 0x87 => "F" + (vk - 0x6F),
        >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        _ => "Touche " + vk
    };
}
// Applique un changement de raccourci venant de la page de réglages : valide, rejette les combinaisons réservées à Windows, détecte
// tous les conflits (configurables, fixes et tuilage), relie avec retour arrière, persiste.
internal sealed class ShortcutManager
{
    readonly GlobalShortcut hotkeys; readonly Func<Preferences> prefs; readonly Action save; readonly Action<string>? changed;
    int nonce; ShortcutResult? last; string lastId = "";
    internal ShortcutManager(GlobalShortcut hotkeys, Func<Preferences> prefs, Action save, Action<string>? changed = null)
    {
        this.hotkeys = hotkeys;
        this.prefs = prefs;
        this.save = save;
        this.changed = changed;
    }
    ShortcutPreferences? Pref(string id)
    {
        var p = prefs();
        return id switch
        {
            "dashboard" => p.Shortcut,
            "palette" => p.PaletteShortcut,
            "wallpaper" => p.WallpaperShortcut,
            "capture" => p.CaptureShortcut,
            "pin" => p.PinShortcut,
            "settings" => p.SettingsShortcut,
            "lock" => p.LockShortcut,
            "music" => p.MusicShortcut,
            _ => null
        };
    }
    internal (uint m, uint k) Current(string id)
    {
        if (id == "wallpaper" && hotkeys.WallpaperRegistered)
            return (hotkeys.WallpaperModifiers, hotkeys.WallpaperKey);
        var p = Pref(id);
        return p == null ? (0, 0) : (p.Modifiers, p.Key);
    }
    internal uint[] ExtraOf(string id) => (id == "wallpaper" && hotkeys.WallpaperRegistered ? null : Pref(id))?.Extra
        ?? Array.Empty<uint>();
    internal string ComboOf(ShortcutDef d)
    {
        if (d.Id == "dictation")
            return ShortcutCatalog.DictationKeyName(prefs().DictationKey);
        if (d.Id == "overview" && hotkeys.OverviewCombo.Length > 0)
            return hotkeys.OverviewCombo;
        if (!d.Configurable)
            return d.FixedCombo;
        var c = Current(d.Id);
        return ShortcutCombo.Format(c.m, c.k, ExtraOf(d.Id));
    }
    internal static string DefaultCombo(ShortcutDef d) => d.Id == "dictation" ? "" : d.Configurable
        ? ShortcutCombo.Format(d.DefaultModifiers, d.DefaultKey) : d.FixedCombo;
    internal object[] List() => ShortcutCatalog.All.Select(d => (object)new
    {
        id = d.Id,
        group = d.Group,
        label = d.Label,
        combo = ComboOf(d),
        defaultCombo = DefaultCombo(d),
        configurable = d.Configurable,
        reason = d.Reason,
        scope = d.Scope,
        active = hotkeys.IsActive(d.Id),
        warning = Warning(d)
    }).ToArray();
    // Accord enregistré avant que ces combinaisons soient refusées : signalé, jamais supprimé.
    string Warning(ShortcutDef d) => d.Configurable && Current(d.Id) is var c && ShortcutCombo.ChordTakenByWindows(c.m, c.k, ExtraOf(d.Id))
        ? ShortcutCombo.ChordTakenMessage : "";
    // Raccourcis à une touche que Windows n'a pas accordés (les accords passent par le hook, pas par RegisterHotKey).
    internal (string Id, string Label, string Combo)[] Refused() => ShortcutCatalog.All
        .Where(d => d.Configurable && ExtraOf(d.Id).Length == 0 && Current(d.Id).k != 0 && !hotkeys.IsActive(d.Id))
        .Select(d => (d.Id, d.Label, ComboOf(d))).ToArray();
    internal object Status() => new
    {
        nonce,
        id = lastId,
        ok = last?.Ok ?? true,
        message = last?.Message ?? "",
        conflictId = last?.ConflictId ?? ""
    };
    // Première autre liaison qui utilise déjà cette combinaison (fixes et tuilage inclus), ou null.
    internal ShortcutDef? FindConflict(string id, uint m, uint k, uint[]? extra = null)
    {
        extra ??= Array.Empty<uint>();
        foreach (var d in ShortcutCatalog.All)
        {
            if (d.Id == id)
                continue;
            if (d.Configurable)
            {
                var c = Current(d.Id);
                if (c.m == m && c.k == k && ExtraOf(d.Id).SequenceEqual(extra))
                    return d;
            }
            else if (extra.Length == 0 && (d.Id == "overview" ? hotkeys.OverviewKeys : d.Fixed).Any(f => f.m == m && f.k == k))
                return d;
        }
        return null;
    }
    ShortcutResult Done(string id, ShortcutResult r)
    {
        nonce++;
        last = r;
        lastId = id;
        return r;
    }
    internal ShortcutResult Reset(string id)
    {
        var d = ShortcutCatalog.Find(id);
        if (d == null || !d.Configurable)
            return Done(id, new(false, "Ce raccourci n’est pas modifiable.", ""));
        return Apply(id, ShortcutCombo.Format(d.DefaultModifiers, d.DefaultKey), true);
    }
    internal ShortcutResult Apply(string id, string? combo, bool reset = false)
    {
        var def = ShortcutCatalog.Find(id);
        if (def == null || !def.Configurable)
            return Done(id, new(false, def?.Reason is { Length: > 0 } r ? r : "Ce raccourci n’est pas modifiable.", ""));
        if (!ShortcutCombo.TryParse(combo, out uint m, out uint k, out uint[] extra))
            return Done(id, new(false, "Combinaison non reconnue.", ""));
        if (ShortcutCombo.ChordTakenByWindows(m, k, extra))
            return Done(id, new(false, ShortcutCombo.ChordTakenMessage, ""));
        if (ShortcutCombo.IsWindowsReserved(m, k) || extra.Any(x => ShortcutCombo.IsWindowsReserved(m, x)))
            return Done(id, new(false, "Combinaison réservée par Windows.", ""));
        if (!GlobalShortcut.ValidCombo(m, k, extra))
            return Done(id, new(false, "Cette combinaison n’est pas utilisable.", ""));
        var now = Current(id);
        if (now.m == m && now.k == k && ExtraOf(id).SequenceEqual(extra) && hotkeys.IsActive(id))
            return Done(id, new(true, reset ? "Déjà au réglage d’origine." : "Raccourci inchangé.", ""));
        // Conflit : refus (jamais d'échange silencieux), avec l'identifiant de l'autre action pour que l'interface puisse y mener.
        var clash = FindConflict(id, m, k, extra);
        if (clash != null)
            return Done(id, new(false, "Déjà utilisé par « " + clash.Label
                + " ». Choisissez une autre combinaison ou modifiez d’abord « "
                + clash.Label + " ».", clash.Id));
        // Accord à plusieurs touches : porté par le hook clavier, pas par RegisterHotKey. Touche seule ou modificateur + touche :
        // RegisterHotKey.
        if (extra.Length > 0)
            hotkeys.SetChord(id, m, k, extra);
        else if (!hotkeys.TryRebind(id, m, k, out string error))
            return Done(id, new(false, GlobalShortcut.LastCode == 1409 ? "Une autre application utilise déjà cette combinaison." : error,
                ""));
        else
            ChordMatcher.Shared.Remove(id);
        var p = prefs();
        ShortcutPreferences Made() => new()
        {
            Modifiers = m,
            Key = k,
            Extra = extra
        };
        switch (id)
        {
            case "dashboard":
                var view = p.Shortcut.View;
                p.Shortcut = Made();
                p.Shortcut.View = view;
                p.Shortcut.Normalize();
                break;
            case "palette":
                p.PaletteShortcut = Made();
                break;
            case "wallpaper":
                p.WallpaperShortcut = Made();
                break;
            case "capture":
                p.CaptureShortcut = Made();
                break;
            case "pin":
                p.PinShortcut = Made();
                break;
            case "settings":
                p.SettingsShortcut = Made();
                break;
            case "lock":
                p.LockShortcut = Made();
                break;
            case "music":
                p.MusicShortcut = Made();
                break;
        }
        save();
        changed?.Invoke(id);
        return Done(id, new(true, (reset ? "Raccourci rétabli : " : "Raccourci enregistré : ") + ShortcutCombo.Format(m, k, extra) + ".",
            ""));
    }
}
