// C# 12 / ScreenFrameReservations.cs / appbars Windows. Appartiennent à l'OS, retirées automatiquement à la fin du processus.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
namespace PanneauxGlass;

internal sealed class ScreenFrameReservations : IDisposable
{
    // Sonde périodique du plein écran : assez fréquente pour libérer l'espace réservé vite, sans charger le thread UI.
    const int FullscreenCheckMs = 400;
    // Regroupe les rafales d'événements de fenêtres en un seul recalcul des réservations d'écran.
    const int ChangeDebounceMs = 160;

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo
    {
        public int Size; public Native.Rect Monitor, Work; public uint Flags;
    }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Native.Point point, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);

    sealed class Edge : IDisposable
    {
        readonly HwndSource source; readonly Forms.Screen screen; readonly uint edge, message;
        readonly uint explorerRestart = TaskbarNative.RegisterWindowMessage("TaskbarCreated"); readonly Func<int> insetOf; bool placing, closed;
        Native.Rect last;
        // Relances de ABM_SETPOS quand Windows a effacé la zone de travail ; remis à 0 dès qu'elle reflète la réservation.
        int repairs, lastInset = -1;
        internal Forms.Screen Screen => screen;
        internal Edge(Forms.Screen screen, uint edge, Func<int> insetOf)
        {
            this.screen = screen;
            this.edge = edge;
            this.insetOf = insetOf;
            source = new HwndSource(new HwndSourceParameters("Winlestia · marge du cadre")
            {
                WindowStyle = unchecked((int)0x80000000),
                ExtendedWindowStyle = 0x08000080,
                Width = 1,
                Height = 1
            });
            source.AddHook(Hook);
            message = TaskbarNative.RegisterWindowMessage("PanneauxFrame-" + source.Handle);
            var data = TaskbarNative.Data(source.Handle);
            data.Callback = message;
            if (TaskbarNative.SHAppBarMessage(0, ref data) == UIntPtr.Zero)
                throw new InvalidOperationException("Réservation du cadre refusée.");
            Place();
        }
        // Recalcule l'épaisseur voulue (cadre ou barre fixe) ; sans effet si le rectangle réservé ne change pas.
        internal void Refresh() => Place();
        void Place()
        {
            if (placing || closed)
                return;
            placing = true;
            try
            {
                int inset = insetOf();
                if (inset != lastInset)
                {
                    lastInset = inset;
                    repairs = 0;   // nouvelle épaisseur demandée : nouveau budget de relances (jamais remis à 0 par SPI_SETWORKAREA)
                }
                var b = screen.Bounds;
                var data = TaskbarNative.Data(source.Handle);
                data.Edge = edge;
                data.Rect = new()
                {
                    Left = b.Left,
                    Top = b.Top,
                    Right = b.Right,
                    Bottom = b.Bottom
                };
                TaskbarNative.SHAppBarMessage(2, ref data);
                switch (edge)
                {
                    case 0:
                        data.Rect.Right = data.Rect.Left + inset;
                        break;
                    case 1:
                        data.Rect.Bottom = data.Rect.Top + inset;
                        break;
                    case 2:
                        data.Rect.Left = data.Rect.Right - inset;
                        break;
                    case 3:
                        data.Rect = DockBarGeometry.BottomRect(data.Rect, inset);
                        break;
                }
                // Explorer peut réinitialiser la zone de travail (barre Windows masquée) sans toucher à la liste des appbars :
                // si elle ne reflète plus notre réservation, ABM_SETPOS est renvoyé (3 essais au plus, sans minuterie).
                bool stale = !Same(data.Rect, last) || (last.Right > last.Left && !DockBarGeometry.Honoured(edge, last, WorkOf())
                    && repairs++ < 3);
                if (stale)
                {
                    TaskbarNative.SHAppBarMessage(3, ref data);
                    last = data.Rect;
                    TaskbarNative.SetWindowPos(source.Handle, IntPtr.Zero, last.Left, last.Top, Math.Max(1, last.Right - last.Left),
                        Math.Max(1, last.Bottom - last.Top), 0x14);
                    if (edge == 3)
                        Store.Log($"Réservation du bord bas {screen.DeviceName} : {last.Left},{last.Top},{last.Right},{last.Bottom} "
                            + $"(px physiques, épaisseur {inset}, zone de travail {WorkOf().Top}..{WorkOf().Bottom})");
                }
                else if (last.Right > last.Left && DockBarGeometry.Honoured(edge, last, WorkOf()))
                    repairs = 0;
            }
            finally { placing = false; }
        }
        // Zone de travail vivante du moniteur de l'écran (Forms.Screen peut garder une valeur en cache).
        Native.Rect WorkOf()
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            var b = screen.Bounds;
            if (GetMonitorInfoW(MonitorFromPoint(new Native.Point { X = b.Left + 10, Y = b.Top + 10 }, 2), ref info))
                return info.Work;
            var w = screen.WorkingArea;
            return new Native.Rect { Left = w.Left, Top = w.Top, Right = w.Right, Bottom = w.Bottom };
        }
        IntPtr Hook(IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled)
        {
            // WM_SETTINGCHANGE / SPI_SETWORKAREA : la zone de travail a changé, on vérifie qu'elle contient toujours la réservation.
            if ((uint)msg == message && wp.ToInt32() == 1 || msg == 0x1A && wp.ToInt32() == 0x2F)
                source.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)Place);
            else if ((uint)msg == explorerRestart && !closed)
            {
                var data = TaskbarNative.Data(source.Handle);
                data.Callback = message;
                TaskbarNative.SHAppBarMessage(0, ref data);
                last = default;
                repairs = 0;
                source.Dispatcher.BeginInvoke((Action)Place);
            }
            return IntPtr.Zero;
        }
        public void Dispose()
        {
            if (closed)
                return;
            closed = true;
            var data = TaskbarNative.Data(source.Handle);
            TaskbarNative.SHAppBarMessage(1, ref data);
            source.RemoveHook(Hook);
            source.Dispose();
        }
    }
    // Barre fixe du dock (mode non masqué) : réservation du bord bas de l'écran du dock, pleine largeur. Sans cadre, un appbar
    // propre ; avec le cadre, c'est l'appbar bas du cadre de cet écran qui prend la plus grande des deux épaisseurs.
    // `barScreen` reste le nom demandé par le dock (jamais réécrit par la résolution) : l'écran retrouvé sous ce nom reprend la barre.
    // `barBounds` : dernières limites connues de l'écran résolu, pour le retrouver si Windows renumérote \.\DISPLAYn après un branchement.
    Edge? barEdge; string barScreen = ""; double barLogical; BarScreenResolver.Box? barBounds;
    static string ScreenKey(Forms.Screen screen) => screen.DeviceName;
    Forms.Screen? BarTarget()
    {
        if (barLogical <= 0)
            return null;
        var screens = Forms.Screen.AllScreens;
        int at = BarScreenResolver.Resolve(barScreen, barBounds, screens.Select(s => (s.DeviceName,
            new BarScreenResolver.Box(s.Bounds.Left, s.Bounds.Top, s.Bounds.Width, s.Bounds.Height), s.Primary)).ToArray());
        return at < 0 ? null : screens[at];
    }
    int InsetFor(Forms.Screen screen, uint edge)
    {
        double scale = TaskbarNative.Scale(screen);
        bool bar = edge == 3 && barLogical > 0 && BarTarget() is { } target && ScreenKey(target) == ScreenKey(screen);
        return edge == 3 ? DockBarGeometry.BottomInset(enabled, Store.State.FrameThickness, bar ? barLogical : 0, scale)
            : DockBarGeometry.FrameInset(Store.State.FrameThickness, scale);
    }
    void DisposeBar()
    {
        barEdge?.Dispose();
        barEdge = null;
    }
    // Aligne les appbars sur la barre voulue : idempotent (rien n'est renvoyé à Windows si les rectangles sont identiques).
    void SyncBar()
    {
        if (disposed)
            return;
        foreach (var edge in edges)
            edge.Refresh();
        var target = BarTarget();
        if (enabled || target == null)
        {
            DisposeBar();
            return;
        }
        barBounds = new(target.Bounds.Left, target.Bounds.Top, target.Bounds.Width, target.Bounds.Height);
        if (barEdge != null && ScreenKey(barEdge.Screen) != ScreenKey(target))
            DisposeBar();
        try
        {
            if (barEdge == null)
                barEdge = new Edge(target, 3, () => InsetFor(target, 3));
            else
                barEdge.Refresh();
        }
        catch (InvalidOperationException) { barEdge = null; }
    }
    // `logicalHeight` : hauteur logique de la barre (bande du cadre incluse), 0 = pas de barre fixe. Appelé par le pipe.
    internal void SetDockBar(string screenName, double logicalHeight)
    {
        logicalHeight = logicalHeight > 0 && logicalHeight < 4000 ? logicalHeight : 0;
        if (screenName == barScreen && logicalHeight == barLogical)
            return;
        Store.Log(logicalHeight > 0 ? $"Barre fixe du dock : réservation demandée sur « {screenName} » ({logicalHeight} px logiques, cadre "
            + (enabled ? "actif" : "coupé") + ")" : "Barre fixe du dock : réservation libérée");
        if (screenName != barScreen)
            barBounds = null;
        barScreen = screenName;
        barLogical = logicalHeight;
        SyncBar();
        if (enabled)
            foreach (var window in TaskbarNative.Applications())
                Constrain(window.Handle);
        RefitMaximized();
    }
    // Un coup, sans minuterie : Windows ne réajuste pas toujours les fenêtres maximisées quand la zone de travail change ;
    // celles dont le haut/bas s'écarte de la zone de travail de leur écran (au-delà des bordures invisibles) y sont recalées.
    // Plein écran (fenêtre = écran entier), réduites et nos fenêtres : ignorées.
    static void RefitMaximized()
    {
        foreach (var window in TaskbarNative.Applications())
        {
            var h = window.Handle;
            if (!Native.IsWindow(h) || Native.Owns(h) || !IsZoomed(h) || TaskbarNative.IsIconic(h) || !TaskbarNative.GetWindowRect(h, out var rect))
                continue;
            var screen = Forms.Screen.FromHandle(h);
            var bounds = screen.Bounds;
            if (rect.Left <= bounds.Left && rect.Top <= bounds.Top && rect.Right >= bounds.Right && rect.Bottom >= bounds.Bottom)
                continue;
            var area = screen.WorkingArea;
            if (Math.Abs(rect.Bottom - area.Bottom) <= 16 && Math.Abs(rect.Top - area.Top) <= 16)
                continue;
            TaskbarNative.SetWindowPos(h, IntPtr.Zero, area.Left, area.Top, area.Width, area.Height, 0x14);
        }
    }
    // Libère tout de suite l'espace de la barre fixe (retour de la barre Windows, arrêt du moteur).
    internal void ReleaseBar()
    {
        if (barLogical > 0)
            Store.Log("Barre fixe du dock : réservation libérée (barre Windows rétablie ou arrêt)");
        barLogical = 0;
        barScreen = "";
        barBounds = null;
        SyncBar();
        RefitMaximized();
    }
    readonly List<Edge> edges = new(); readonly Dictionary<IntPtr, (Native.Rect original, Native.Rect placed)> adjusted = new();
    readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    readonly DispatcherTimer fullscreenCheck = new() { Interval = TimeSpan.FromMilliseconds(FullscreenCheckMs) };
    readonly DispatcherTimer changes = new() { Interval = TimeSpan.FromMilliseconds(ChangeDebounceMs) };
    readonly TaskbarNative.WinEvent callback;
    readonly List<IntPtr> hooks = new(); readonly HashSet<IntPtr> pending = new(); bool enabled, disposed;
    internal ScreenFrameReservations()
    {
        fullscreenCheck.Tick += (_, _) => Constrain(Native.GetForegroundWindow());
        callback = (_, kind, h, obj, child, _, _) =>
        {
            if (h == IntPtr.Zero || obj != 0 || child != 0 || Native.Owns(h))
                return;
            dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
            {
                if (!enabled || disposed)
                    return;
                pending.Add(h);
                changes.Stop();
                changes.Start();
            }));
        };
        changes.Tick += (_, _) => { changes.Stop(); foreach (var h in pending.ToArray()) Constrain(h); pending.Clear(); };
    }
    internal void Enable(bool constrainWindows = true)
    {
        if (enabled || disposed)
            return;
        enabled = true;
        try
        {
            DisposeBar();
            foreach (var screen in Forms.Screen.AllScreens)
                for (uint edge = 0; edge < 4; edge++)
                {
                    uint side = edge;   // copie : la lambda ne doit pas capturer la variable de boucle
                    edges.Add(new Edge(screen, side, () => InsetFor(screen, side)));
                }
            if (!constrainWindows)
                return;
            fullscreenCheck.Start();
            foreach (uint kind in new uint[] { 3, 0x000B, 0x8002 })
                hooks.Add(TaskbarNative.SetWinEventHook(kind, kind, IntPtr.Zero, callback, 0, 0, 0));
            foreach (var window in TaskbarNative.Applications())
                Constrain(window.Handle);
        }
        catch { Disable(); throw; }
    }
    internal void UpdateThickness()
    {
        if (enabled)
        {
            foreach (var edge in edges)
                edge.Refresh();
            foreach (var window in TaskbarNative.Applications())
                Constrain(window.Handle);
        }
    }
    internal void DisplaysChanged()
    {
        if (!enabled)
        {
            DisposeBar();
            SyncBar();
            RefitMaximized();   // la barre a pu changer d'écran : les fenêtres maximisées ne passent pas sous elle
            return;
        }
        Disable(true);
        Enable();
        RefitMaximized();
    }
    static bool Same(Native.Rect a, Native.Rect b) => a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr Style(IntPtr h, int index);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out Native.Rect rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref Native.Point point);
    readonly Dictionary<IntPtr, (IntPtr original, string shape)> rounded = new();
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    static extern int ExtendedBounds(IntPtr h, int attribute,
        out Native.Rect value, int size);
    [DllImport("gdi32.dll")] static extern bool EqualRgn(IntPtr first, IntPtr second);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int ew, int eh);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr value);
    [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr h, IntPtr region);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h, IntPtr region, bool redraw);
    void RestoreRound(IntPtr h)
    {
        if (!rounded.Remove(h, out var saved))
            return;
        if (!Native.IsWindow(h) || SetWindowRgn(h, saved.original, true) == 0)
        {
            if (saved.original != IntPtr.Zero)
                DeleteObject(saved.original);
        }
    }
    void RoundMaximized(IntPtr h)
    {
        if (!IsZoomed(h))
        {
            RestoreRound(h);
            return;
        }
        var origin = new Native.Point();
        var screenBounds = Forms.Screen.FromHandle(h).Bounds;
        if (GetClientRect(h, out var client) && ClientToScreen(h, ref origin) && Math.Abs(origin.X - screenBounds.Left) <= 2
            && Math.Abs(origin.Y - screenBounds.Top) <= 2 && Math.Abs(origin.X + client.Right - screenBounds.Right) <= 2
            && Math.Abs(origin.Y + client.Bottom - screenBounds.Bottom) <= 2)
        {
            RestoreRound(h);
            return;
        }
        if (!TaskbarNative.GetWindowRect(h, out var rect))
            return;
        var screen = Forms.Screen.FromHandle(h);
        var area = screen.WorkingArea;
        int radius = (int)Math.Round(26 * TaskbarNative.Scale(screen));
        int left = Math.Max(0, area.Left - rect.Left), top = Math.Max(0, area.Top - rect.Top), right = Math.Min(rect.Right - rect.Left,
            area.Right - rect.Left), bottom = Math.Min(rect.Bottom - rect.Top, area.Bottom - rect.Top);
        // Les bordures de redimensionnement natives sont hors du cadre DWM visible ; on découpe l'intersection visible.
        if (ExtendedBounds(h, 9, out var visible, Marshal.SizeOf<Native.Rect>()) == 0)
        {
            left = Math.Max(left, visible.Left - rect.Left);
            top = Math.Max(top, visible.Top - rect.Top);
            right = Math.Min(right, visible.Right - rect.Left);
            bottom = Math.Min(bottom, visible.Bottom - rect.Top);
        }
        if (right <= left || bottom <= top)
            return;
        string shape = $"{left},{top},{right},{bottom},{radius}";
        rounded.TryGetValue(h, out var previous);
        var region = CreateRoundRectRgn(left, top, right + 1, bottom + 1, radius * 2, radius * 2);
        if (region == IntPtr.Zero)
            return;
        if (previous.shape == shape)
        {
            var actual = CreateRectRgn(0, 0, 0, 0);
            bool matches = GetWindowRgn(h, actual) != 0 && EqualRgn(actual, region);
            DeleteObject(actual);
            if (matches)
            {
                DeleteObject(region);
                return;
            }
        }
        IntPtr original = previous.original;
        if (!rounded.ContainsKey(h))
        {
            original = CreateRectRgn(0, 0, 0, 0);
            if (GetWindowRgn(h, original) == 0)
            {
                DeleteObject(original);
                original = IntPtr.Zero;
            }
        }
        if (SetWindowRgn(h, region, true) != 0)
            rounded[h] = (original, shape);
        else
        {
            DeleteObject(region);
            if (!rounded.ContainsKey(h) && original != IntPtr.Zero)
                DeleteObject(original);
        }
    }
    void Constrain(IntPtr h)
    {
        if (!enabled || !Native.IsWindow(h) || !TaskbarNative.IsWindowVisible(h) || TaskbarNative.IsIconic(h) || Native.Owns(h))
            return;
        if ((Style(h, -16).ToInt64() & 0x40000000) != 0 || (Native.ExtendedStyle(h) & 0x80) != 0
            || string.IsNullOrWhiteSpace(Native.Title(h))
            || TaskbarNative.ClassName(h) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
            return;
        RoundMaximized(h);
        if (IsZoomed(h))
            return;
        if (!TaskbarNative.GetWindowRect(h, out var rect))
            return;
        var screen = Forms.Screen.FromHandle(h);
        var bounds = screen.Bounds;
        var origin = new Native.Point();
        if (GetClientRect(h, out var client) && ClientToScreen(h, ref origin) && origin.X <= bounds.Left + 1 && origin.Y <= bounds.Top + 1
            && origin.X + client.Right >= bounds.Right - 1 && origin.Y + client.Bottom >= bounds.Bottom - 1)
            return;
        var area = screen.WorkingArea;
        int w = Math.Min(rect.Right - rect.Left, area.Width), height = Math.Min(rect.Bottom - rect.Top, area.Height);
        if (w < 40 || height < 40)
            return;
        int x = Math.Clamp(rect.Left, area.Left, area.Right - w), y = Math.Clamp(rect.Top, area.Top, area.Bottom - height);
        var next = new Native.Rect { Left = x, Top = y, Right = x + w, Bottom = y + height };
        if (Same(rect, next))
            return;
        if (!adjusted.ContainsKey(h))
            adjusted[h] = (rect, next);
        else
            adjusted[h] = (adjusted[h].original, next);
        TaskbarNative.SetWindowPos(h, IntPtr.Zero, x, y, w, height, 0x14);
    }
    // keepBar : le cadre est coupé mais la barre fixe du dock garde sa réservation (cycle normal du pipe). Par défaut tout est libéré.
    internal void Disable(bool keepBar = false)
    {
        // Déjà coupé et barre gérée par SetDockBar : rien à resynchroniser (évite un ABM_QUERYPOS à chaque message du pipe).
        if (keepBar && !enabled)
            return;
        foreach (var h in rounded.Keys.ToArray())
            RestoreRound(h);
        enabled = false;
        fullscreenCheck.Stop();
        changes.Stop();
        pending.Clear();
        foreach (var hook in hooks)
            if (hook != IntPtr.Zero)
                TaskbarNative.UnhookWinEvent(hook);
        hooks.Clear();
        foreach (var edge in edges)
            edge.Dispose();
        edges.Clear();
        if (keepBar)
            SyncBar();
        else
            ReleaseBar();
        foreach (var item in adjusted)
            if (Native.IsWindow(item.Key) && !IsZoomed(item.Key) && TaskbarNative.GetWindowRect(item.Key, out var rect) && Same(rect,
                item.Value.placed))
            {
                var old = item.Value.original;
                TaskbarNative.SetWindowPos(item.Key, IntPtr.Zero, old.Left, old.Top, old.Right - old.Left, old.Bottom - old.Top, 0x14);
            }
        adjusted.Clear();
    }
    public void Dispose()
    {
        if (disposed)
            return;
        Disable();
        disposed = true;
    }
}

// Résolution pure de l'écran de la barre fixe : le nom exact d'abord ; sinon les mêmes limites (écran renuméroté par Windows) ;
// sinon aucun écran (jamais de repli sur l'écran principal : réserver un bord sur le mauvais écran déplacerait les fenêtres).
// Nom vide = pas de préférence : écran principal.
internal static class BarScreenResolver
{
    internal readonly record struct Box(int Left, int Top, int Width, int Height);
    internal static int Resolve(string name, Box? lastBounds, IReadOnlyList<(string Name, Box Bounds, bool Primary)> screens)
    {
        if (string.IsNullOrEmpty(name))
            return IndexWhere(screens, s => s.Primary);
        int at = IndexWhere(screens, s => s.Name == name);
        // Windows peut renuméroter \.\DISPLAYn : si l'écran du même nom a d'autres limites que les dernières connues alors qu'un
        // autre écran a exactement ces limites, c'est ce dernier. Un simple changement de résolution du même moniteur reste sur le nom.
        if (lastBounds is { } box && (at < 0 || screens[at].Bounds != box))
        {
            int other = IndexWhere(screens, s => s.Bounds == box);
            if (other >= 0)
                return other;
        }
        return at;
    }
    static int IndexWhere(IReadOnlyList<(string Name, Box Bounds, bool Primary)> screens, Func<(string Name, Box Bounds, bool Primary), bool> test)
    {
        for (int i = 0; i < screens.Count; i++)
            if (test(screens[i]))
                return i;
        return -1;
    }
}
