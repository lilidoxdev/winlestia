// Prise en main de l'Explorateur : accusé de réception, choix de l'utilisateur, sélection multiple, fichiers jamais exécutés,
// cibles ShellExecute et filet de désinstallation (registre : bac à sable HKCU\Software\WinlestiaTest uniquement).
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using PanneauxGlass;
using Winlestia.Shared;
using WinlestiaFiles;
namespace Winlestia.Tests;
public class ExplorerTakeoverTests
{
    // Tube d'essai : jamais celui du Fichiers résident de l'utilisateur.
    static void WithServer(Func<SingleInstance.Request, Task<bool>> answer, int answerMs, Action body)
    {
        string? before = Environment.GetEnvironmentVariable("WINLESTIA_FILES_PIPE");
        Environment.SetEnvironmentVariable("WINLESTIA_FILES_PIPE", "ack-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var server = SingleInstance.TryStart(answer, _ => { }, answerMs);
            Assert.NotNull(server);
            body();
        }
        finally { Environment.SetEnvironmentVariable("WINLESTIA_FILES_PIPE", before); }
    }

    static PipeReply Ask(int replyMs = 3000) => FilesPipe.Request(FilesPipe.Build(new[] { @"C:\x" }, "", null), 1000, replyMs);

    [Fact]
    public void AckFollowsTheOutcomeNotTheQueueing()
    {
        var outcome = new TaskCompletionSource<bool>();
        WithServer(_ => outcome.Task, 3000, () =>
        {
            var reply = Task.Run(() => Ask());
            Assert.False(reply.Wait(300));          // en file seulement : pas encore d'accusé
            outcome.SetResult(true);
            Assert.Equal(PipeReply.Accepted, reply.Result);
        });
        WithServer(_ => Task.FromResult(false), 3000, () => Assert.Equal(PipeReply.Refused, Ask()));
        WithServer(_ => throw new InvalidOperationException(), 3000, () => Assert.Equal(PipeReply.Refused, Ask()));
        WithServer(_ => new TaskCompletionSource<bool>().Task, 200, () => Assert.Equal(PipeReply.Refused, Ask()));   // interface figée
    }

    [Fact]
    public async Task ExpiredOrExcessRequestsNeverOpen()
    {
        var queue = new OpenQueue();
        var (reply, begun, start) = queue.Add("a", 0);
        Assert.True(start);
        var item = queue.Next(false)!;
        bool opened = false;
        await item.Run(() => Task.FromResult(opened = true), OpenQueue.TtlMs);
        Assert.False(opened);
        Assert.False(begun.IsCompleted);
        Assert.False(await reply);
        for (int i = 0; i < OpenQueue.MaxPending; i++)
            queue.Add("p" + i, 0);
        Assert.False(queue.Add("trop", 0).Reply.Result);
        var last = queue.Add("p0", 0).Reply;
        queue.Next(true);                           // arrêt : tout ce qui attend est refusé
        Assert.False(last.Result);
    }

    [Fact]
    public async Task DuplicateKeepsTheFirstDeadlineAndJoinsTheDisplayInProgress()
    {
        var queue = new OpenQueue();
        var first = queue.Add("a", 0);
        var again = queue.Add("A", OpenQueue.TtlMs - 1);
        Assert.Same(first.Reply, again.Reply);
        var item = queue.Next(false)!;
        bool opened = false;
        await item.Run(() => Task.FromResult(opened = true), OpenQueue.TtlMs);
        Assert.False(opened);

        var slow = new TaskCompletionSource<bool>();
        queue.Add("b", 0);
        item = queue.Next(false)!;
        var run = item.Run(() => slow.Task, 1);
        var joined = queue.Add("b", 2);
        Assert.Same(item.Reply, joined.Reply);
        Assert.True(joined.Begun.IsCompleted);
        Assert.Null(queue.Next(false));
        slow.SetResult(true);
        await run;
        Assert.True(await joined.Reply);
    }

    [Fact]
    public async Task SlowDisplayStartedInTimeIsAwaited()
    {
        var queue = new OpenQueue();
        var slow = new TaskCompletionSource<bool>();
        SingleInstance.Request? got = null;
        Task? run = null;
        WithServer(r =>
        {
            got = r;
            var added = queue.Add("a", 0);
            r.Begun = added.Begun;
            run = queue.Next(false)!.Run(() => slow.Task, 1);
            return added.Reply;
        }, 200, () =>
        {
            var reply = Task.Run(() => Ask(600));
            Assert.False(reply.Wait(1500));     // au-delà des deux échéances : toujours en attente, pas de repli
            slow.SetResult(true);
            Assert.Equal(PipeReply.Accepted, reply.Result);
        });
        Assert.True(got!.Progress);
        await run!;
    }

    // Ancien moteur (sans « v ») : un seul octet, le résultat.
    [Fact]
    public void OldClientNeverReceivesTheStartedByte()
    {
        var slow = new TaskCompletionSource<bool>();
        WithServer(r => { r.Begun = Task.CompletedTask; return slow.Task; }, 3000, () =>
        {
            using var client = new NamedPipeClientStream(".", FilesPipe.Name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            client.Connect(1000);
            client.ReadExactly(new byte[4]);
            client.Write(Encoding.UTF8.GetBytes("{\"args\":[],\"cwd\":\"\"}\n"));
            Task.Delay(200).ContinueWith(_ => slow.SetResult(true));
            Assert.Equal('1', client.ReadByte());
        });
    }

    // Ancien Fichiers (un octet) et serveur qui meurt après avoir commencé.
    [Theory]
    [InlineData("1", true)]
    [InlineData("S1", true)]
    [InlineData("S", false)]
    public void ClientReadsOldServersAndNoticesADeadOne(string answer, bool accepted)
    {
        string? before = Environment.GetEnvironmentVariable("WINLESTIA_FILES_PIPE");
        Environment.SetEnvironmentVariable("WINLESTIA_FILES_PIPE", "fake-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var server = new NamedPipeServerStream(FilesPipe.Name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            var serving = Task.Run(() =>
            {
                server.WaitForConnection();
                server.Write(new byte[4]);
                while (server.ReadByte() is not ('\n' or -1)) { }
                server.Write(Encoding.ASCII.GetBytes(answer));
                server.WaitForPipeDrain();
                server.Dispose();
            });
            var clock = Stopwatch.StartNew();
            Assert.Equal(accepted ? PipeReply.Accepted : PipeReply.Refused, Ask());
            Assert.True(clock.ElapsedMilliseconds < 5000);
            serving.Wait(3000);
        }
        finally { Environment.SetEnvironmentVariable("WINLESTIA_FILES_PIPE", before); }
    }

    [Fact]
    public void AckNeedsAVisibleWindowShowingTheTarget()
    {
        Assert.True(OpenQueue.Shows(true, @"Fichiers - C:\", @"C:\"));
        Assert.False(OpenQueue.Shows(false, @"Fichiers - C:\x", @"C:\x"));
        Assert.False(OpenQueue.Shows(true, @"Fichiers - C:\y", @"C:\x"));
    }

    [Fact]
    public void AnotherChosenHandlerIsRespectedAndSavedAgainOnReactivation()
    {
        string root = @"Software\WinlestiaTest\Sandbox\takeover-" + Guid.NewGuid().ToString("N");
        string dir = Directory.CreateTempSubdirectory("wl-takeover").FullName, exe = Path.Combine(dir, "Winlestia.Files.exe");
        File.WriteAllText(exe, "x");
        var o = new HandlerOptions { ClassesPath = root + @"\Classes", BackupPath = Path.Combine(dir, "b.json"), Notify = false };
        string? Default() { using var k = Registry.CurrentUser.OpenSubKey(o.ClassesPath + @"\Directory\shell");
            return k?.GetValue("") as string; }
        void Choose(string verb) { using var k = Registry.CurrentUser.CreateSubKey(o.ClassesPath + @"\Directory\shell");
            k.SetValue("", verb); }
        try
        {
            Assert.True(FilesHandler.Register(o, exe).Ok);
            Assert.False(FilesHandler.ChosenElsewhere(o));
            Choose("autre");
            Assert.True(FilesHandler.ChosenElsewhere(o));
            Assert.True(FilesHandler.Register(o, exe).Ok);      // réactivation demandée
            Assert.True(FilesHandler.Restore(o).Ok);
            Assert.Equal("autre", Default());
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(root, false);
            Directory.Delete(dir, true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UninstallFallbackGivesFoldersBackWithoutTheExe(bool withBackup)
    {
        string root = @"Software\WinlestiaTest\Sandbox\uninstall-" + Guid.NewGuid().ToString("N");
        string dir = Directory.CreateTempSubdirectory("wl-uninstall").FullName, exe = Path.Combine(dir, "Winlestia.Files.exe");
        File.WriteAllText(exe, "x");
        var o = new HandlerOptions { ClassesPath = root + @"\Classes", BackupPath = Path.Combine(dir, "b.json"), Notify = false };
        object? Value(string key) { using var k = Registry.CurrentUser.OpenSubKey(o.ClassesPath + "\\" + key); return k?.GetValue(""); }
        try
        {
            using (var k = Registry.CurrentUser.CreateSubKey(o.ClassesPath + @"\Directory\shell"))
                k.SetValue("", "avant");
            Assert.True(FilesHandler.Register(o, exe).Ok);
            using (var k = Registry.CurrentUser.CreateSubKey(o.ClassesPath + @"\Drive\shell\winlestia\command"))
                k.SetValue("", "\"C:\\autre\\outil.exe\" \"%1\"");  // pas à nous : intact
            File.Delete(exe);
            if (!withBackup)
                File.Delete(o.BackupPath);
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true
            };
            foreach (var a in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Script(), "-Exe", exe,
                "-ClassesRoot", o.ClassesPath, "-Backup", o.BackupPath })
                start.ArgumentList.Add(a);
            using var process = Process.Start(start)!;
            string errors = process.StandardError.ReadToEnd();
            Assert.True(process.WaitForExit(30000));
            Assert.True(process.ExitCode == 0, errors);
            Assert.Equal(withBackup ? "avant" : null, Value(@"Directory\shell"));
            Assert.Null(Value(@"Directory\shell\winlestia\command"));
            Assert.Null(Value(@"CompressedFolder\shell"));
            Assert.Equal("winlestia", Value(@"Drive\shell"));
            Assert.NotNull(Value(@"Drive\shell\winlestia\command"));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(root, false);
            Directory.Delete(dir, true);
        }
    }

    static string Script([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "installer", "Restore-FolderHandler.ps1"));

    [Fact]
    public void MultipleSelectionLeavesExplorerOpen()
    {
        var many = new ExplorerView(@"C:\d", new[] { @"C:\d\a", @"C:\d\b" }, 1);
        Assert.Null(ExplorerRedirectPolicy.Target(many, _ => true, _ => true));
        Assert.False(ExplorerRedirectPolicy.MayClose(many with { Selected = Array.Empty<string>() }, many));
    }

    [Fact]
    public void ExplorerFallbackNeverReceivesABareFile()
    {
        string file = Path.GetTempFileName();
        var start = ExplorerFallback.Start;
        try
        {
            ProcessStartInfo? seen = null;
            ExplorerFallback.Start = info => seen = info;
            ExplorerFallback.Open(file);
            Assert.Equal("/select,\"" + file + "\"", seen!.Arguments);
            Assert.Empty(seen.ArgumentList);
        }
        finally
        {
            ExplorerFallback.Start = start;
            File.Delete(file);
        }
    }

    [Fact]
    public void FolderTargetsKeepATrailingSeparator()
    {
        Assert.Equal(@"C:\d\foo\", UserAppLauncher.ShellTarget(@"C:\d\foo", _ => true));
        Assert.Equal(@"C:\d\foo.exe", UserAppLauncher.ShellTarget(@"C:\d\foo.exe", _ => false));
        Assert.Equal("explorer.exe", UserAppLauncher.ShellTarget("explorer.exe", _ => true));
    }
}
