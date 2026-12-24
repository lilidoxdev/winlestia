#if WINLESTIA_SELFTEST
// WINLESTIA_FILES_SELFTEST=ops : opérations de fichiers scriptées sur un dossier de fixtures (premier argument de ligne de commande,
// doit vivre sous %TEMP%\WinlestiaFilesOps).
// Disposition attendue des fixtures : file001.txt..file060.txt, big\ (500 fichiers), ext\ (x1.txt x2.txt m1.txt). Résultats : lignes
// PASS/FAIL dans %LOCALAPPDATA%\Winlestia\Files\selftest.log.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    // Pas de sondage de la fin de chargement (400 tours max, soit 10 s).
    const int LoadPollMs = 25;

    static readonly string TestLog = Path.Combine(FilesSettings.Dir, "selftest.log");
    int testFails;

    static void T(string line)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(TestLog)!);
        File.AppendAllText(TestLog, DateTime.Now.ToString("HH:mm:ss.fff") + " " + line + Environment.NewLine);
    }
    void Check(string name, bool ok, string detail = "")
    {
        if (!ok)
            testFails++;
        T((ok ? "PASS " : "FAIL ") + name + (detail.Length > 0 ? " - " + detail : ""));
    }

    static async Task<string> Ps(string script)
    {
        var psi = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[]
        {
            "-STA",
            "-NoProfile",
            "-NonInteractive",
            "-EncodedCommand",
            Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script))
        })
            psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        string o = await p.StandardOutput.ReadToEndAsync();
        await p.WaitForExitAsync();
        return o.Trim();
    }

    (int handles, int threads, uint gdi, uint user, double mb, double cpuMs) Snap(bool gc = true)
    {
        if (gc)
        {
            // Hors du fil d'interface et borné : un finaliseur coincé (objet COM d'une extension) arrêterait le banc sans rien dire.
            var collected = Task.Run(() =>
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            });
            if (!collected.Wait(PauseTresLongueMs))
            {
                testFails++;
                T("FAIL finalizers answer within 10 s");
            }
        }
        using var p = Process.GetCurrentProcess();
        return (p.HandleCount, p.Threads.Count, GetGuiResources(p.Handle,
                                                                0), GetGuiResources(p.Handle,
                                                                                    1), p.PrivateMemorySize64 / 1048576.0,
                                                                                        p.TotalProcessorTime.TotalMilliseconds);
    }

    static int SettleMs
        => int.TryParse(Environment.GetEnvironmentVariable("WINLESTIA_FILES_SETTLE"), out var s) && s is >= 1 and <= 120
            ? s * 1000
            : 30000;   // attente de stabilisation des fuites, en secondes (30 par défaut)
    async Task WaitLoaded()
    {
        for (int i = 0; i < 400 && Active.State == LoadState.Loading; i++)
            await Task.Delay(LoadPollMs);
        await Task.Delay(PauseTickMs);
    }
    bool OrderOk()
    {
        var cur = Active.Items.ToList();
        return cur.SequenceEqual(FileSort.Sorted(cur, Active.Sort));
    }
    bool DiskMatches()
    {
        var disk = new HashSet<string>(Directory.GetFileSystemEntries(Active.Location).Select(Path.GetFileName)!,
            StringComparer.OrdinalIgnoreCase);
        var shown = Active.Items.Select(i => i.Name).ToList();
        return shown.Count == disk.Count && disk.SetEquals(shown);
    }
    void SelectNames(IEnumerable<string> names)
        => list.Select(names.Select(n => Active.Find(Path.Combine(Active.Location, n))).Where(i => i != null).Cast<FileItem>().ToList());
    static IEnumerable<string> Files(int from, int to) => Enumerable.Range(from, to - from + 1).Select(i => $"file{i:000}.txt");
    bool StatusOk() => ActivePane.Status.Text.StartsWith($"{Active.Items.Count} élément");
    static string Recycled()
        => "(New-Object -ComObject Shell.Application).NameSpace(10).Items() | ?{ $_.ExtendedProperty('System.Recycle.DeletedFrom') " +
            "-like " +
            "'*WinlestiaFilesOps*' } | measure | % Count";

    // WINLESTIA_FILES_OPS_NOBIN=1 : les suppressions de fixtures sont définitives et silencieuses, donc l'exécution n'ajoute rien à la
    // Corbeille.
    static readonly bool noBin = Environment.GetEnvironmentVariable("WINLESTIA_FILES_OPS_NOBIN") == "1";
    async Task<OpResult?> TDelete(IReadOnlyList<FileItem> items)
    {
        if (!noBin)
            return await DeleteAsync(items, false);
        var result = await FileOps.Delete(Hwnd, items.Select(i => i.FullPath).ToList(), true, WatchSet());
        ApplyResult(result, false, Target());
        return result;
    }

    // Le champ de renommage doit rester ouvert après « Nouveau dossier » ; sinon, qui a pris le focus, et par quel chemin ?
    async Task RenameHolds(int times)
    {
        string lost = "";
        void Lost(object s, KeyboardFocusChangedEventArgs e) =>
            lost += $"[lost to {e.NewFocus?.GetType().Name ?? "none"}, active={IsActive}: {Environment.StackTrace.Replace("\r\n", " < ")}]";
        ActivePane.RenameBox.LostKeyboardFocus += Lost;
        Activated += (_, _) => T("window activated");
        Deactivated += (_, _) => T("window deactivated");
        for (int i = 0; i < times; i++)
        {
            lost = "";
            var made = await NewFolderAsync();
            bool open = made != null && renaming == made;
            if (!open)
                Check("rename field stays open " + i, false,
                    $"made={made?.Name} active={IsActive} focus={Keyboard.FocusedElement?.GetType().Name} "
                    + $"placed={made != null && ActivePane.PlaceRename(made)} "
                    + $"same item as the list={made != null && ReferenceEquals(Active.Find(made.FullPath), made)} {lost}");
            CancelRename();
            if (made != null)
                await TDelete(new[] { made });
        }
        T($"rename loop over, {times} folders");
    }

    async Task OpsTest()
    {
        string fixture = Path.GetFullPath(Active.Location);
        string allowed = Path.Combine(Path.GetTempPath(), "WinlestiaFilesOps");
        if (!fixture.StartsWith(allowed, StringComparison.OrdinalIgnoreCase))
        {
            T("ABORT fixture outside %TEMP%\\WinlestiaFilesOps: " + fixture);
            Close();
            return;
        }
        T("START ops on " + fixture);
        FileOps.Quiet = true;
        await WaitLoaded();
        string F = fixture;
        Check("initial load", Active.Items.Count == 62 && DiskMatches() && OrderOk(), $"{Active.Items.Count} items");

        if (int.TryParse(Environment.GetEnvironmentVariable("WINLESTIA_FILES_OPS_RENAME"), out int times))
        {
            await RenameHolds(times);
            T($"DONE fails={testFails}");
            Close();
            return;
        }
        // 1. nouveau dossier (+ nom unique automatique + renommage en place)
        var n1 = await NewFolderAsync();
        Check("new folder created",
              n1 != null && n1.Name == "Nouveau dossier" && Directory.Exists(Path.Combine(F, "Nouveau dossier")) && DiskMatches()
                  && OrderOk(),
              n1?.Name ?? "null");
        Check("new folder enters rename mode",
              renaming == n1 && ActivePane.RenamePanel.Visibility == Visibility.Visible
                  && renameBox.SelectionLength == "Nouveau dossier".Length);
        CancelRename();
        var n2 = await NewFolderAsync();
        Check("new folder auto-unique name", n2 != null && n2.Name == "Nouveau dossier (2)" && DiskMatches() && OrderOk(), n2?.Name
            ?? "null");
        renameBox.Text = "a/b";
        Check("rename invalid chars shows inline error", ActivePane.RenameError.Visibility == Visibility.Visible
            && !ActivePane.ValidateRename());
        renameBox.Text = "Nouveau dossier";
        Check("rename duplicate shows inline error", ActivePane.RenameError.Visibility == Visibility.Visible);
        renameBox.Text = "Cible";
        await CommitRename();
        Check("rename folder (Nouveau dossier (2) -> Cible)", Directory.Exists(Path.Combine(F, "Cible"))
            && !Directory.Exists(Path.Combine(F, "Nouveau dossier (2)"))
            && DiskMatches()
            && OrderOk()
            && Active.Find(Path.Combine(F, "Cible")) is { } c && list.SelectedItem == c && StatusOk(), ActivePane.Status.Text);
        BeginRename(Active.Find(Path.Combine(F, "Nouveau dossier"))!);
        renameBox.Text = "Sub";
        await CommitRename();
        Check("rename folder (Nouveau dossier -> Sub)", Directory.Exists(Path.Combine(F, "Sub")) && DiskMatches() && OrderOk());
        SelectNames(new[] { "file060.txt" });
        RenameSelected();
        Check("rename file selects name without extension", renaming != null && renameBox.SelectionStart == 0
            && renameBox.SelectionLength == "file060".Length);
        renameBox.Text = "renamed.txt";
        await CommitRename();
        Check("rename file",
              File.Exists(Path.Combine(F, "renamed.txt"))
                  && !File.Exists(Path.Combine(F, "file060.txt"))
                  && DiskMatches()
                  && OrderOk()
                  && Active.Find(Path.Combine(F, "file060.txt")) == null);
        Check("rename leaves overlay closed", renaming == null && ActivePane.RenamePanel.Visibility == Visibility.Collapsed);

        // 2. copie de 50 fichiers vers un sous-dossier (aller-retour par le presse-papiers), puis un collage dans le même dossier
        SelectNames(Files(1, 50));
        await SteadyCopy(false);
        Check("copy puts CF_HDROP on the clipboard", await ClipCount() == 50);
        int before = Active.Items.Count;
        var r = await SteadyPaste(Path.Combine(F, "Cible"));
        Check("paste 50 copies into Cible",
              r != null && Directory.GetFiles(Path.Combine(F, "Cible")).Length == 50 && Active.Items.Count == before && DiskMatches(),
              $"{Directory.GetFiles(Path.Combine(F, "Cible")).Length} files");
        SelectNames(new[] { "file055.txt" });
        await SteadyCopy(false);
        r = await SteadyPaste();
        Check("paste in same folder renames (no overwrite)", r != null
            && Active.Items.Count == before + 1
            && DiskMatches()
            && OrderOk()
            && File.Exists(Path.Combine(F, "file055.txt")),
            Active.Items.FirstOrDefault(i => i.Name.StartsWith("file055 - "))?.Name ?? "none");

        // 3. état couper + couper/coller de 10 fichiers dans Sub
        SelectNames(Files(31, 40));
        await SteadyCopy(true);
        Check("cut dims the items (0.5)", Files(31, 40).All(n => Active.Find(Path.Combine(F, n))?.CutOpacity == 0.5));
        SelectNames(new[] { "file041.txt" });
        await SteadyCopy(false);
        await Task.Delay(PauseTransitionMs);
        Check("another copy clears the cut state (WM_CLIPBOARDUPDATE)", Files(31, 40).All(n => Active.Find(Path.Combine(F,
            n))?.CutOpacity == 1.0));
        SelectNames(Files(31, 40));
        await SteadyCopy(true);
        before = Active.Items.Count;
        // Un autre programme peut garder le presse-papiers plus longtemps que l'attente du produit : le vidage est alors abandonné.
        var sink = ClipboardAccess.Sink;
        var clearing = ClipState.Done;
        ClipboardAccess.Sink = (owner, data, only, turn) =>
        {
            var done = sink(owner, data, only, turn);
            if (only != null)
                clearing = done.State;
            return done;
        };
        r = await SteadyPaste(Path.Combine(F, "Sub"));
        ClipboardAccess.Sink = sink;
        Check("cut/paste 10 files into Sub", r != null
            && Directory.GetFiles(Path.Combine(F, "Sub")).Length == 10
            && Files(31, 40).All(n => !File.Exists(Path.Combine(F, n)))
            && Active.Items.Count == before - 10 && DiskMatches() && OrderOk() && StatusOk(),
                $"{Active.Items.Count} items, {ActivePane.Status.Text}");
        if (clearing is ClipState.Busy or ClipState.Late)
            T("SKIP clipboard cleared after cut-paste: kept by another program");
        else
            Check("clipboard cleared after cut-paste", await ClipCount() == 0 && FileItem.CutPaths.Count == 0);

        // 4. suppression vers la Corbeille (5 par chemin unique, puis 10 = chemin groupé)
        string binBefore = noBin ? "0" : await Ps(Recycled());
        before = Active.Items.Count;
        r = await TDelete(Files(1, 5).Select(n => Active.Find(Path.Combine(F, n))!).ToList());
        Check("delete 5 to Recycle Bin",
              r != null
                  && r.Removed.Count == 5
                  && Files(1, 5).All(n => !File.Exists(Path.Combine(F, n)))
                  && Active.Items.Count == before - 5
                  && DiskMatches()
                  && OrderOk()
                  && StatusOk());
        before = Active.Items.Count;
        r = await TDelete(Files(6, 15).Select(n => Active.Find(Path.Combine(F, n))!).ToList());
        Check("delete 10 (bulk path)", r != null && r.Removed.Count == 10 && Active.Items.Count == before - 10 && DiskMatches()
            && OrderOk());
        if (noBin)
            T("SKIP Recycle Bin count (WINLESTIA_FILES_OPS_NOBIN=1: deletes are permanent, nothing goes to the Recycle Bin)");
        else
        {
            string binAfter = await Ps(Recycled());
            Check("deleted items are in the Recycle Bin",
                  int.TryParse(binAfter, out int a) && int.TryParse(binBefore, out int b) && a - b == 15,
                  $"{binBefore} -> {binAfter}");
        }

        // 5. interopérabilité du presse-papiers avec des consommateurs/producteurs à la manière de l'Explorateur
        SelectNames(Files(21, 23));
        await SteadyCopy(false);
        string outCopy =
            await SteadyPs("Add-Type -AssemblyName System.Windows.Forms; $f=(Get-Clipboard -Format FileDropList | %{ $_.Name }) " +
                "-join '|'; " +
                "$s=[Windows.Forms.Clipboard]::GetData('Preferred DropEffect'); $b=New-Object byte[] 4; $null=$s.Read($b,0,4); " +
                "\"effect=$([BitConverter]::ToInt32($b,0));$f\"");
        Check("interop out: copy seen by PowerShell (FileDropList + DropEffect=1)",
              outCopy.StartsWith("effect=1;")
                  && string.Join("|", outCopy.Substring(9).Split('|').OrderBy(x => x,
                      StringComparer.Ordinal)) == "file021.txt|file022.txt|file023.txt",
              outCopy);
        SelectNames(Files(21, 23));
        await SteadyCopy(true);
        string outCut =
            await SteadyPs("Add-Type -AssemblyName System.Windows.Forms; $s=[Windows.Forms.Clipboard]::GetData('Preferred DropEffect'); " +
                "$b=New-Object byte[] 4; $null=$s.Read($b,0,4); \"effect=$([BitConverter]::ToInt32($b,0))\"");
        Check("interop out: cut has DropEffect=2", outCut == "effect=2", outCut);
        await SteadyCopy(false);   // on abandonne à nouveau l'état « couper »
        string ext = Path.Combine(F, "ext");
        string setIn(int effect, string[] names)
            => "Add-Type -AssemblyName System.Windows.Forms; $sc=New-Object Collections.Specialized.StringCollection; "
            + string.Join(";", names.Select(n => $"[void]$sc.Add('{Path.Combine(ext, n)}')"))
            + $"; $d=New-Object Windows.Forms.DataObject; $d.SetFileDropList($sc); $ms=New-Object " +
                $"IO.MemoryStream(,[byte[]]({effect},0,0,0)); $d.SetData('Preferred DropEffect',$ms); " +
                $"[Windows.Forms.Clipboard]::SetDataObject($d,$true); 'ok'";
        string setPlain = $"Set-Clipboard -Path '{Path.Combine(ext, "x1.txt")}'; 'ok'";
        await SteadyPs(setPlain, "x1.txt");
        before = Active.Items.Count;
        r = await SteadyPaste();
        Check("interop in: Set-Clipboard -Path then our paste (copy)",
              r != null
                  && File.Exists(Path.Combine(F, "x1.txt"))
                  && File.Exists(Path.Combine(ext, "x1.txt"))
                  && Active.Items.Count == before + 1
                  && Active.Find(Path.Combine(F, "x1.txt")) != null
                  && DiskMatches()
                  && OrderOk());
        await SteadyPs(setIn(1, new[] { "x2.txt" }), "x2.txt");
        r = await SteadyPaste();
        Check("interop in: DropEffect=1 paste", File.Exists(Path.Combine(F, "x2.txt")) && File.Exists(Path.Combine(ext, "x2.txt"))
            && DiskMatches());
        await SteadyPs(setIn(2, new[] { "m1.txt" }), "m1.txt");
        r = await SteadyPaste();
        Check("interop in: DropEffect=2 paste moves",
              File.Exists(Path.Combine(F, "m1.txt"))
                  && !File.Exists(Path.Combine(ext, "m1.txt"))
                  && DiskMatches()
                  && OrderOk()
                  && await ClipCount() == 0);

        // 6. copie de 500 fichiers : blocage de l'UI pendant l'opération et la correction de la liste
        Directory.CreateDirectory(Path.Combine(F, "Big2"));
        File.WriteAllText(Path.Combine(F, "Big2", "seed.txt"), "seed");
        Active.Go(Path.Combine(F, "Big2"));
        await WaitLoaded();
        var bigPaths = Directory.GetFiles(Path.Combine(F, "big")).ToList();
        await Steady(() => SetClipboardAsync(bigPaths, false), wrote => !wrote);
        var stall = new StallMonitor();
        stall.Reset();
        long t0 = Stopwatch.GetTimestamp();
        r = await SteadyPaste();
        double op = Perf.Ms(t0);
        await Task.Delay(PauseDebounceMs);
        Check("paste 500 files into the open folder",
              r != null
                  && Directory.GetFiles(Path.Combine(F, "Big2")).Length == 501
                  && Active.Items.Count == 501
                  && DiskMatches()
                  && OrderOk()
                  && list.SelectedItems.Count == 500,
              $"{Active.Items.Count} items, selected {list.SelectedItems.Count}");
        T($"MEASURE 500-file copy: operation {op:F0} ms, max UI stall {stall.Max:F1} ms");
        Check("500-file copy UI stall < 100 ms", stall.Max < 100, $"{stall.Max:F1} ms");
        stall.Stop();
        Active.Go(F);
        await WaitLoaded();

        // 6 bis. presse-papiers gardé par un autre programme
        await HeldClipboardTest(F);

        // 7. resource cycles
        await Task.Delay(PauseScanMs);
        var s0 = Snap();
        T($"MEASURE before cycles: handles {s0.handles}, threads {s0.threads}, gdi {s0.gdi}, user {s0.user}, private {s0.mb:F1} MB");
        for (int i = 0; i < 10; i++)
        {
            var made = await NewFolderAsync();
            if (made == null)
            {
                Check("cycle new folder " + i, false);
                break;
            }
            renameBox.Text = "cyc" + i;
            await CommitRename();
            string cyc = Path.Combine(F, "cyc" + i);
            SelectNames(Files(16, 20));
            await SteadyCopy(false);
            await SteadyPaste(cyc);
            await TDelete(new[] { Active.Find(cyc)! });
        }
        Check("cycles leave the list consistent",
              DiskMatches() && OrderOk(),
              FileOps.OddHr
                  + $" disk={DiskMatches()} order={OrderOk()} items={Active.Items.Count} " +
                      $"entries={Directory.GetFileSystemEntries(Active.Location).Length}");
        await Task.Delay(SettleMs);
        var s1 = Snap();
        T($"MEASURE after 10 cycles + 30 s: handles {s1.handles}, threads {s1.threads}, gdi {s1.gdi}, user {s1.user}, private {s1.mb:F1} " +
            $"MB");
        Check("no handle/thread/GDI growth", s1.handles - s0.handles <= 10
            && s1.threads - s0.threads <= 2
            && (int)s1.gdi - (int)s0.gdi <= 5
            && (int)s1.user - (int)s0.user <= 5,
            $"handles {s1.handles - s0.handles:+#;-#;0}, threads {s1.threads - s0.threads:+#;-#;0}, gdi " +
                $"{(int)s1.gdi - (int)s0.gdi:+#;-#;0}, user {(int)s1.user - (int)s0.user:+#;-#;0}");

        // 8. idle CPU
        await Task.Delay(PauseCopieMs);
        Perf.Stall?.Stop();   // minuterie de mesure à 16 ms, présente seulement avec WINLESTIA_FILES_PERF=1
        var c0 = Snap(false);
        var c1 = c0;
        for (int pass = 1; pass <= 6; pass++)
        {
            c0 = Snap(false);
            var wakes = new IdleWakes();
            await Task.Delay(PauseTresLongueMs);
            T("MEASURE idle wakes over 10 s: " + wakes.Stop());
            c1 = Snap(false);
            if (!wakes.Mouse)
                break;
            T($"RETRY idle CPU: real mouse over the window ({c1.cpuMs - c0.cpuMs:F0} ms)");
        }
        T($"MEASURE idle CPU over 10 s: {c1.cpuMs - c0.cpuMs:F0} ms");
        Check("idle CPU ~0", c1.cpuMs - c0.cpuMs < 50, $"{c1.cpuMs - c0.cpuMs:F0} ms / 10 s");

        T($"DONE fails={testFails}");
        Close();
    }

    // Aide pour capture d'écran : ouvre l'éditeur en ligne sur le 3e fichier et le garde ouvert 40 s.
    async Task RenameShot()
    {
        await WaitLoaded();
        await Task.Delay(PauseOperationMs);
        Activate();
        var item = Active.Items.Skip(2).FirstOrDefault(i => !i.IsDir) ?? Active.Items[0];
        list.Select(new[] { item });
        RenameSelected();
        T("renameshot ready");
        await Task.Delay(TimeoutOperationMs);
        Close();
    }
}
#endif
