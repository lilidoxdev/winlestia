#if WINLESTIA_SELFTEST
// Étape du mode ops : le presse-papiers est gardé par un autre fil, comme le ferait un autre programme.
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    const int HeldShortMs = 700, HeldLongMs = 3000, HeldStallMs = 100;
    static readonly IntPtr MessageOnly = -3;
    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] static extern bool CloseClipboard();

    // Rend la main une fois le presse-papiers pris ; la tâche rendue finit quand il est libéré.
    static async Task<Task> HoldClipboard(int ms)
    {
        var taken = new TaskCompletionSource();
        var freed = new TaskCompletionSource();
        var holder = new Thread(() =>
        {
            // Avec sa propre fenêtre (invisible, messages seulement) : sans fenêtre, tout autre programme pourrait refermer à sa place.
            var window = new HwndSource(0, 0, 0, 0, 0, "tenu", MessageOnly);
            while (!OpenClipboard(window.Handle))
                Thread.Sleep(LoadPollMs);
            taken.SetResult();
            Thread.Sleep(ms);
            CloseClipboard();
            window.Dispose();
            window.Dispatcher.InvokeShutdown();
            freed.SetResult();
        }) { IsBackground = true };
        holder.SetApartmentState(ApartmentState.STA);
        holder.Start();
        await taken.Task;
        return freed.Task;
    }

    // Lecture par le banc lui-même : même attente que le produit, sinon un autre programme fait échouer le banc.
    async Task<int> ClipCount() => (await ClipboardAccess.ReadAsync(Hwnd)).Files.Length;

    const int ClipTries = 6;
    bool ClipBusyTold() => toast?.Visibility == Visibility.Visible && (toastText!.Text == L.T("clip.busy") || ClipLateTold());
    bool ClipLateTold() => toast?.Visibility == Visibility.Visible && toastText!.Text == L.T("clip.late");

    // Un autre programme a gardé le presse-papiers plus longtemps que le produit n'attend : le banc le note et recommence.
    async Task<R> Steady<R>(Func<Task<R>> act, Func<R, bool> disturbed)
    {
        for (int i = 1; ; i++)
        {
            HideToast(null, EventArgs.Empty);
            var got = await act();
            if (i == ClipTries || !disturbed(got))
                return got;
            T("RETRY clipboard kept by another program");
        }
    }

    Task SteadyCopy(bool cut) => Steady(async () => { await CopySelectedAsync(cut); return 0; }, _ => ClipBusyTold());

    Task<OpResult?> SteadyPaste(string? into = null) => Steady(() => PasteAsync(into), _ => ClipBusyTold());

    // PowerShell n'attend pas : illisible (effet 0), ou rien d'écrit (`wrote` absent du presse-papiers).
    Task<string> SteadyPs(string script, string? wrote = null) => Steady(async () =>
    {
        // une lecture refusée (presse-papiers tenu) arrête le script : sinon la liste reviendrait vide, sans erreur, et l'effet correct
        string got = await Ps("$ErrorActionPreference='Stop'; " + script);
        if (wrote == null)
            return got.StartsWith("effect=") && !got.StartsWith("effect=0") ? got : "";
        return (await ClipboardAccess.ReadAsync(Hwnd)).Files.Any(p => p.EndsWith(wrote)) ? got : "";
    }, got => got == "");

    async Task HeldClipboardTest(string folder)
    {
        string into = Path.Combine(folder, "Tenu"), source = Path.Combine(folder, "file016.txt");
        Directory.CreateDirectory(into);
        await Task.Delay(PauseScanMs);
        var at = Target();
        int Pasted() => Directory.GetFiles(into).Length;
        SelectNames(new[] { Path.GetFileName(source) });
        await SteadyCopy(false);

        async Task Try(string name, int ms, Func<Task> act, Func<bool> ok)
        {
            double worst = 0;
            bool told = await Steady(async () =>
            {
                var held = await HoldClipboard(ms);
                var stall = new StallMonitor();
                await act();
                stall.Stop();
                worst = Math.Max(worst, stall.Max);
                bool busy = ClipBusyTold();
                await held;
                return busy;
            }, busy => busy && ms == HeldShortMs);
            Check($"held clipboard: {name}", ok() && told == (ms == HeldLongMs), $"message {told}");
            Check($"held clipboard: {name} does not block the UI", worst < HeldStallMs, $"{worst:F1} ms");
        }

        await Try("paste waits", HeldShortMs, () => PasteAsync(into, at), () => Pasted() == 1);
        await Try("paste gives up", HeldLongMs, () => PasteAsync(into, at), () => Pasted() == 1);
        var inside = new PaneTarget(ActivePane, Active, into, Selection());
        await Try("paste shortcut waits", HeldShortMs, () => PasteLinksAsync(inside), () => Directory.GetFiles(into, "*.lnk").Length == 1);
        await Try("paste shortcut gives up", HeldLongMs, () => PasteLinksAsync(inside), () =>
            Directory.GetFiles(into, "*.lnk").Length == 1);
        bool wrote = false;
        await Try("copy waits", HeldShortMs, async () => wrote = await SetClipboardAsync(new[] { source }, false), () => wrote);
        await Try("copy gives up", HeldLongMs, async () => wrote = await SetClipboardAsync(new[] { source }, false), () => !wrote);
        await Try("cut gives up", HeldLongMs, async () => wrote = await SetClipboardAsync(new[] { source }, true),
            () => !wrote && Active.Find(source)?.CutOpacity == 1.0);
        await Try("cut waits", HeldShortMs, async () => wrote = await SetClipboardAsync(new[] { source }, true),
            () => wrote && Active.Find(source)?.CutOpacity == 0.5);
        await Try("menu opens", HeldShortMs, () =>
        {
            using var menu = BuildMenu(Selection().ToList(), true, false);
            return Task.CompletedTask;
        }, () => true);

        // Copier puis coller aussitôt, presse-papiers pris : le collage attend la copie et ne prend pas les fichiers d'avant.
        var again = await HoldClipboard(HeldShortMs);
        var copy = SetClipboardAsync(new[] { Path.Combine(folder, "file017.txt") }, false);
        await PasteAsync(into, at);
        await copy;
        await again;
        Check("held clipboard: copy then paste uses the new files", File.Exists(Path.Combine(into, "file017.txt")));
        await StuckOwnerTest(Path.Combine(folder, "file018.txt"), into, at);
        await TDelete(new[] { Active.Find(into)! });
    }

    // L'ancien propriétaire se fige une fois l'écriture commencée (imité) : message à chaque essai, puis tout remarche.
    async Task StuckOwnerTest(string source, string into, PaneTarget at)
    {
        string pasted = Path.Combine(into, Path.GetFileName(source));   // absent jusqu'ici
        bool absent = !File.Exists(pasted);
        var sink = ClipboardAccess.Sink;
        using var freed = new ManualResetEventSlim();
        ClipboardAccess.Sink = (_, _, _, turn) =>
        {
            turn.Claim();
            freed.Wait();
            return new(ClipState.Busy);
        };
        var stall = new StallMonitor();
        try
        {
            await Told("copy", late: true, () => SetClipboardAsync(new[] { source }, false));
            await Told("next copy", late: false, () => SetClipboardAsync(new[] { source }, false));
            await Told("next paste", late: false, () => PasteAsync(into, at));
        }
        finally
        {
            stall.Stop();
            freed.Set();
            ClipboardAccess.Sink = sink;
        }
        Check("stuck clipboard owner does not block the UI", stall.Max < HeldStallMs, $"{stall.Max:F1} ms");
        bool wrote = false;
        await Steady(async () => wrote = await SetClipboardAsync(new[] { source }, false), _ => ClipBusyTold());
        await SteadyPaste(into);
        Check("stuck clipboard owner: works again once freed", absent && wrote && File.Exists(pasted), $"{absent} {wrote}");

        async Task Told(string name, bool late, Func<Task> act)
        {
            HideToast(null, EventArgs.Empty);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            await act();
            Check($"stuck clipboard owner: {name} says {(late ? "late" : "busy")}", ClipBusyTold() && ClipLateTold() == late
                && clock.ElapsedMilliseconds < HeldLongMs,
                $"{clock.ElapsedMilliseconds} ms");
        }
    }
}
#endif
