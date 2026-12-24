// Presse-papiers sans jamais bloquer le fil d'interface. Une seule porte pour les fichiers et le texte copiés par l'application.
//   HasFiles()                       des fichiers sont annoncés (n'ouvre pas le presse-papiers : ne peut pas attendre).
//   await ReadAsync(fenêtre)            fichiers et effet demandé ; State = Busy si un autre programme garde le presse-papiers.
//   await WriteFilesAsync / WriteTextAsync / ClearAsync     Done, Busy, Late si l'écriture commencée peut encore aboutir,
//                                   ou Replaced si une écriture plus récente a pris la place.
//
// API directe plutôt que System.Windows.Clipboard : WPF écrit en deux temps (OleSetClipboard, puis Flush). Entre les deux, le programme
// qui surveille le presse-papiers (historique de Windows, Winlestia…) l'ouvre et demande les données à notre fil d'interface, qui
// dort en attendant que ce programme le referme : jusqu'à une seconde d'arrêt par essai, puis un échec. Ici tout est écrit d'un coup.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace WinlestiaFiles;

internal enum ClipState
{
    Done, Empty, Busy, Late, Replaced
}

internal readonly record struct ClipWrite(ClipState State, uint Sequence = 0)
{
    // Rien ne dit que le presse-papiers contient ce qui a été copié.
    internal bool Unsure => State is ClipState.Busy or ClipState.Late;
}

internal sealed record ClipFiles(ClipState State, string[] Files, int Effect = 1, uint Sequence = 0);

// Le droit d'écrire d'une tentative. Une copie plus récente ou un abandon le retire, jusqu'à la prise (Claim) juste avant l'écriture.
internal sealed class ClipTurn
{
    readonly Func<bool> wanted;
    int state;   // 0 : en attente, 1 : écrit, 2 : abandonné

    internal ClipTurn(Func<bool> wanted) => this.wanted = wanted;

    internal bool Wanted => wanted();
    internal bool Claim() => wanted() && Interlocked.CompareExchange(ref state, 1, 0) == 0;
    // Faux si l'écriture a déjà commencé : son résultat est alors le vrai.
    internal bool Abandon() => Interlocked.CompareExchange(ref state, 2, 0) == 0;
}

internal static class ClipboardAccess
{
    internal const int WaitMs = 2000;
    const int RetryMs = 100;
    // Lecture : au-delà, le programme propriétaire ne répond plus. Plus long que WaitMs, car il peut préparer ses données à ce moment.
    const int AnswerLimitMs = 5000;
    const uint CF_UNICODETEXT = 13, CF_HDROP = 15, GMEM_MOVEABLE = 2;
    const int DropHeader = 20;   // taille de DROPFILES
    static readonly uint effectFormat = RegisterClipboardFormatW("Preferred DropEffect"),
        nameFormat = RegisterClipboardFormatW("FileNameW");
    static readonly ClipFiles busy = new(ClipState.Busy, Array.Empty<string>()), empty = new(ClipState.Empty, Array.Empty<string>());

    // Remplacés dans les tests.
    internal static Func<bool> HasFiles = () => IsClipboardFormatAvailable(CF_HDROP);
    internal static Func<IntPtr, ClipFiles> Source = Read;
    internal static Func<IntPtr, (uint, byte[])[], uint?, ClipTurn, ClipWrite> Sink = Write;

    static Task<ClipWrite> writing = Task.FromResult(new ClipWrite(ClipState.Done));
    static int ticket;
    // Dernier appel à Windows. Bloqué par le propriétaire du presse-papiers, il le garde ouvert : aucun autre ne part avant sa fin.
    static readonly object gate = new();
    static Task held = Task.CompletedTask;

    static Task<T>? Start<T>(Func<T> call)
    {
        lock (gate)
        {
            if (!held.IsCompleted)
                return null;
            var task = Task.Run(call);
            held = task;
            return task;
        }
    }

    static async Task<bool> Ends(Task task, long ms) => await Task.WhenAny(task, Task.Delay((int)Math.Max(ms, RetryMs))) == task;

    internal static async Task<ClipFiles> ReadAsync(IntPtr owner)
    {
        // Ctrl+C puis Ctrl+V : le collage attend la copie en cours, sinon il collerait les fichiers d'avant.
        if (!writing.IsCompleted && (await writing).Unsure)
            return empty;
        var clock = Stopwatch.StartNew();
        while (true)
        {
            if (Start(() => Source(owner)) is { } read)
            {
                if (!await Ends(read, AnswerLimitMs))
                {
                    Perf.Log("clipboard read: no answer");
                    return busy;
                }
                var got = await read;
                if (got.State != ClipState.Busy)
                    return got;
            }
            if (clock.ElapsedMilliseconds >= WaitMs)
                return busy;
            Perf.Log("clipboard read retry");
            await Task.Delay(RetryMs);
        }
    }

    internal static Task<ClipWrite> WriteFilesAsync(IntPtr owner, IReadOnlyList<string> paths, bool cut) =>
        Queue(owner, (CF_HDROP, DropFiles(paths)), (effectFormat, BitConverter.GetBytes(cut ? 2 : 1)), (nameFormat, Text(paths[0])));

    internal static Task<ClipWrite> WriteTextAsync(IntPtr owner, string text) => Queue(owner, (CF_UNICODETEXT, Text(text)));

    // Vide le presse-papiers s'il contient encore ce qui a été lu. Passe après les copies déjà demandées, sans jamais en supplanter une.
    internal static Task<ClipWrite> ClearAsync(IntPtr owner, uint sequence) =>
        writing = ClearCore(writing, writing.IsCompleted, WriteCore(writing, ticket, owner, sequence, Array.Empty<(uint, byte[])>()));

    // Un Ctrl+V qui attend ce vidage doit encore apprendre que la copie d'avant, en cours elle aussi, n'a pas abouti à temps.
    static async Task<ClipWrite> ClearCore(Task<ClipWrite> before, bool known, Task<ClipWrite> clear)
    {
        var done = await clear;   // finit toujours après `before`
        return !known && before.IsCompletedSuccessfully && before.Result.Unsure ? before.Result : done;
    }

    static Task<ClipWrite> Queue(IntPtr owner, params (uint, byte[])[] data) =>
        writing = WriteCore(writing, Interlocked.Increment(ref ticket), owner, null, data);

    static async Task<ClipWrite> WriteCore(Task<ClipWrite> before, int mine, IntPtr owner, uint? only, (uint, byte[])[] data)
    {
        var clock = Stopwatch.StartNew();   // depuis la demande : l'attente de la précédente compte
        await Task.WhenAny(before);   // même en échec : la suivante doit passer
        while (true)
        {
            if (mine != ticket)
                return new(ClipState.Replaced);
            var turn = new ClipTurn(() => mine == Volatile.Read(ref ticket));
            if (Start(() => Sink(owner, data, only, turn)) is { } write)
            {
                if (!await Ends(write, WaitMs - clock.ElapsedMilliseconds))
                {
                    // Déjà commencée, elle peut encore aboutir : l'utilisateur n'attend plus, mais rien ne lui annonce un échec.
                    bool started = !turn.Abandon();
                    Perf.Log("clipboard write: no answer");
                    return new(started ? ClipState.Late : ClipState.Busy);
                }
                var done = await write;
                if (done.State != ClipState.Busy)
                    return done;
            }
            if (clock.ElapsedMilliseconds >= WaitMs)
                return new(ClipState.Busy);
            Perf.Log("clipboard write retry");
            await Task.Delay(RetryMs);
        }
    }

    static byte[] Text(string text) => Encoding.Unicode.GetBytes(text + "\0");

    // DROPFILES (chemins en Unicode), puis les chemins, chacun suivi d'un zéro, et un zéro final.
    internal static byte[] DropFiles(IReadOnlyList<string> paths)
    {
        var names = Text(string.Join('\0', paths) + "\0");
        var drop = new byte[DropHeader + names.Length];
        drop[0] = DropHeader;
        drop[DropHeader - 4] = 1;
        names.CopyTo(drop, DropHeader);
        return drop;
    }

    static ClipWrite Write(IntPtr owner, (uint Format, byte[] Bytes)[] data, uint? only, ClipTurn turn)
    {
        if (!OpenClipboard(owner))
            return new(ClipState.Busy);
        try
        {
            if (only is { } sequence && GetClipboardSequenceNumber() != sequence)
                return new(ClipState.Replaced);
            return Fill(turn, EmptyClipboard, () => Put(data));
        }
        finally { CloseClipboard(); }
    }

    // Prise avant le vidage : un abandon pendant celui-ci laisserait le presse-papiers vide en annonçant qu'il n'a pas changé.
    internal static ClipWrite Fill(ClipTurn turn, Func<bool> empty, Func<ClipWrite> put)
    {
        if (!turn.Claim())
            return new(ClipState.Replaced);
        if (!empty())
            return new(ClipState.Busy);
        // Copie plus récente demandée pendant le vidage : elle écrira, ou échouera en le disant, sans laisser coller ces fichiers-ci.
        return turn.Wanted ? put() : new(ClipState.Replaced);
    }

    static ClipWrite Put((uint Format, byte[] Bytes)[] data)
    {
        foreach (var (format, bytes) in data)
        {
            IntPtr memory = GlobalAlloc(GMEM_MOVEABLE, (nuint)bytes.Length), at = memory == IntPtr.Zero ? memory : GlobalLock(memory);
            if (at != IntPtr.Zero)
            {
                Marshal.Copy(bytes, 0, at, bytes.Length);
                GlobalUnlock(memory);
                if (SetClipboardData(format, memory) != IntPtr.Zero)
                    continue;   // la mémoire appartient maintenant à Windows
            }
            GlobalFree(memory);
            return new(ClipState.Busy);
        }
        return new(ClipState.Done, GetClipboardSequenceNumber());
    }

    // Toujours au nom d'une fenêtre : deux programmes qui ouvrent sans fenêtre ne s'excluent pas, et l'un referme pour l'autre.
    static ClipFiles Read(IntPtr owner)
    {
        if (!IsClipboardFormatAvailable(CF_HDROP))
            return empty;
        if (!OpenClipboard(owner))
            return busy;
        try
        {
            IntPtr drop = GetClipboardData(CF_HDROP);
            if (drop == IntPtr.Zero)
                return busy;
            var files = new string[DragQueryFileW(drop, 0xFFFFFFFF, null, 0)];
            for (uint i = 0; i < files.Length; i++)
            {
                uint length = DragQueryFileW(drop, i, null, 0);
                var name = new StringBuilder((int)length + 1);
                DragQueryFileW(drop, i, name, length + 1);
                files[i] = name.ToString();
            }
            return files.Length == 0 ? empty : new(ClipState.Done, files, ReadEffect(), GetClipboardSequenceNumber());
        }
        finally { CloseClipboard(); }
    }

    static int ReadEffect()
    {
        IntPtr data = GetClipboardData(effectFormat), at;
        if (data == IntPtr.Zero || GlobalSize(data) < 4 || (at = GlobalLock(data)) == IntPtr.Zero)
            return 1;
        try
        {
            return Marshal.ReadInt32(at);
        }
        finally { GlobalUnlock(data); }
    }

    [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern bool EmptyClipboard();
    [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint format, IntPtr data);
    [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormatW(string name);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern uint DragQueryFileW(IntPtr drop, uint index, StringBuilder? name, uint length);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags, nuint size);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr data);
    [DllImport("kernel32.dll")] static extern nuint GlobalSize(IntPtr data);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr data);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr data);
}
