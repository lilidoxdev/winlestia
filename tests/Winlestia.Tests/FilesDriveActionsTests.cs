using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using WinlestiaFiles;
using Xunit;

namespace Winlestia.Tests;

public sealed class FilesDriveActionsTests : IDisposable
{
    sealed class Fake : IDrivePort
    {
        internal DriveFacts Facts = new(@"X:\", DriveType.Removable, true, false, true, "CLE", "FAT32");
        internal readonly List<string> Calls = new();
        internal EjectReply Reply = new(DriveOutcome.Done);
        internal Queue<int> Codes = new();
        internal DriveOutcome Format = DriveOutcome.Done;
        internal Exception? Throw;
        public DriveFacts Read(string root) => Facts with { Root = root };
        public EjectReply Eject(DriveFacts d) { Calls.Add("eject " + d.Root); return Reply; }
        public int SetLabel(string root, string label, bool elevated) { Calls.Add($"label {label} {elevated}"); return Codes.Dequeue(); }
        public DriveOutcome FormatDialog(IntPtr owner, string root) { Calls.Add("format " + root); return Format; }
        public void Launch(string program, string arguments)
        {
            if (Throw != null)
                throw Throw;
            Calls.Add((program + " " + arguments).Trim());
        }
        public int DisconnectDialog(IntPtr owner, string local) { Calls.Add("disconnect " + local); return Codes.Dequeue(); }
        public int ConnectDialog(IntPtr owner, string? remote, out string? root) { root = "z:"; return Codes.Dequeue(); }
    }

    readonly IDrivePort before = DriveActions.Port;
    readonly Fake fake = new();
    public FilesDriveActionsTests() => DriveActions.Port = fake;
    public void Dispose() => DriveActions.Port = before;

    static string SystemRoot => Path.GetPathRoot(Environment.SystemDirectory)!;
    static Task<DriveResult> Run(DriveAction a, string root = @"X:\") => DriveActions.RunAsync(a, IntPtr.Zero, root);

    [Fact]
    public void Actions_selon_le_type_de_lecteur()
    {
        var d = fake.Facts;
        Assert.Equal(new[] { DriveAction.Eject, DriveAction.Rename, DriveAction.Format }, DriveActions.Available(d));
        Assert.Equal(new[] { DriveAction.Eject, DriveAction.Format }, DriveActions.Available(d with { Ready = false }));
        Assert.Equal(new[] { DriveAction.Rename, DriveAction.Format, DriveAction.Optimize, DriveAction.Clean },
            DriveActions.Available(d with { Type = DriveType.Fixed, Ejectable = false }));
        Assert.Contains(DriveAction.Eject, DriveActions.Available(d with { Type = DriveType.Fixed }));
        Assert.Equal(new[] { DriveAction.Eject }, DriveActions.Available(d with { Type = DriveType.CDRom }));
        Assert.Equal(new[] { DriveAction.Disconnect }, DriveActions.Available(d with { Type = DriveType.Network, Ready = false }));
        Assert.Empty(DriveActions.Available(d with { Type = DriveType.NoRootDirectory }));
    }

    [Fact]
    public async Task Lecteur_systeme_jamais_formate_ni_ejecte()
    {
        // Même si la lecture du lecteur se trompait en ne le disant pas « système ».
        fake.Facts = fake.Facts with { Type = DriveType.Fixed, System = false };
        foreach (var action in new[] { DriveAction.Format, DriveAction.Eject })
            Assert.Equal(DriveOutcome.Unsupported, (await Run(action, SystemRoot)).Outcome);
        Assert.Empty(fake.Calls);
        fake.Facts = fake.Facts with { System = true };
        Assert.Equal(DriveOutcome.Unsupported, (await Run(DriveAction.Format)).Outcome);
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public async Task Ejection_refusee_dit_par_qui()
    {
        Assert.Contains("CLE (X:)", (await Run(DriveAction.Eject)).Message);
        fake.Reply = new(DriveOutcome.InUse, "notepad.exe");
        var r = await Run(DriveAction.Eject);
        Assert.False(r.Ok);
        Assert.Contains("notepad.exe", r.Message);
        fake.Reply = new(DriveOutcome.InUse);
        Assert.Equal(ExtrasText.T("drive.inuse", "CLE (X:)"), (await Run(DriveAction.Eject)).Message);
    }

    [Fact]
    public async Task Outils_de_Windows_lances_avec_les_bons_arguments()
    {
        fake.Facts = fake.Facts with { Type = DriveType.Fixed };
        await Run(DriveAction.Optimize);
        await Run(DriveAction.Clean, "x:");
        await Run(DriveAction.Format);
        Assert.Equal(new[] { "dfrgui.exe", "cleanmgr.exe /d X:", @"format X:\" }, fake.Calls);
        fake.Throw = new Win32Exception(1223);
        Assert.Equal(new DriveResult(DriveOutcome.Cancelled), await Run(DriveAction.Clean));
        fake.Format = DriveOutcome.Cancelled;
        Assert.Equal("", (await Run(DriveAction.Format)).Message);
    }

    [Fact]
    public async Task Renommer_demande_l_elevation_seulement_si_l_acces_est_refuse()
    {
        fake.Codes = new(new[] { 0, 5, 0, 5 });
        Assert.True((await DriveActions.RenameAsync("X:", " PHOTOS ")).Ok);
        Assert.True((await DriveActions.RenameAsync("X:", "PHOTOS")).Ok);
        Assert.Equal(DriveOutcome.Denied, (await DriveActions.RenameAsync("X:", "")).Outcome);
        Assert.Equal(new[] { "label PHOTOS False", "label PHOTOS False", "label PHOTOS True", "label  False" }, fake.Calls);
        Assert.Equal(DriveOutcome.Unsupported, (await DriveActions.RenameAsync(@"C:\Users", "a")).Outcome);
    }

    [Theory]
    [InlineData("DOUZE_LETTRE", "FAT32", false)]
    [InlineData("DOUZE_LETTRE", "NTFS", true)]
    [InlineData("a/b", "exFAT", false)]
    [InlineData("a/b", "NTFS", true)]
    [InlineData("a\"b", "NTFS", false)]
    [InlineData("", "FAT32", true)]
    public void Nom_de_volume_verifie(string label, string fs, bool ok) => Assert.Equal(ok, DriveActions.LabelError(label, fs) == null);

    [Fact]
    public async Task Connexion_et_deconnexion_reseau()
    {
        fake.Facts = fake.Facts with { Type = DriveType.Network };
        fake.Codes = new(new[] { 0, -1, 2401, 0, -1 });
        Assert.True((await Run(DriveAction.Disconnect)).Ok);
        Assert.Equal(DriveOutcome.Cancelled, (await Run(DriveAction.Disconnect)).Outcome);
        Assert.Equal(DriveOutcome.InUse, (await Run(DriveAction.Disconnect)).Outcome);
        Assert.Equal(@"Z:\", (await DriveActions.ConnectAsync(IntPtr.Zero)).Root);
        Assert.Null((await DriveActions.ConnectAsync(IntPtr.Zero)).Root);
    }

    [Fact]
    public void Lecture_reelle_du_lecteur_systeme()
    {
        var d = new WindowsDrivePort().Read(DriveActions.Normalize(SystemRoot)!);
        Assert.True(d.System && d.Ready && d.FileSystem.Length > 0);
        Assert.DoesNotContain(DriveAction.Format, DriveActions.Available(d));
        Assert.Null(DriveActions.Normalize(@"C:\Users"));
        Assert.Null(DriveActions.Normalize("é:"));
    }
}
