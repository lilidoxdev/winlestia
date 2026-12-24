// C# 12, fichier GlobalShortcut.cs, cible Windows 11 / .NET 8 WPF, deux liaisons RegisterHotKey atomiques indépendantes
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace PanneauxGlass;

public sealed class ShortcutPreferences
{
    public uint Modifiers { get; set; } = 2; public uint Key { get; set; } = 0x70; public string View { get; set; } = "controls";
    // Touches supplémentaires d'un accord (« Ctrl+1+2 » : Key = 1, Extra = [2]). Vide pour tout raccourci classique, donc les
    // réglages enregistrés avant cet ajout restent valides sans migration.
    public uint[] Extra { get; set; } = Array.Empty<uint>();
    public void Normalize()
    {
        Extra ??= Array.Empty<uint>();
        if (!GlobalShortcut.ValidCombo(Modifiers, Key, Extra))
        {
            Modifiers = 2;
            Key = 0x70;
            Extra = Array.Empty<uint>();
        }
        if (!new[] { "home", "controls", "pc", "workspace", "last" }.Contains(View))
            View = "controls";
    }
}
// Quatre liaisons utilisateur partagent une fenêtre de messages : le lanceur (3/4), la palette (5/6), l'épingle (7/8) et la capture
// (9/10). Chaque remplacement réserve la nouvelle combinaison avant de libérer la précédente.
internal sealed class GlobalShortcut : IDisposable
{
    readonly IntPtr window; int customId, paletteId, pinId, captureId, wallpaperId, settingsId; uint modifiers, key, paletteModifiers,
        paletteKey, pinModifiers, pinKey, captureModifiers, captureKey, wallpaperModifiers, wallpaperKey, settingsModifiers, settingsKey;
    bool legacy, rescue;
    // Vue d'ensemble : liaison fixe (id 15), Win+Alt+Tab ou, si Windows la refuse, Win+Alt+V. Texte de la combinaison réellement active.
    const int OverviewBindingId = 15;
    int overviewId; string overviewCombo = ""; (uint m, uint k)[] overviewKeys = Array.Empty<(uint, uint)>();
    // Point d'injection de l'enregistrement : les tests les remplacent (code d'erreur 0 = enregistré) pour ne toucher aucun vrai
    // raccourci. LastCode contient l'erreur Win32 du dernier enregistrement échoué (1409 = déjà pris).
    internal static Func<IntPtr, int, uint, uint, int>? TestRegister; internal static Func<IntPtr, int, bool>? TestUnregister;
    internal static int LastCode;
    static bool Reg(IntPtr w, int id, uint m, uint k)
    {
        if (TestRegister != null)
        {
            LastCode = TestRegister(w, id, m, k);
            return LastCode == 0;
        }
        bool ok = Native.RegisterHotKey(w, id, m, k);
        LastCode = ok ? 0 : Marshal.GetLastWin32Error();
        return ok;
    }
    static void Unreg(IntPtr w, int id)
    {
        if (TestUnregister != null)
        {
            TestUnregister(w, id);
            return;
        }
        Native.UnregisterHotKey(w, id);
    }
    internal string Error { get; private set; } = ""; internal string PaletteError { get; private set; } = ""; internal string PinError
    {
        get; private set;
    } = ""; internal string CaptureError { get; private set; } = ""; internal string WallpaperError
    {
        get;
        private set;
    } = ""; internal string SettingsError { get; private set; } = "";
    internal GlobalShortcut(IntPtr hwnd, ShortcutPreferences preferences) : this(hwnd, preferences, new()
    {
        Modifiers = 2,
        Key = 0x71
    })
    {
    }
    internal GlobalShortcut(IntPtr hwnd, ShortcutPreferences preferences, ShortcutPreferences? palette = null,
        ShortcutPreferences? pin = null, ShortcutPreferences? capture = null, ShortcutPreferences? wallpaper = null,
        ShortcutPreferences? settings = null, ShortcutPreferences? lockKeys = null, ShortcutPreferences? music = null)
    {
        window = hwnd;
        legacy = Reg(window, 1, 0x4003, 0x20);
        rescue = Reg(window, 2, 0x4003, 0x08);
        if (!rescue)
            Store.Log("Raccourci de secours Ctrl + Alt + Retour arrière refusé par Windows (" + LastCode + ")");
        if (!Chord("dashboard", preferences))
            TrySet(preferences.Modifiers, preferences.Key, out _);
        if (palette != null && !Chord("palette", palette))
            TrySetPalette(palette.Modifiers, palette.Key, out _);
        if (pin != null && !Chord("pin", pin))
            TrySetPin(pin.Modifiers, pin.Key, out _);
        if (capture != null && !Chord("capture", capture))
            TrySetCapture(capture.Modifiers, capture.Key, out _);
        if (settings != null && !Chord("settings", settings) && !TrySetSettings(settings.Modifiers, settings.Key, out var settingsFailure))
            Store.Log("Raccourci des paramètres · " + Label(settings.Modifiers, settings.Key) + " refusé : " + settingsFailure);
        if (lockKeys != null && !Chord("lock", lockKeys) && !TrySetLock(lockKeys.Modifiers, lockKeys.Key, out var lockFailure))
            Store.Log("Raccourci de verrouillage · " + Label(lockKeys.Modifiers, lockKeys.Key) + " refusé : " + lockFailure);
        if (music != null && !Chord("music", music) && !TrySetMusic(music.Modifiers, music.Key, out var musicFailure))
            Store.Log("Raccourci de reconnaissance musicale · " + Label(music.Modifiers, music.Key) + " refusé : " + musicFailure);
        if (wallpaper != null && !Chord("wallpaper", wallpaper) && !TrySetWallpaper(wallpaper.Modifiers, wallpaper.Key, out var failure))
        {
            Store.Log("Sélecteur de fonds d’écran · " + Label(wallpaper.Modifiers, wallpaper.Key) + " refusé : " + failure
                + " · repli sur Ctrl + Alt + W");
            if (!TrySetWallpaper(3, 0x57, out failure))
                Store.Log("Sélecteur de fonds d’écran · repli refusé : " + failure);
        }
        TrySetOverview();
    }
    // Accord enregistré au démarrage : confié au hook clavier (voir ChordMatcher), RegisterHotKey n'est pas utilisé pour cette action.
    static bool Chord(string id, ShortcutPreferences p)
    {
        if (p.Extra is not { Length: > 0 } || !ValidCombo(p.Modifiers, p.Key, p.Extra))
            return false;
        ChordMatcher.Shared.Set(id, p.Modifiers, p.Extra.Append(p.Key));
        return true;
    }
    // Bascule une action vers un accord : libère sa liaison RegisterHotKey puis confie l'accord au hook. Pas de retour arrière
    // nécessaire, le hook ne réserve aucun état système.
    internal void SetChord(string id, uint nextModifiers, uint nextKey, uint[] extra)
    {
        Release(id);
        ChordMatcher.Shared.Set(id, nextModifiers, extra.Append(nextKey));
    }
    void Release(string id)
    {
        switch (id)
        {
            case "dashboard":
                if (customId != 0)
                    Unreg(window, customId);
                customId = 0;
                break;
            case "palette":
                if (paletteId != 0)
                    Unreg(window, paletteId);
                paletteId = 0;
                break;
            case "wallpaper":
                if (wallpaperId != 0)
                    Unreg(window, wallpaperId);
                wallpaperId = 0;
                break;
            case "capture":
                if (captureId != 0)
                    Unreg(window, captureId);
                captureId = 0;
                break;
            case "pin":
                if (pinId != 0)
                    Unreg(window, pinId);
                pinId = 0;
                break;
            case "settings":
                if (settingsId != 0)
                    Unreg(window, settingsId);
                settingsId = 0;
                break;
            case "lock":
                if (lockId != 0)
                    Unreg(window, lockId);
                lockId = 0;
                break;
            case "music":
                if (musicId != 0)
                    Unreg(window, musicId);
                musicId = 0;
                break;
        }
    }
    // Enregistrement d'un raccourci en cours : toutes les liaisons RegisterHotKey sont libérées pour que l'interface reçoive les
    // touches (même celles d'un raccourci existant), puis reposées à la fin. Chaque liaison est libérée avant d'être reposée, donc
    // une liaison changée pendant la pause n'est jamais enregistrée deux fois.
    bool suspended;
    internal void SetSuspended(bool value)
    {
        if (suspended == value)
            return;
        suspended = value;
        foreach (var (id, m, k) in Live().ToList())
        {
            if (id == 2)
                continue;   // le secours Ctrl+Alt+Retour arrière reste toujours actif
            Unreg(window, id);
            if (!value)
                Reg(window, id, m, k);
        }
    }
    IEnumerable<(int id, uint m, uint k)> Live()
    {
        if (legacy)
            yield return (1, 0x4003, 0x20);
        if (rescue)
            yield return (2, 0x4003, 0x08);
        if (customId != 0)
            yield return (customId, modifiers | 0x4000, key);
        if (paletteId != 0)
            yield return (paletteId, paletteModifiers | 0x4000, paletteKey);
        if (pinId != 0)
            yield return (pinId, pinModifiers | 0x4000, pinKey);
        if (captureId != 0)
            yield return (captureId, captureModifiers | 0x4000, captureKey);
        if (wallpaperId != 0)
            yield return (wallpaperId, wallpaperModifiers | 0x4000, wallpaperKey);
        if (settingsId != 0)
            yield return (settingsId, settingsModifiers | 0x4000, settingsKey);
        if (lockId != 0)
            yield return (lockId, lockModifiers | 0x4000, lockKey);
        if (musicId != 0)
            yield return (musicId, musicModifiers | 0x4000, musicKey);
        if (overviewId != 0 && overviewKeys.Length > 0)
            yield return (overviewId, overviewKeys[0].m | 0x4000, overviewKeys[0].k);
    }
    // Jamais bloquant : sans raccourci, la Vue d'ensemble reste simplement inaccessible au clavier.
    void TrySetOverview()
    {
        foreach (var (mods, vk, text) in new[] { (9u, 0x09u, "Win+Alt+Tab"), (9u, 0x56u, "Win+Alt+V") })
        {
            if (!Reg(window, OverviewBindingId, mods | 0x4000, vk))
            {
                Store.Log("Vue d’ensemble · " + text + " refusé (" + LastCode + ")");
                continue;
            }
            overviewId = OverviewBindingId;
            overviewCombo = text;
            overviewKeys = new[] { (mods, vk) };
            return;
        }
    }
    internal bool MatchesOverview(int id) => id == overviewId && overviewId != 0;
    internal string OverviewCombo => overviewCombo;
    internal (uint m, uint k)[] OverviewKeys => overviewKeys;
    internal bool Matches(int id) => id == 1 && legacy || id == customId && customId != 0;
    internal bool MatchesPalette(int id) => id == paletteId && paletteId != 0;
    internal bool MatchesPin(int id) => id == pinId && pinId != 0;
    internal bool MatchesCapture(int id) => id == captureId && captureId != 0;
    internal bool MatchesWallpaper(int id) => id == wallpaperId && wallpaperId != 0;
    internal bool MatchesSettings(int id) => id == settingsId && settingsId != 0;
    internal bool SettingsActive => settingsId != 0; internal bool IsActive(string id) => ChordMatcher.Shared.Has(id)
        ? ChordMatcher.Shared.HookActive : id switch
        {
            "dashboard" => customId != 0,
            "palette" => paletteId != 0,
            "wallpaper" => wallpaperId != 0,
            "capture" => captureId != 0,
            "pin" => pinId != 0,
            "settings"
            => settingsId != 0,
            "overview" => overviewId != 0,
            "lock" => lockId != 0,
            "music" => musicId != 0,
            "rescue" => rescue,
            "dashboardFixed" => legacy,
            _ => true
        }; internal bool WallpaperRegistered => wallpaperId != 0;
    internal uint WallpaperModifiers => wallpaperModifiers; internal uint WallpaperKey => wallpaperKey; internal bool WallpaperActive
        => wallpaperId != 0;
    internal bool TrySetWallpaper(uint nextModifiers, uint nextKey, out string error)
    {
        error = "";
        if (!ValidWallpaper(nextModifiers, nextKey))
        {
            error = "Cette combinaison n’est pas utilisable. Ctrl + Alt + Retour arrière est réservé au secours.";
            return false;
        }
        if ((nextModifiers == modifiers && nextKey == key && customId != 0) || (nextModifiers == paletteModifiers && nextKey == paletteKey
            && paletteId != 0) || (nextModifiers == pinModifiers && nextKey == pinKey && pinId != 0) || (nextModifiers == captureModifiers
            && nextKey == captureKey && captureId != 0))
        {
            error = "Cette combinaison est déjà utilisée par Winlestia.";
            return false;
        }
        if (wallpaperId != 0 && nextModifiers == wallpaperModifiers && nextKey == wallpaperKey)
        {
            WallpaperError = "";
            return true;
        }
        int candidate = wallpaperId == 11 ? 12 : 11;
        if (!Reg(window, candidate, nextModifiers | 0x4000, nextKey))
        {
            int code = LastCode;
            error = code == 1409 ? "Cette combinaison est déjà utilisée par une autre application."
                : "Windows refuse cette combinaison ("
                + code + ").";
            WallpaperError = error;
            return false;
        }
        if (wallpaperId != 0)
            Unreg(window, wallpaperId);
        wallpaperId = candidate;
        wallpaperModifiers = nextModifiers;
        wallpaperKey = nextKey;
        WallpaperError = "";
        return true;
    }
    // Reconnaissance musicale : liaisons 18/19, même mécanique que le verrouillage.
    int musicId; uint musicModifiers, musicKey;
    internal bool MatchesMusic(int id) => id == musicId && musicId != 0;
    internal bool TrySetMusic(uint nextModifiers, uint nextKey, out string error)
    {
        error = "";
        if (!ValidWallpaper(nextModifiers, nextKey))
        {
            error = "Cette combinaison n’est pas utilisable.";
            return false;
        }
        if (musicId != 0 && nextModifiers == musicModifiers && nextKey == musicKey)
            return true;
        int candidate = musicId == 18 ? 19 : 18;
        if (!Reg(window, candidate, nextModifiers | 0x4000, nextKey))
        {
            int code = LastCode;
            error = code == 1409 ? "Cette combinaison est déjà utilisée par une autre application."
                : "Windows refuse cette combinaison (" + code + ").";
            return false;
        }
        if (musicId != 0)
            Unreg(window, musicId);
        musicId = candidate;
        musicModifiers = nextModifiers;
        musicKey = nextKey;
        return true;
    }
    // Verrouillage de l'écran : liaisons 16/17, même mécanique que les réglages.
    int lockId; uint lockModifiers, lockKey;
    internal bool MatchesLock(int id) => id == lockId && lockId != 0;
    internal bool TrySetLock(uint nextModifiers, uint nextKey, out string error)
    {
        error = "";
        if (!ValidWallpaper(nextModifiers, nextKey))
        {
            error = "Cette combinaison n’est pas utilisable.";
            return false;
        }
        if (lockId != 0 && nextModifiers == lockModifiers && nextKey == lockKey)
            return true;
        int candidate = lockId == 16 ? 17 : 16;
        if (!Reg(window, candidate, nextModifiers | 0x4000, nextKey))
        {
            int code = LastCode;
            error = code == 1409 ? "Cette combinaison est déjà utilisée par une autre application."
                : "Windows refuse cette combinaison (" + code + ").";
            return false;
        }
        if (lockId != 0)
            Unreg(window, lockId);
        lockId = candidate;
        lockModifiers = nextModifiers;
        lockKey = nextKey;
        return true;
    }
    internal bool TrySetSettings(uint nextModifiers, uint nextKey, out string error)
    {
        error = "";
        if (!ValidWallpaper(nextModifiers, nextKey))
        {
            error = "Cette combinaison n’est pas utilisable.";
            return false;
        }
        if (settingsId != 0 && nextModifiers == settingsModifiers && nextKey == settingsKey)
        {
            SettingsError = "";
            return true;
        }
        int candidate = settingsId == 13 ? 14 : 13;
        if (!Reg(window, candidate, nextModifiers | 0x4000, nextKey))
        {
            int code = LastCode;
            error = code == 1409 ? "Cette combinaison est déjà utilisée par une autre application."
                : "Windows refuse cette combinaison ("
                + code + ").";
            SettingsError = error;
            return false;
        }
        if (settingsId != 0)
            Unreg(window, settingsId);
        settingsId = candidate;
        settingsModifiers = nextModifiers;
        settingsKey = nextKey;
        SettingsError = "";
        return true;
    }
    // Un seul point d'entrée pour la page de réglages : la nouvelle combinaison est enregistrée d'abord, l'ancienne n'est libérée
    // qu'une fois Windows d'accord, donc un refus laisse la liaison précédente intacte (retour arrière par construction).
    // LastCode == 1409 après un retour false signifie qu'une autre application possède la combinaison.
    internal bool TryRebind(string id, uint nextModifiers, uint nextKey, out string error)
    {
        LastCode = 0;
        switch (id)
        {
            case "dashboard":
                return TrySet(nextModifiers, nextKey, out error);
            case "palette":
                return TrySetPalette(nextModifiers, nextKey, out error);
            case "wallpaper":
                return TrySetWallpaper(nextModifiers, nextKey, out error);
            case "capture":
                return TrySetCapture(nextModifiers, nextKey, out error);
            case "pin":
                return TrySetPin(nextModifiers, nextKey, out error);
            case "settings":
                return TrySetSettings(nextModifiers, nextKey, out error);
            case "lock":
                return TrySetLock(nextModifiers, nextKey, out error);
            case "music":
                return TrySetMusic(nextModifiers, nextKey, out error);
            default:
                error = "Ce raccourci n’est pas modifiable.";
                return false;
        }
    }
    internal bool TrySetCapture(uint nextModifiers, uint nextKey, out string error)
    {
        error = "";
        if (!Valid(nextModifiers, nextKey))
        {
            error = "Cette combinaison n’est pas utilisable.";
            return false;
        }
        if ((nextModifiers == modifiers && nextKey == key && customId != 0) || (nextModifiers == paletteModifiers && nextKey == paletteKey
            && paletteId != 0) || (nextModifiers == pinModifiers && nextKey == pinKey && pinId != 0))
        {
            error = "Cette combinaison est déjà utilisée par Winlestia.";
            return false;
        }
        if (captureId != 0 && nextModifiers == captureModifiers && nextKey == captureKey)
        {
            CaptureError = "";
            return true;
        }
        int candidate = captureId == 9 ? 10 : 9;
        if (!Reg(window, candidate, nextModifiers | 0x4000, nextKey))
        {
            int code = LastCode;
            error = code == 1409 ? "Cette combinaison est déjà utilisée par une autre application."
                : "Windows refuse cette combinaison ("
                + code + ").";
            CaptureError = error;
            return false;
        }
        if (captureId != 0)
            Unreg(window, captureId);
        captureId = candidate;
        captureModifiers = nextModifiers;
        captureKey = nextKey;
        CaptureError = "";
        return true;
    }
    internal bool TrySetPin(uint nextModifiers, uint nextKey, out string error)
    {
        error = "";
        if (!Valid(nextModifiers, nextKey))
        {
            error = "Cette combinaison n’est pas utilisable.";
            return false;
        }
        if ((nextModifiers == modifiers && nextKey == key && customId != 0) || (nextModifiers == paletteModifiers && nextKey == paletteKey
            && paletteId != 0))
        {
            error = "Cette combinaison est déjà utilisée par Winlestia.";
            return false;
        }
        if ((nextModifiers == captureModifiers && nextKey == captureKey && captureId != 0))
        {
            error = "Cette combinaison lance déjà la capture.";
            return false;
        }
        if (pinId != 0 && nextModifiers == pinModifiers && nextKey == pinKey)
        {
            PinError = "";
            return true;
        }
        int candidate = pinId == 7 ? 8 : 7;
        if (!Reg(window, candidate, nextModifiers | 0x4000, nextKey))
        {
            int code = LastCode;
            error = code == 1409 ? "Cette combinaison est déjà utilisée par une autre application."
                : "Windows refuse cette combinaison ("
                + code + ").";
            PinError = error;
            return false;
        }
        if (pinId != 0)
            Unreg(window, pinId);
        pinId = candidate;
        pinModifiers = nextModifiers;
        pinKey = nextKey;
        PinError = "";
        return true;
    }
    internal bool TrySet(uint nextModifiers, uint nextKey, out string error)
    {
        error = "";
        if (!Valid(nextModifiers, nextKey))
        {
            error = "Cette combinaison n’est pas utilisable. Ctrl + Alt + Retour arrière est réservé au secours.";
            return false;
        }
        if (nextModifiers == paletteModifiers && nextKey == paletteKey && paletteId != 0)
        {
            error = "Ce raccourci ouvre déjà la commande rapide. Choisis une autre combinaison.";
            return false;
        }
        if (nextModifiers == modifiers && nextKey == key && (customId != 0 || nextModifiers == 3 && nextKey == 0x20 && legacy))
        {
            Error = "";
            return true;
        }
        if (nextModifiers == 3 && nextKey == 0x20 && legacy)
        {
            if (customId != 0)
                Unreg(window, customId);
            customId = 0;
            modifiers = nextModifiers;
            key = nextKey;
            Error = "";
            return true;
        }
        int candidate = customId == 3 ? 4 : 3;
        if (!Reg(window, candidate, nextModifiers | 0x4000, nextKey))
        {
            int code = LastCode;
            error = code == 1409 ? "Ce raccourci est déjà utilisé. Choisis une autre combinaison ; le précédent reste actif."
                : "Windows refuse ce raccourci (" + code + "). Le précédent reste actif.";
            Error = error;
            return false;
        }
        if (customId != 0)
            Unreg(window, customId);
        customId = candidate;
        modifiers = nextModifiers;
        key = nextKey;
        Error = "";
        return true;
    }
    internal bool TrySetPalette(uint nextModifiers, uint nextKey, out string error)
    {
        error = "";
        if (!Valid(nextModifiers, nextKey))
        {
            error = "Cette combinaison n’est pas utilisable. Ctrl + Alt + Retour arrière est réservé au secours.";
            return false;
        }
        if (nextModifiers == modifiers && nextKey == key && customId != 0)
        {
            error = "Cette combinaison ouvre déjà ton espace. Choisis une autre touche.";
            return false;
        }
        if (paletteId != 0 && nextModifiers == paletteModifiers && nextKey == paletteKey)
        {
            PaletteError = "";
            return true;
        }
        int candidate = paletteId == 5 ? 6 : 5;
        if (!Reg(window, candidate, nextModifiers | 0x4000, nextKey))
        {
            int code = LastCode;
            error = code == 1409 ? "Ce raccourci est déjà utilisé. Choisis une autre combinaison ; le précédent reste actif."
                : "Windows refuse ce raccourci (" + code + "). Le précédent reste actif.";
            PaletteError = error;
            return false;
        }
        if (paletteId != 0)
            Unreg(window, paletteId);
        paletteId = candidate;
        paletteModifiers = nextModifiers;
        paletteKey = nextKey;
        PaletteError = "";
        return true;
    }
    // Plus aucun modificateur exigé : touche seule, modificateur + touche ou accord. Restent exclus : les modificateurs eux-mêmes, les
    // boutons de souris, F12 (réservé au débogueur, RegisterHotKey le refuse), Échap seul (il annule l'enregistreur) et le secours.
    internal static bool ValidKey(uint key) => key is >= 0x08 and <= 0xFE && key is not (0x0A or 0x0B or 0x0E or 0x0F or >= 0x10 and <= 0x12
        or 0x5B or 0x5C or 0x7B or >= 0xA0 and <= 0xA5 or 0xE7);
    internal static bool Valid(uint modifiers, uint key) => (modifiers & ~15u) == 0 && ValidKey(key)
        && !(modifiers == 3 && key == 0x08) && !(modifiers == 0 && key == 0x1B);
    internal static bool ValidWallpaper(uint modifiers, uint key) => Valid(modifiers, key);
    // Un accord compte au plus quatre touches non modificatrices, toutes valides et distinctes.
    internal static bool ValidCombo(uint modifiers, uint key, uint[]? extra)
    {
        extra ??= Array.Empty<uint>();
        // Un accord sans modificateur (A+B) se déclencherait en tapant « ab » : au moins un modificateur dès qu'il y a une touche en plus.
        return Valid(modifiers, key) && (extra.Length == 0 || modifiers != 0) && extra.Length <= 3 && extra.All(ValidKey)
            && !extra.Contains(key)
            && extra.Distinct().Count() == extra.Length;
    }
    internal static IEnumerable<uint> Keys => Enumerable.Range(0x70, 24).Where(k => k != 0x7B).Concat(Enumerable.Range(0x41,
        26)).Concat(Enumerable.Range(0x30, 10)).Append(0x20).Select(k => (uint)k);
    internal static string KeyName(uint key) => ShortcutCombo.KeyText(key);
    internal static string Label(uint modifiers, uint key) => ((modifiers & 2) != 0 ? "Ctrl + " : "") + ((modifiers & 1) != 0 ? "Alt + "
        : "") + ((modifiers & 4) != 0 ? "Maj + " : "") + ((modifiers & 8) != 0 ? "Win + " : "") + KeyName(key);
    public void Dispose()
    {
        if (customId != 0)
            Unreg(window, customId);
        if (paletteId != 0)
            Unreg(window, paletteId);
        if (pinId != 0)
            Unreg(window, pinId);
        if (captureId != 0)
            Unreg(window, captureId);
        if (wallpaperId != 0)
            Unreg(window, wallpaperId);
        if (settingsId != 0)
            Unreg(window, settingsId);
        if (overviewId != 0)
            Unreg(window, overviewId);
        if (lockId != 0)
            Unreg(window, lockId);
        if (musicId != 0)
            Unreg(window, musicId);
        if (legacy)
            Unreg(window, 1);
        if (rescue)
            Unreg(window, 2);
    }
}
