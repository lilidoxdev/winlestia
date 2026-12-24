using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using WinlestiaFiles;
using Xunit;
using Xunit.Abstractions;

namespace Winlestia.Tests;

// La vraie Corbeille, avec les drapeaux du produit : fichiers d'essai seulement, rien n'y reste.
[Trait("Category", "Desktop")]
public sealed class FilesRecycleTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "winlestia-bin-" + Guid.NewGuid().ToString("N"));
    readonly (bool, bool, bool) flags = (FileOps.Quiet, FileOps.NoBin, FileOps.BinMissing);
    readonly UndoJournal journal = new();
    readonly ITestOutputHelper output;

    public FilesRecycleTests(ITestOutputHelper output)
    {
        this.output = output;
        Directory.CreateDirectory(dir);
        (FileOps.Quiet, FileOps.NoBin, FileOps.BinMissing) = (false, false, false);
    }

    public void Dispose()
    {
        (FileOps.Quiet, FileOps.NoBin, FileOps.BinMissing) = flags;
        Directory.Delete(dir, true);
    }

    string P(string name) => Path.Combine(dir, name);
    static UndoContext On() => new(() => IntPtr.Zero, () => new HashSet<string>(), _ => false);

    // Sans fenêtre ni clic : un avertissement de Windows bloquerait ici.
    static Task<T> Soon<T>(Task<T> task) => task.WaitAsync(TimeSpan.FromSeconds(30));

    [Fact]
    public async Task Supprimer_annuler_retablir_garde_le_meme_fichier()
    {
        string file = P("winlestia-essai.txt");
        File.WriteAllText(file, "original");
        var id = FileSnapshot.Take(file, false).Id;
        var clock = Stopwatch.StartNew();
        var deleted = await Soon(FileOps.Delete(IntPtr.Zero, new[] { file }, false, new HashSet<string>()));
        output.WriteLine($"suppression : {clock.ElapsedMilliseconds} ms, {deleted.Log.Single().Dst}");
        Assert.False(File.Exists(file));
        Assert.True(File.Exists(deleted.Log.Single().Dst));
        journal.Record(deleted);
        Assert.Null((await Soon(journal.UndoAsync(On())))!.Value.Result!.Error);
        Assert.Equal((id, "original"), (FileSnapshot.Take(file, false).Id, File.ReadAllText(file)));
        var again = (await Soon(journal.RedoAsync(On())))!.Value.Result!;
        Assert.Null(again.Error);
        Assert.False(File.Exists(file));
        Assert.Null((await Soon(journal.UndoAsync(On())))!.Value.Result!.Error);
        Assert.Equal(id, FileSnapshot.Take(file, false).Id);
        foreach (var bin in new[] { deleted.Log.Single().Dst!, again.Log.Single().Dst! })
        {
            Assert.False(File.Exists(bin));
            // le shell laisse parfois la fiche $I de l'élément restauré
            string card = Path.Combine(Path.GetDirectoryName(bin)!, "$I" + Path.GetFileName(bin)[2..]);
            if (File.Exists(card) && File.ReadAllText(card, System.Text.Encoding.Unicode).Contains(dir))
                File.Delete(card);
        }
    }

    // Creux : 4 To annoncés, aucun octet occupé. Plus gros que la Corbeille, Windows ne proposerait que la suppression définitive.
    [Fact]
    public async Task Trop_gros_pour_la_corbeille_reste_intact_sans_question()
    {
        string file = P("enorme.bin");
        using (var s = File.Create(file))
        {
            Assert.True(DeviceIoControl(s.SafeFileHandle, 0x900C4, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero));
            s.SetLength(4L << 40);
        }
        var result = await Soon(FileOps.Delete(IntPtr.Zero, new[] { file }, false, new HashSet<string>(), true));
        Assert.Contains(L.T("undo.why.nobin", "enorme.bin"), result.Error);
        Assert.Equal(4L << 40, new FileInfo(file).Length);
    }

    [Fact]
    public async Task Cout_de_l_identite_sur_500_fichiers()
    {
        Directory.CreateDirectory(P("src"));
        for (int i = 0; i < 500; i++)
            File.WriteAllText(P("src\\f" + i + ".txt"), "x" + i);
        var files = Directory.GetFiles(P("src"));
        for (int round = 0; round < 5; round++)
        {
            string flat = P("plat" + round), deep = P("dossier" + round);
            Directory.CreateDirectory(flat);
            Directory.CreateDirectory(deep);
            var clock = Stopwatch.StartNew();
            await FileOps.Copy(IntPtr.Zero, files, flat, false, new HashSet<string>());
            var copy = clock.Elapsed;
            var placed = Directory.GetFiles(flat);
            clock.Restart();
            foreach (var f in placed)
                FileSnapshot.Take(f, false);
            var full = clock.Elapsed;
            clock.Restart();
            await FileOps.Copy(IntPtr.Zero, new[] { P("src") }, deep, false, new HashSet<string>());
            var folder = clock.Elapsed;
            var content = new FolderContent(Path.Combine(deep, "src"), true);
            placed = Directory.GetFiles(Path.Combine(deep, "src"));
            clock.Restart();
            foreach (var f in placed)
                content.Add(f);
            output.WriteLine($"500 fichiers : copie {copy.TotalMilliseconds:F0} ms dont identité {full.TotalMilliseconds:F1} ; "
                + $"dossier de 500 : copie {folder.TotalMilliseconds:F0} ms dont contenu {clock.Elapsed.TotalMilliseconds:F1}");
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(SafeFileHandle file, uint code, IntPtr input, int inputSize, IntPtr output, int outputSize,
        out int returned, IntPtr overlapped);
}
