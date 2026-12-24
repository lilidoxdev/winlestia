using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using WinlestiaFiles;
using Xunit;

namespace Winlestia.Tests;

// Presse-papiers simulé ; le vrai, gardé par un autre fil, est éprouvé par le mode ops du banc.
public sealed class FilesClipboardAccessTests : IDisposable
{
    static readonly ClipFiles Busy = new(ClipState.Busy, Array.Empty<string>()), Some = new(ClipState.Done, new[] { @"C:\a" }, 2, 7);
    readonly (Func<IntPtr, ClipFiles>, Func<IntPtr, (uint, byte[])[], uint?, ClipTurn, ClipWrite>) real = (ClipboardAccess.Source,
        ClipboardAccess.Sink);

    public void Dispose()
    {
        (ClipboardAccess.Source, ClipboardAccess.Sink) = real;
    }

    // Coller des fichiers coupés vide ensuite le presse-papiers : un Ctrl+C encore en attente doit quand même aboutir.
    [Fact]
    public async Task Vider_apres_un_collage_ne_supplante_pas_une_copie_en_attente()
    {
        bool free = false;
        var refused = new TaskCompletionSource();
        var calls = new List<uint?>();
        ClipboardAccess.Sink = (_, _, only, turn) =>
        {
            if (!Volatile.Read(ref free))
            {
                refused.TrySetResult();
                return new(ClipState.Busy);
            }
            if (!turn.Claim())
                return new(ClipState.Replaced);
            lock (calls)
                calls.Add(only);
            return new(only == null ? ClipState.Done : ClipState.Replaced, 9);
        };
        var copy = ClipboardAccess.WriteTextAsync(IntPtr.Zero, "1");
        await refused.Task;
        var clear = ClipboardAccess.ClearAsync(IntPtr.Zero, 7);
        Volatile.Write(ref free, true);
        Assert.Equal(ClipState.Done, (await copy).State);
        await clear;
        Assert.Equal(new uint?[] { null, 7 }, calls);   // la copie d'abord, puis le vidage, qui verra que le contenu a changé
    }

    // Un vidage en attente cède à une copie demandée après lui.
    [Fact]
    public async Task Une_copie_prend_la_place_d_un_vidage_en_attente()
    {
        var refused = new TaskCompletionSource();
        ClipboardAccess.Sink = (_, _, only, _) =>
        {
            refused.TrySetResult();
            return new(only == null ? ClipState.Done : ClipState.Busy);
        };
        var clear = ClipboardAccess.ClearAsync(IntPtr.Zero, 7);
        await refused.Task;
        Assert.Equal(ClipState.Done, (await ClipboardAccess.WriteTextAsync(IntPtr.Zero, "1")).State);
        Assert.Equal(ClipState.Replaced, (await clear).State);
    }

    // Le programme propriétaire du presse-papiers se réveille après l'abandon : « occupé » a été annoncé, plus rien ne doit être écrit.
    [Fact]
    public async Task Apres_l_abandon_la_tache_n_ecrit_plus()
    {
        using var wake = new ManualResetEventSlim();
        var late = new TaskCompletionSource<bool>();
        ClipboardAccess.Sink = (_, _, _, turn) =>
        {
            wake.Wait();
            bool wrote = turn.Claim();
            late.SetResult(wrote);
            return new(wrote ? ClipState.Done : ClipState.Replaced);
        };
        Assert.Equal(ClipState.Busy, (await ClipboardAccess.WriteTextAsync(IntPtr.Zero, "1")).State);
        wake.Set();
        Assert.False(await late.Task);
    }

    [Fact]
    public async Task Une_tentative_en_cours_n_ecrit_pas_par_dessus_une_copie_plus_recente()
    {
        using var wake = new ManualResetEventSlim();
        var started = new TaskCompletionSource();
        var written = new List<string>();
        ClipboardAccess.Sink = (_, data, _, turn) =>
        {
            started.TrySetResult();
            wake.Wait();
            if (!turn.Claim())
                return new(ClipState.Replaced);
            lock (written)
                written.Add(Encoding.Unicode.GetString(data[0].Item2).TrimEnd('\0'));
            return new(ClipState.Done);
        };
        var first = ClipboardAccess.WriteTextAsync(IntPtr.Zero, "1");
        await started.Task;
        var second = ClipboardAccess.WriteTextAsync(IntPtr.Zero, "2");
        wake.Set();
        Assert.Equal(ClipState.Replaced, (await first).State);
        Assert.Equal(ClipState.Done, (await second).State);
        Assert.Equal(new[] { "2" }, written);
    }

    // Une écriture lente, mais finie avant la limite, rend son vrai résultat, jamais un faux « occupé ».
    [Fact]
    public async Task Une_ecriture_commencee_rend_son_vrai_resultat()
    {
        ClipboardAccess.Sink = (_, _, _, turn) =>
        {
            Assert.True(turn.Claim());
            Thread.Sleep(600);
            return new(ClipState.Done, 9);
        };
        Assert.Equal(new ClipWrite(ClipState.Done, 9), await ClipboardAccess.WriteTextAsync(IntPtr.Zero, "1"));
    }

    [Fact]
    public async Task Relit_tant_que_le_presse_papiers_est_pris()
    {
        int reads = 0;
        ClipboardAccess.Source = _ => ++reads < 3 ? Busy : Some;
        Assert.Same(Some, await ClipboardAccess.ReadAsync(IntPtr.Zero));
        Assert.Equal(3, reads);
    }

    [Fact]
    public async Task Renonce_apres_un_delai_borne()
    {
        ClipboardAccess.Sink = (_, _, _, _) => new(ClipState.Busy);
        ClipboardAccess.Source = _ => Busy;
        var clock = Stopwatch.StartNew();
        Assert.Equal(ClipState.Busy, (await ClipboardAccess.ReadAsync(IntPtr.Zero)).State);
        Assert.Equal(ClipState.Busy, (await ClipboardAccess.WriteTextAsync(IntPtr.Zero, "x")).State);
        Assert.InRange(clock.ElapsedMilliseconds, 2 * ClipboardAccess.WaitMs - 200, 15000);
    }

    [Fact]
    public async Task La_derniere_copie_gagne_et_le_collage_l_attend()
    {
        bool free = false;
        var refused = new TaskCompletionSource();
        var written = new List<string>();
        ClipboardAccess.Sink = (_, data, _, _) =>
        {
            if (!Volatile.Read(ref free))
            {
                refused.TrySetResult();
                return new(ClipState.Busy);
            }
            lock (written)
                written.Add(Encoding.Unicode.GetString(data[0].Item2).TrimEnd('\0'));
            return new(ClipState.Done, 9);
        };
        ClipboardAccess.Source = _ => { lock (written) return new(ClipState.Done, written.ToArray()); };
        var first = ClipboardAccess.WriteTextAsync(IntPtr.Zero, "1");
        var second = ClipboardAccess.WriteTextAsync(IntPtr.Zero, "2");
        var paste = ClipboardAccess.ReadAsync(IntPtr.Zero);
        await refused.Task;   // la première a trouvé le presse-papiers pris
        Volatile.Write(ref free, true);
        Assert.Equal(ClipState.Replaced, (await first).State);
        Assert.Equal(new ClipWrite(ClipState.Done, 9), await second);
        Assert.Equal(new[] { "2" }, (await paste).Files);
    }

    // L'ancien propriétaire, prévenu par le vidage, tarde : l'abandon arrive trop tard, sinon le presse-papiers resterait vide.
    [Fact]
    public void Un_abandon_pendant_le_vidage_n_empeche_plus_l_ecriture()
    {
        var turn = new ClipTurn(() => true);
        bool abandoned = true;
        var done = ClipboardAccess.Fill(turn, () =>
        {
            abandoned = turn.Abandon();
            return true;
        }, () => new(ClipState.Done, 9));
        Assert.False(abandoned);
        Assert.Equal(new ClipWrite(ClipState.Done, 9), done);
    }

    [Fact]
    public void Une_demande_abandonnee_ne_vide_rien()
    {
        var turn = new ClipTurn(() => true);
        Assert.True(turn.Abandon());
        bool emptied = false;
        Assert.Equal(ClipState.Replaced, ClipboardAccess.Fill(turn, () => emptied = true, () => new(ClipState.Done)).State);
        Assert.False(emptied);
    }

    // Copie impossible, puis vidage : le Ctrl+V qui attendait ne doit pas coller les fichiers d'avant.
    [Fact]
    public async Task Un_vidage_ne_masque_pas_l_echec_de_la_copie_d_avant()
    {
        using var stuck = new ManualResetEventSlim();
        ClipboardAccess.Sink = (_, _, only, _) =>
        {
            if (only == null)
                stuck.Wait();
            return new(ClipState.Replaced);
        };
        ClipboardAccess.Source = _ => Some;
        var copy = ClipboardAccess.WriteTextAsync(IntPtr.Zero, "x");
        var clear = ClipboardAccess.ClearAsync(IntPtr.Zero, 7);
        var paste = ClipboardAccess.ReadAsync(IntPtr.Zero);
        Assert.Equal(ClipState.Busy, (await copy).State);
        Assert.Equal(ClipState.Busy, (await clear).State);
        Assert.Empty((await paste).Files);
        stuck.Set();
    }

    // L'ancien propriétaire ne répond plus alors que l'écriture a commencé : « occupé » à temps, essais suivants compris, sans empiler
    // d'appels bloqués ni figer le fil d'interface, et tout remarche dès qu'il se libère.
    [Fact]
    public void Un_proprietaire_bloque_pendant_l_ecriture_ne_fait_attendre_personne() => Sta.Run(() =>
    {
        using var freed = new ManualResetEventSlim();
        int writes = 0, reads = 0;
        ClipboardAccess.Sink = (_, _, _, turn) =>
        {
            Interlocked.Increment(ref writes);
            Assert.True(turn.Claim());
            freed.Wait();
            return new(ClipState.Done, 9);
        };
        ClipboardAccess.Source = _ => { Interlocked.Increment(ref reads); return Some; };
        var ui = Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(ui));
        long worst = 0, last = Environment.TickCount64;
        var beat = new DispatcherTimer(TimeSpan.FromMilliseconds(20), DispatcherPriority.Send, (_, _) =>
        {
            long now = Environment.TickCount64;
            (worst, last) = (Math.Max(worst, now - last), now);
        }, ui);
        var frame = new DispatcherFrame();
        var all = Steps();
        all.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        Dispatcher.PushFrame(frame);
        beat.Stop();
        all.GetAwaiter().GetResult();
        Assert.InRange(worst, 0, 1000);

        async Task Steps()
        {
            try
            {
                // Commencée, la première peut encore aboutir : le dire, sans annoncer un échec. Les suivantes, elles, n'ont rien écrit.
                await Refused(async () => (await ClipboardAccess.WriteTextAsync(IntPtr.Zero, "1")).State, ClipState.Late);
                await Refused(async () => (await ClipboardAccess.WriteTextAsync(IntPtr.Zero, "2")).State);
                await Refused(async () => (await ClipboardAccess.ReadAsync(IntPtr.Zero)).State);
                Assert.Equal((1, 0), (writes, reads));
            }
            finally { freed.Set(); }
            Assert.Equal(ClipState.Done, (await ClipboardAccess.WriteTextAsync(IntPtr.Zero, "3")).State);
            Assert.Same(Some, await ClipboardAccess.ReadAsync(IntPtr.Zero));
        }

        static async Task Refused(Func<Task<ClipState>> act, ClipState expected = ClipState.Busy)
        {
            var clock = Stopwatch.StartNew();
            var state = act();
            Assert.Same(state, await Task.WhenAny(state, Task.Delay(8000)));
            Assert.Equal(expected, await state);
            Assert.InRange(clock.ElapsedMilliseconds, 0, ClipboardAccess.WaitMs + 1000);
        }
    });

    // Copie commencée mais sans réponse : ni le vidage ni le Ctrl+V qui suivent ne la prennent pour réussie.
    [Fact]
    public async Task Une_copie_encore_en_cours_empeche_de_coller_les_fichiers_d_avant()
    {
        using var stuck = new ManualResetEventSlim();
        ClipboardAccess.Sink = (_, _, only, turn) =>
        {
            if (only == null && turn.Claim())
                stuck.Wait();
            return new(ClipState.Done);
        };
        ClipboardAccess.Source = _ => Some;
        var copy = ClipboardAccess.WriteTextAsync(IntPtr.Zero, "x");
        var clear = ClipboardAccess.ClearAsync(IntPtr.Zero, 7);
        var paste = ClipboardAccess.ReadAsync(IntPtr.Zero);
        var (written, cleared, pasted) = (await copy, await clear, await paste);
        stuck.Set();   // avant les contrôles : un échec ne doit pas laisser l'écriture bloquée
        Assert.Equal((ClipState.Late, ClipState.Late, 0), (written.State, cleared.State, pasted.Files.Length));
    }

    // Une copie plus récente a été demandée pendant le vidage : la première ne laisse pas ses fichiers à coller.
    [Fact]
    public void Une_copie_depassee_pendant_le_vidage_n_ecrit_rien()
    {
        bool wanted = true, wrote = false;
        var done = ClipboardAccess.Fill(new ClipTurn(() => wanted), () => !(wanted = false), () =>
        {
            wrote = true;
            return new(ClipState.Done);
        });
        Assert.Equal(ClipState.Replaced, done.State);
        Assert.False(wrote);
    }

    [Fact]
    public void Chemins_au_format_de_Windows()
    {
        var drop = ClipboardAccess.DropFiles(new[] { @"C:\é", @"D:\b" });
        Assert.Equal((20, 1), (BitConverter.ToInt32(drop, 0), BitConverter.ToInt32(drop, 16)));
        Assert.Equal("C:\\é\0D:\\b\0\0", Encoding.Unicode.GetString(drop, 20, drop.Length - 20));
    }

    [Fact]
    public async Task Rien_a_coller_ne_relit_pas()
    {
        int reads = 0;
        ClipboardAccess.Source = _ => { reads++; return new(ClipState.Empty, Array.Empty<string>()); };
        Assert.Equal(ClipState.Empty, (await ClipboardAccess.ReadAsync(IntPtr.Zero)).State);
        Assert.Equal(1, reads);
    }
}
