// C# 12, fichier ChordMatcher.cs, cible Windows 11 / .NET 8, raccourcis à plusieurs touches (Ctrl+1+2) que RegisterHotKey ne sait pas
// porter.
// Pas de hook propre : WindowsDockKey (le hook WH_KEYBOARD_LL déjà installé pour la touche Windows) lui transmet chaque touche.
// Sans accord enregistré, Feed rend la main immédiatement.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace PanneauxGlass;

internal sealed class ChordMatcher
{
    internal static readonly ChordMatcher Shared = new();
    sealed record Chord(string Id, uint Modifiers, uint[] Keys);
    readonly object gate = new();
    readonly List<Chord> chords = new();
    readonly HashSet<uint> held = new();
    readonly HashSet<uint> swallowed = new();
    bool latched;
    volatile bool suspended, hookActive;
    // Vérifie qu'une touche retenue est réellement enfoncée (un relâchement perdu, par exemple pendant Win+L, ne doit pas la figer).
    internal Func<uint, bool>? IsPhysicallyDown = Physical;
    // Vrai tant que la politique de la touche Windows avale Win : le système la lit alors relâchée.
    internal Func<bool>? RetainsWin;
    // Appelé par le hook sur le thread de l'interface, donc après que la politique de la touche Windows a traité la touche de l'accord.
    internal Action<string>? Fired
    {
        get => fired == null ? null : Deliver;
        set => fired = value;
    }
    Action<string>? fired;
    int winReleases;
    (string Id, int Releases)? pendingWin;
    // Win ne compte que si elle est toujours tenue : une Win périmée, que la politique vient d'abandonner, n'est plus ni retenue ni
    // enfoncée alors qu'aucun relâchement n'est passé ici. L'accord est alors écarté.
    void Deliver(string id)
    {
        lock (gate)
        {
            if (pendingWin is { } pending && pending.Id == id)
            {
                pendingWin = null;
                if (pending.Releases == winReleases && RetainsWin != null && !RetainsWin() && IsPhysicallyDown != null
                    && !IsPhysicallyDown(0x5B))
                {
                    held.Remove(0x5B);
                    return;
                }
            }
        }
        fired?.Invoke(id);
    }
    // Pendant l'enregistrement d'un raccourci : rien ne se déclenche et aucune touche n'est avalée.
    internal bool Suspended
    {
        get => suspended;
        set
        {
            suspended = value;
            lock (gate)
                Reset();
        }
    }
    // Vrai tant que le hook clavier tourne ; sinon les accords enregistrés sont inactifs.
    internal bool HookActive
    {
        get => hookActive;
        set => hookActive = value;
    }
    internal bool Has(string id)
    {
        lock (gate)
            return chords.Any(c => c.Id == id);
    }
    internal void Set(string id, uint modifiers, IEnumerable<uint> keys)
    {
        lock (gate)
        {
            chords.RemoveAll(c => c.Id == id);
            chords.Add(new Chord(id, modifiers, keys.Distinct().OrderBy(k => k).ToArray()));
            Reset();
        }
    }
    internal void Remove(string id)
    {
        lock (gate)
        {
            chords.RemoveAll(c => c.Id == id);
            Reset();
        }
    }
    internal void Clear()
    {
        lock (gate)
        {
            chords.Clear();
            Reset();
        }
    }
    void Reset()
    {
        held.Clear();
        swallowed.Clear();
        latched = false;
    }
    // Droite et gauche comptent pour la même touche ; Win est 0x5B.
    internal static uint Normalize(uint vk) => vk switch
    {
        0xA0 or 0xA1 => 0x10,
        0xA2 or 0xA3 => 0x11,
        0xA4 or 0xA5 => 0x12,
        0x5C => 0x5B,
        _ => vk
    };
    static uint ModifierBit(uint vk) => vk switch
    {
        0x5B => 8u,
        0x11 => 2u,
        0x12 => 1u,
        0x10 => 4u,
        _ => 0u
    };
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    static bool Physical(uint vk) => vk == 0x5B ? (GetAsyncKeyState(0x5B) & 0x8000) != 0 || (GetAsyncKeyState(0x5C) & 0x8000) != 0
        : (GetAsyncKeyState((int)vk) & 0x8000) != 0;
    // Id de l'accord complété par cette touche (une seule fois par appui) ; Swallow vrai pour la touche non modificatrice qui le complète
    // et pour ses répétitions et son relâchement.
    internal (string? Id, bool Swallow) Feed(uint rawKey, bool up)
    {
        if (suspended)
            return (null, false);
        lock (gate)
        {
            if (chords.Count == 0)
                return (null, false);
            uint vk = Normalize(rawKey);
            if (up)
            {
                held.Remove(vk);
                latched = false;
                if (vk == 0x5B)
                    winReleases++;
                return (null, swallowed.Remove(vk));
            }
            // Un relâchement perdu (Win+L, changement de focus) ne doit ni figer une touche ni manger son prochain appui.
            if (IsPhysicallyDown != null)
            {
                bool retained = RetainsWin?.Invoke() == true;
                // Une touche avalée ici se lit « relâchée » : elle reste tenue tant qu'une autre touche de l'accord l'est réellement.
                bool anchored = held.Any(k => k != vk && !swallowed.Contains(k) && (k == 0x5B && retained || IsPhysicallyDown(k)));
                bool Gone(uint k) => k != vk && !(anchored && swallowed.Contains(k)) && !IsPhysicallyDown(k);
                foreach (uint k in held.Where(k => !(k == 0x5B && retained) && Gone(k)).ToList())
                    held.Remove(k);
                swallowed.RemoveWhere(Gone);
            }
            if (swallowed.Contains(vk))
                return (null, true);
            held.Add(vk);
            if (latched)
                return (null, false);
            uint mods = 0;
            var others = new List<uint>();
            foreach (uint k in held)
            {
                uint bit = ModifierBit(k);
                if (bit != 0)
                    mods |= bit;
                else
                    others.Add(k);
            }
            others.Sort();
            foreach (var c in chords)
            {
                if (c.Modifiers != mods || !c.Keys.SequenceEqual(others))
                    continue;
                latched = true;
                if ((c.Modifiers & 8) != 0)
                    pendingWin = (c.Id, winReleases);
                bool key = ModifierBit(vk) == 0;
                if (key)
                    swallowed.Add(vk);
                return (c.Id, key);
            }
            return (null, false);
        }
    }
}
