// Menu d'un lecteur : éjecter, renommer, formater, optimiser, nettoyer, déconnecter, connecter (moteur : DriveActions).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    const uint CxDriveBase = 70, CxConnect = 78;
    DriveFacts? driveFacts;      // lu juste avant d'ouvrir le menu ; null : lecteur muet, le menu reste réduit

    async Task ShowDriveMenuAsync(string root)
    {
        var read = DriveActions.ReadAsync(root);
        await Task.WhenAny(read, Task.Delay(MenuWaitMs));
        if (closed)
            return;
        driveFacts = read.IsCompletedSuccessfully ? read.Result : null;
        ShowMenuNow(null, root);
    }

    void AddDriveItems(List<NativeMenu.Item?> items)
    {
        if (driveFacts is not { } facts || DriveActions.Available(facts) is not { Count: > 0 } actions)
            return;
        items.Add(null);
        foreach (var action in actions)
            items.Add(new(CxDriveBase + (uint)action, DriveActions.Text(action)));
    }

    // Toutes les fenêtres quittent le lecteur (onglets, second volet) : c'est aussi ce qui arrête surveillance et lectures en cours.
    // Les dossiers restent dans l'historique, Précédent y ramène si le lecteur n'est finalement pas retiré.
    internal static void LeaveDrive(string root)
    {
        string prefix = root.TrimEnd('\\') + "\\";
        foreach (var window in Windows())
        {
            window.ReleasePreview();
            foreach (var tab in window.AllTabs.ToList())
                if ((tab.Location.TrimEnd('\\') + "\\").StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    tab.Go(ThisPc.Path);
        }
    }

    static bool NeedsRelease(DriveAction action) => action is DriveAction.Eject or DriveAction.Disconnect or DriveAction.Format;

    internal async Task<DriveResult?> RunDriveAsync(DriveAction action, string root)
    {
        DriveResult result;
        if (action == DriveAction.Rename)
        {
            var facts = await DriveActions.ReadAsync(root);
            if (facts == null || AskText(this, DriveActions.Text(action), facts.Label, t =>
                DriveActions.LabelError(t, facts.FileSystem)) is not { } name
                || name.Trim() == facts.Label)
                return null;
            result = await DriveActions.RenameAsync(root, name);
        }
        else
        {
            if (NeedsRelease(action))
                LeaveDrive(root);
            result = await DriveActions.RunAsync(action, Hwnd, root);
        }
        if (result.Message.Length > 0)
            Toast(result.Message);
        else if (action == DriveAction.Eject && result.Ok)
            Toast(ExtrasText.T("drive.ejected", root.TrimEnd('\\')));
        RefreshDrives();
        return result;
    }

    internal async Task ConnectDriveAsync(string? share = null)
    {
        var result = await DriveActions.ConnectAsync(Hwnd, share);
        if (result.Message.Length > 0)
            Toast(result.Message);
        RefreshDrives();
        if (result is { Ok: true, Root: { } root })
            Active.Go(root);
    }

    static void RefreshDrives()
    {
        foreach (var window in Windows())
            _ = window.sidebar.DevicesChanged();     // les pages Ce PC suivent (DrivesChanged)
    }

    internal static Func<Window, string, string, Func<string, string?>, string?> AskText = TextDialog.Ask;
}
