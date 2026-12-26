// language: C# 12, file: AltTabPolicy.cs, target: Windows 11 / .NET 8, Alt+Tab de Winlestia : clavier et liste, logique pure
using System;
using System.Collections.Generic;
using System.Linq;

namespace PanneauxGlass;

internal enum AltTabAction
{
    None, Start, Next, Previous, Left, Right, Up, Down, Commit, Cancel, Close
}

// `Dummy` : injecter une touche neutre, sans quoi le relâchement d'Alt ouvrirait le menu de l'application.
internal readonly record struct AltTabDecision(bool Consume, AltTabAction Action = AltTabAction.None, bool Reverse = false,
    bool Sticky = false, bool Dummy = false);

// Machine à états nourrie des évènements du clavier (touches injectées déjà écartées). Aucune lecture système : `down` lit l'état
// d'une touche déjà transmise à Windows, `allowed` dit si Winlestia peut prendre l'Alt+Tab. Un refus est tenu jusqu'au relâchement
// d'Alt, pour que Windows reçoive une séquence cohérente. Ni Alt, ni Ctrl, ni Maj n'est jamais avalé.
internal sealed class AltTabPolicy
{
    enum Mode
    {
        Idle, Passthrough, Hold, Sticky
    }
    Mode mode;
    // Touches dont l'appui a été avalé : leur relâchement l'est aussi, quel que soit l'état entre-temps.
    readonly HashSet<byte> eaten = new();
    internal bool Active => mode is Mode.Hold or Mode.Sticky;
    internal bool Sticky => mode == Mode.Sticky;

    const byte Tab = 0x09, Enter = 0x0D, Escape = 0x1B, Space = 0x20, Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28,
        Delete = 0x2E, LWin = 0x5B, RWin = 0x5C, LShift = 0xA0, RShift = 0xA1, LCtrl = 0xA2, RCtrl = 0xA3, LAlt = 0xA4, RAlt = 0xA5;

    static bool Modifier(byte key) => key is >= 0x10 and <= 0x12 or >= LShift and <= RAlt or 0x14;
    // Volume, média, capture d'écran : laissées au système pendant une session.
    static bool System(byte key) => key is >= 0xAD and <= 0xB7 or 0x2C;

    internal AltTabDecision Feed(byte key, bool up, Func<byte, bool> down, Func<bool> allowed, bool winHeld = false)
    {
        if (up)
        {
            if (key is LAlt or RAlt or 0x12)
            {
                // L'état de la touche relâchée se lit encore enfoncé dans le hook : seul l'autre Alt compte.
                if (key != 0x12 && down(key == LAlt ? RAlt : LAlt))
                    return default;
                bool commit = mode == Mode.Hold;
                if (mode != Mode.Sticky)
                    mode = Mode.Idle;
                return commit ? new(false, AltTabAction.Commit) : default;
            }
            return new(eaten.Remove(key));
        }
        // Un appui transmis à Windows annule un avalement resté ouvert (relâchement perdu) : sinon la touche resterait enfoncée.
        eaten.Remove(key);
        bool alt = down(LAlt) || down(RAlt);
        // Relâchement d'Alt perdu (bureau sécurisé, fenêtre élevée) : on repart de zéro.
        if (!alt && mode == Mode.Passthrough)
            mode = Mode.Idle;
        if (mode == Mode.Passthrough)
            return default;
        if (mode == Mode.Idle)
        {
            if (key != Tab || !alt)
                return default;
            bool ctrl = down(LCtrl) || down(RCtrl);
            // AltGr (clavier AZERTY) = Ctrl gauche + Alt droit : indistinguable, donc laissé à Windows.
            bool altGr = down(RAlt) && down(LCtrl) && !down(LAlt);
            if (winHeld || down(LWin) || down(RWin) || altGr || !allowed())
            {
                mode = Mode.Passthrough;
                return default;
            }
            mode = ctrl ? Mode.Sticky : Mode.Hold;
            eaten.Add(key);
            return new(true, AltTabAction.Start, down(LShift) || down(RShift), ctrl, true);
        }
        if (mode == Mode.Hold && !alt)
        {
            // Alt n'est plus enfoncé sans qu'on ait vu son relâchement : la session est abandonnée.
            mode = Mode.Idle;
            return new(false, AltTabAction.Cancel);
        }
        if (key is LWin or RWin)
        {
            mode = Mode.Idle;
            return new(false, AltTabAction.Cancel);
        }
        if (Modifier(key) || System(key))
            return default;
        eaten.Add(key);
        AltTabAction action = key switch
        {
            Tab => down(LShift) || down(RShift) ? AltTabAction.Previous : AltTabAction.Next,
            Left => AltTabAction.Left,
            Right => AltTabAction.Right,
            Up => AltTabAction.Up,
            Down => AltTabAction.Down,
            Delete => AltTabAction.Close,
            Enter or Space => AltTabAction.Commit,
            Escape => AltTabAction.Cancel,
            _ => AltTabAction.None
        };
        if (action is AltTabAction.Commit or AltTabAction.Cancel)
            mode = Mode.Idle;
        return new(true, action);
    }

    // Fin imposée (clic, verrouillage, changement de bureau, interface perdue) : la session se termine, les relâchements des
    // touches avalées le restent.
    internal void End()
    {
        if (Active)
            mode = Mode.Idle;
    }
    internal void Reset()
    {
        mode = Mode.Idle;
        eaten.Clear();
    }
}

// Une fenêtre de premier niveau telle que lue. `Representative` : fenêtre que désigne la marche propriétaire racine /
// GetLastActivePopup (la règle d'Alt+Tab) ; seule celle-là figure dans la liste.
internal sealed record AltTabRaw(long Hwnd, string Title, string Class, uint Pid, long ExStyle, bool Visible, bool Cloaked,
    long Representative, bool Minimized);

internal static class AltTabList
{
    internal const int MaxWindows = 60;
    const long ToolWindow = 0x80, AppWindow = 0x40000, NoActivate = 0x08000000;

    internal static bool AppLike(long exStyle) => (exStyle & AppWindow) != 0 || (exStyle & (ToolWindow | NoActivate)) == 0;

    // Nos propres processus (`shellPids`) : seules les vraies fenêtres d'application (WS_EX_APPWINDOW), que les surfaces du
    // shell n'ont pas. Aucun filtre sur le titre : un onglet ou un dossier peut porter n'importe quel nom.
    internal static bool Eligible(AltTabRaw w, ISet<uint> shellPids) =>
        w.Visible && !w.Cloaked && w.Representative == w.Hwnd && AppLike(w.ExStyle)
        && (!shellPids.Contains(w.Pid) || (w.ExStyle & AppWindow) != 0)
        && !string.IsNullOrWhiteSpace(w.Title)
        && w.Class is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd");

    // La règle d'Alt+Tab : depuis le propriétaire racine, suivre les derniers popups actifs jusqu'au premier visible qui soit
    // une fenêtre d'application ; à défaut (popup outil ou non activable), le propriétaire racine visible.
    internal static long Representative(long root, Func<long, long> lastPopup, Func<long, bool> visible, Func<long, bool> appLike)
    {
        long walk = root, next;
        for (int i = 0; i < 32 && (next = lastPopup(walk)) != walk; i++)
        {
            if (visible(next) && appLike(next))
                return next;
            walk = next;
        }
        return visible(root) ? root : walk;
    }

    // `windows` en ordre Z ; `recent` : poignées par dernier premier plan (une fenêtre toujours au-dessus ne passe pas en tête
    // pour autant). La fenêtre active est toujours première.
    internal static AltTabRaw[] Order(IEnumerable<AltTabRaw> windows, ISet<uint> shellPids, IReadOnlyList<long> recent,
        long foreground)
    {
        int Rank(AltTabRaw w)
        {
            if (w.Hwnd == foreground)
                return -1;
            for (int i = 0; i < recent.Count; i++)
                if (recent[i] == w.Hwnd)
                    return i;
            return int.MaxValue;
        }
        return windows.Where(w => Eligible(w, shellPids)).DistinctBy(w => w.Hwnd).OrderBy(Rank).Take(MaxWindows).ToArray();
    }
}

// Sélection d'une session : index dans une liste de poignées.
internal sealed class AltTabSelection
{
    readonly List<long> items;
    internal int Index
    {
        get; private set;
    }
    internal int Count => items.Count;
    internal long Current => items.Count > 0 ? items[Index] : 0;
    internal IReadOnlyList<long> Items => items;

    // `foregroundListed` : la première fenêtre est la fenêtre active ; Alt+Tab vise alors la précédente.
    internal AltTabSelection(IEnumerable<long> windows, bool foregroundListed, bool reverse)
    {
        items = windows.ToList();
        Index = items.Count < 2 ? 0 : reverse ? items.Count - 1 : foregroundListed ? 1 : 0;
    }
    internal void Step(int delta)
    {
        if (items.Count > 0)
            Index = ((Index + delta) % items.Count + items.Count) % items.Count;
    }
    internal bool Select(long window)
    {
        int at = items.IndexOf(window);
        if (at < 0)
            return false;
        Index = at;
        return true;
    }
    internal bool Remove(long window)
    {
        int at = items.IndexOf(window);
        if (at < 0)
            return false;
        items.RemoveAt(at);
        if (at < Index)
            Index--;
        Index = Math.Clamp(Index, 0, Math.Max(0, items.Count - 1));
        return true;
    }
}
