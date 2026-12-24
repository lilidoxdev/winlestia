// Actions sur un lecteur : éjecter, renommer le volume, ouvrir les outils de Windows, connecter / déconnecter un lecteur réseau.
//
// Branchement :
//   var infos = await DriveActions.ReadAsync(@"E:\")      lit le lecteur hors du fil d'interface (jamais d'accès au serveur d'un
//                                                         lecteur réseau).
//   DriveActions.Available(infos)                         actions à montrer, dans l'ordre du menu ; DriveActions.Text(action) = texte.
//   await DriveActions.RunAsync(action, hwnd, racine)     exécute une action du menu (sauf Rename).
//   await DriveActions.RenameAsync(racine, nom)           renomme le volume ; Windows demande l'élévation si elle est nécessaire.
//   DriveActions.LabelError(nom, systeme)                 message de saisie, null si le nom convient.
// await DriveActions.ConnectAsync(hwnd, @"\\srv\part") dialogue « Connecter un lecteur réseau » (chemin facultatif) ; Root = lecteur créé.
// Chaque appel rend un DriveResult : Ok, Outcome et Message prêt à afficher (vide si rien à dire, par exemple après une annulation).
// Avant d'éjecter ou de déconnecter, quitter le lecteur dans tous les volets et arrêter ses surveillances : une poignée ouverte par
// Fichiers suffit à faire refuser l'éjection.
// Formater n'ouvre que le dialogue de Windows (SHFormatDrive) ; il est refusé pour le lecteur système, ici aussi et pas seulement au menu.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace WinlestiaFiles;

internal enum DriveAction
{
    Eject, Rename, Format, Optimize, Clean, Disconnect
}

internal enum DriveOutcome
{
    Done, Cancelled, InUse, Denied, Unsupported, Failed
}

internal sealed record DriveFacts(string Root, DriveType Type, bool Ready, bool System, bool Ejectable, string Label, string FileSystem);

internal sealed record DriveResult(DriveOutcome Outcome, string Message = "", string? Root = null)
{
    internal bool Ok => Outcome == DriveOutcome.Done;
}

// Réponse brute d'une éjection. By : programme ou service qui l'a refusée, quand Windows le nomme.
internal sealed record EjectReply(DriveOutcome Outcome, string? By = null, int Error = 0);

// Tout ce qui touche au matériel ou ouvre un dialogue ; remplacé dans les tests.
internal interface IDrivePort
{
    DriveFacts Read(string root);
    EjectReply Eject(DriveFacts drive);
    // Code Win32 (0 = réussi). elevated : par label.exe avec l'invite de Windows.
    int SetLabel(string root, string label, bool elevated);
    // DriveOutcome.Done, Cancelled ou Failed.
    DriveOutcome FormatDialog(IntPtr owner, string root);
    void Launch(string systemProgram, string arguments);
    // Codes WNet : 0 = réussi, -1 = annulé.
    int DisconnectDialog(IntPtr owner, string local);
    int ConnectDialog(IntPtr owner, string? remote, out string? root);
}

internal static class DriveActions
{
    const int AccessDenied = 5, WriteProtected = 19, Cancelled = 1223, OpenFiles = 2401, DeviceInUse = 2404;

    internal static IDrivePort Port = new WindowsDrivePort();

    // « e », « E: » ou « E:\ » -> « E:\ » ; null pour tout autre chemin.
    internal static string? Normalize(string? root)
    {
        root = root?.Trim().TrimEnd('\\', '/').TrimEnd(':');
        return root is { Length: 1 } && char.IsAsciiLetter(root[0]) ? char.ToUpperInvariant(root[0]) + @":\" : null;
    }

    internal static bool IsSystem(string root) => string.Equals(Normalize(root),
        Normalize(Path.GetPathRoot(Environment.SystemDirectory)), StringComparison.Ordinal);

    // null si la racine n'est pas une lettre de lecteur.
    internal static Task<DriveFacts?> ReadAsync(string root) => Task.Run(() => Normalize(root) is { } r ? Port.Read(r) : null);

    internal static IReadOnlyList<DriveAction> Available(DriveFacts d)
    {
        bool system = d.System || IsSystem(d.Root);
        var list = new List<DriveAction>();
        if (d.Type == DriveType.CDRom || (!system && (d.Type == DriveType.Removable || (d.Type == DriveType.Fixed && d.Ejectable))))
            list.Add(DriveAction.Eject);
        bool disk = d.Type is DriveType.Fixed or DriveType.Removable;
        if (disk && d.Ready)
            list.Add(DriveAction.Rename);
        // Un volume illisible (non formaté) garde « Formater » : c'est justement ce qu'il lui faut.
        if (disk && !system)
            list.Add(DriveAction.Format);
        if (d.Type == DriveType.Fixed && d.Ready)
        {
            list.Add(DriveAction.Optimize);
            list.Add(DriveAction.Clean);
        }
        if (d.Type == DriveType.Network)
            list.Add(DriveAction.Disconnect);
        return list;
    }

    internal static string Text(DriveAction action) => ExtrasText.T("drive." + action.ToString().ToLowerInvariant());

    internal static async Task<DriveResult> RunAsync(DriveAction action, IntPtr owner, string root)
    {
        string? r = Normalize(root);
        if (r == null || action == DriveAction.Rename)
            return Unsupported(root);
        string letter = r[..2];
        try
        {
            // Relu au moment d'agir : le lecteur a pu changer depuis l'ouverture du menu.
            var facts = await Task.Run(() => Port.Read(r));
            if (!Available(facts).Contains(action))
                return Unsupported(letter);
            string name = facts.Label.Length > 0 ? $"{facts.Label} ({letter})" : letter;
            switch (action)
            {
                case DriveAction.Eject:
                    var reply = await ShellSta.Run("DriveEject", () => Port.Eject(facts), true);
                    return Describe(reply, name);
                case DriveAction.Format:
                    var shown = await ShellSta.Run("DriveFormat", () => Port.FormatDialog(owner, r), true);
                    return shown == DriveOutcome.Failed ? new(shown, ExtrasText.T("drive.failed", letter, "SHFormatDrive")) : new(shown);
                case DriveAction.Optimize:
                    await Task.Run(() => Port.Launch("dfrgui.exe", ""));
                    return new(DriveOutcome.Done);
                case DriveAction.Clean:
                    await Task.Run(() => Port.Launch("cleanmgr.exe", "/d " + letter));
                    return new(DriveOutcome.Done);
                default:
                    return FromCode(await ShellSta.Run("DriveDisconnect", () => Port.DisconnectDialog(owner, letter), true), letter);
            }
        }
        catch (Win32Exception ex) { return FromCode(ex.NativeErrorCode, letter); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(DriveOutcome.Failed, ExtrasText.T("drive.failed", letter, ex.HResult.ToString("X8")));
        }
    }

    internal static async Task<DriveResult> RenameAsync(string root, string label)
    {
        if (Normalize(root) is not { } r)
            return Unsupported(root);
        label = label.Trim();
        try
        {
            return await Task.Run(() =>
            {
                var facts = Port.Read(r);
                if (!Available(facts).Contains(DriveAction.Rename))
                    return Unsupported(r[..2]);
                if (LabelError(label, facts.FileSystem) is { } wrong)
                    return new DriveResult(DriveOutcome.Failed, wrong);
                int code = Port.SetLabel(r, label, false);
                // label.exe pose des questions quand le nom est vide et lit « /... » comme une option : pas d'élévation dans ces cas.
                if (code == AccessDenied && label.Length > 0 && label[0] != '/')
                    code = Port.SetLabel(r, label, true);
                return FromCode(code, r[..2]);
            });
        }
        catch (Win32Exception ex) { return FromCode(ex.NativeErrorCode, r[..2]); }
    }

    internal static string? LabelError(string label, string fileSystem)
    {
        bool wide = fileSystem.Equals("NTFS", StringComparison.OrdinalIgnoreCase)
            || fileSystem.Equals("ReFS", StringComparison.OrdinalIgnoreCase);
        int max = wide ? 32 : 11;
        if (label.Trim().Length > max)
            return ExtrasText.T("drive.label.long", max);
        return label.Any(c => char.IsControl(c) || (wide ? "\"" : "*?/\\|.,;:+=[]<>\"").Contains(c)) ? ExtrasText.T("drive.label.chars")
            : null;
    }

    internal static async Task<DriveResult> ConnectAsync(IntPtr owner, string? remote = null)
    {
        try
        {
            string? root = null;
            int code = await ShellSta.Run("DriveConnect", () => Port.ConnectDialog(owner, remote, out root), true);
            return FromCode(code, remote ?? "") with
            {
                Root = code == 0 ? Normalize(root) : null
            };
        }
        catch (Win32Exception ex) { return FromCode(ex.NativeErrorCode, remote ?? ""); }
    }

    static DriveResult Unsupported(string name) => new(DriveOutcome.Unsupported, ExtrasText.T("drive.unsupported", name));

    static DriveResult Describe(EjectReply r, string name) => r.Outcome switch
    {
        DriveOutcome.Done => new(r.Outcome, ExtrasText.T("drive.ejected", name)),
        DriveOutcome.InUse => new(r.Outcome, r.By is { Length: > 0 } by ? ExtrasText.T("drive.inuseby", name, by)
        : ExtrasText.T("drive.inuse", name)),
        DriveOutcome.Denied => new(r.Outcome, ExtrasText.T("drive.denied", name)),
        DriveOutcome.Unsupported => Unsupported(name),
        DriveOutcome.Cancelled => new(r.Outcome),
        _ => new(r.Outcome, ExtrasText.T("drive.failed", name, r.Error))
    };

    static DriveResult FromCode(int code, string name) => code switch
    {
        0 => new(DriveOutcome.Done),
        -1 or Cancelled => new(DriveOutcome.Cancelled),
        AccessDenied or WriteProtected => new(DriveOutcome.Denied, ExtrasText.T("drive.denied", name)),
        OpenFiles or DeviceInUse => new(DriveOutcome.InUse, ExtrasText.T("drive.inuse", name)),
        _ => new(DriveOutcome.Failed, ExtrasText.T("drive.failed", name, code))
    };
}
