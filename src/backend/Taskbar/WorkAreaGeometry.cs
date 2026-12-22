// C# 12 / WorkAreaGeometry.cs / calculs purs de la zone de travail système (aucun appel système) + accès Win32 minimal.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
namespace PanneauxGlass;

internal static class WorkAreaGeometry
{
    // Zone de travail voulue : limites physiques de l'écran moins l'épaisseur réservée sur chaque bord (jamais négative, jamais vide).
    internal static Native.Rect Target(Native.Rect bounds, int left, int top, int right, int bottom)
    {
        int width = Math.Max(1, bounds.Right - bounds.Left), height = Math.Max(1, bounds.Bottom - bounds.Top);
        left = Math.Clamp(left, 0, width - 1);
        top = Math.Clamp(top, 0, height - 1);
        right = Math.Clamp(right, 0, width - left - 1);
        bottom = Math.Clamp(bottom, 0, height - top - 1);
        return new Native.Rect { Left = bounds.Left + left, Top = bounds.Top + top, Right = bounds.Right - right, Bottom = bounds.Bottom - bottom };
    }

    // Vrai si la zone de travail actuelle diffère de la cible : seule condition d'écriture (jamais d'écriture inutile).
    internal static bool NeedsWrite(Native.Rect current, Native.Rect target)
        => current.Left != target.Left || current.Top != target.Top || current.Right != target.Right || current.Bottom != target.Bottom;

    // Garde anti-boucle : au plus `limit` écritures par fenêtre glissante de `windowMs`. Un refus ne bloque rien durablement :
    // le prochain événement après la fenêtre repasse.
    internal sealed class WriteGuard
    {
        readonly int limit; readonly long windowMs; readonly Queue<long> writes = new();
        internal WriteGuard(int limit = 6, long windowMs = 1000) { this.limit = limit; this.windowMs = windowMs; }
        internal bool CanWrite(long nowMs)
        {
            while (writes.Count > 0 && nowMs - writes.Peek() >= windowMs)
                writes.Dequeue();
            return writes.Count < limit;
        }
        // Enregistre une écriture réussie.
        internal void Record(long nowMs) => writes.Enqueue(nowMs);
        // Délai (ms) avant que la fenêtre libère une écriture ; 0 si une écriture est déjà permise.
        internal long RetryAfterMs(long nowMs) => CanWrite(nowMs) ? 0 : writes.Peek() + windowMs - nowMs;
        internal bool Allow(long nowMs)
        {
            if (!CanWrite(nowMs))
                return false;
            Record(nowMs);
            return true;
        }
    }

    // Abandon face à un autre auteur (Explorer, barre masquée) qui remet la zone pleine : une écriture suivie d'un retour arrière
    // dans `conflictMs` est un conflit ; `maxConflicts` conflits dans `windowMs` suspendent l'imposition (jamais de bras de fer).
    // Reprise sur demande explicite (Reset) : activation/désactivation du cadre, barre fixe, changement d'affichage.
    internal sealed class Backoff
    {
        readonly int maxConflicts; readonly long windowMs, conflictMs; readonly Queue<long> conflicts = new(); long lastWrite = long.MinValue;
        internal Backoff(int maxConflicts = 4, long windowMs = 10000, long conflictMs = 3000)
        { this.maxConflicts = maxConflicts; this.windowMs = windowMs; this.conflictMs = conflictMs; }
        internal bool Suspended { get; private set; }
        // Appelé quand la zone vivante diffère de la cible : faux = ne pas écrire (suspendu). `justSuspended` vrai une seule fois.
        internal bool ShouldWrite(long nowMs, out bool justSuspended)
        {
            justSuspended = false;
            if (Suspended)
                return false;
            if (lastWrite != long.MinValue && nowMs - lastWrite < conflictMs)
            {
                conflicts.Enqueue(nowMs);
                while (conflicts.Count > 0 && nowMs - conflicts.Peek() >= windowMs)
                    conflicts.Dequeue();
                if (conflicts.Count >= maxConflicts)
                {
                    Suspended = justSuspended = true;
                    return false;
                }
            }
            return true;
        }
        internal void Wrote(long nowMs) => lastWrite = nowMs;
        internal void Reset() { Suspended = false; conflicts.Clear(); lastWrite = long.MinValue; }
    }
}

internal static class WorkAreaNative
{
    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo { public int Size; public Native.Rect Monitor, Work; public uint Flags; }
    delegate bool MonitorEnum(IntPtr monitor, IntPtr dc, ref Native.Rect rect, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnum callback, IntPtr data);
    [DllImport("user32.dll")] static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Native.Point point, uint flags);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] static extern bool SystemParametersInfo(uint action, uint param, ref Native.Rect rect, uint flags);

    // Zone de travail vivante du moniteur contenant `bounds` ; false si introuvable.
    internal static bool TryGet(Native.Rect bounds, out Native.Rect work)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        work = default;
        if (!GetMonitorInfoW(MonitorFromPoint(new Native.Point { X = bounds.Left + 10, Y = bounds.Top + 10 }, 2), ref info))
            return false;
        work = info.Work;
        return true;
    }

    // SPI_SETWORKAREA : s'applique au moniteur qui contient le rectangle. SPIF_SENDCHANGE = diffusion de WM_SETTINGCHANGE.
    // Sans diffusion (pas de SPIF_SENDCHANGE) : la diffusion fait redimensionner les fenêtres maximisées, ce qui pousse Explorer
    // (barre masquée) à remettre la zone pleine, en boucle. Les maximisées sont recalées par ScreenFrameReservations.RefitMaximized.
    internal static bool Set(Native.Rect work) => SystemParametersInfo(0x2F, 0, ref work, 0);

    // Rend à chaque moniteur sa zone de travail complète (secours, arrêt) ; l'Explorateur recalcule ensuite sa propre barre.
    internal static void ResetAll()
    {
        try
        {
            var monitors = new List<Native.Rect>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr dc, ref Native.Rect rect, IntPtr data) =>
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                if (GetMonitorInfoW(m, ref info))
                    monitors.Add(info.Work.Left == info.Monitor.Left && info.Work.Top == info.Monitor.Top && info.Work.Right == info.Monitor.Right
                        && info.Work.Bottom == info.Monitor.Bottom ? default : info.Monitor);
                return true;
            }, IntPtr.Zero);
            foreach (var bounds in monitors)
                if (bounds.Right > bounds.Left)
                    Set(bounds);
        }
        catch (Exception)
        {
            // Secours : ne jamais bloquer le rétablissement de la barre Windows.
        }
    }
}
