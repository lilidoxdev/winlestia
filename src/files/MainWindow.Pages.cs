// Menus des pages Accueil, Ce PC et Réseau.
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    const uint PgOpen = 1, PgTab = 2, PgWindow = 3, PgFavorite = 4, PgWindows = 5, PgShow = 6, PgCopy = 7, PgConnect = 8, PgRefresh = 9,
        PgProperties = 10;

    internal static string ConnectText => ConnectLabel + "…";
    static string ConnectLabel =>
        Words.Of("Map a network drive", "Connecter un lecteur réseau", "Conectar a unidad de red", "Подключить сетевой диск");

    internal string PlaceName(string path) => sidebar.DefaultLabel(path);
    internal void ConnectDrive() => Fire(() => ConnectDriveAsync());

    // Fond d'une page.
    internal void ShowPageMenu()
    {
        uint id = NativeMenu.Show(Hwnd, new NativeMenu.Item?[] { new(PgConnect, ConnectText), null,
            new(PgRefresh, L.M("cx.refresh", "F5")) }, pageIcons);
        if (id == PgConnect)
            ConnectDrive();
        else if (id == PgRefresh)
            Active.Reload();
    }

    // Une carte ou une ligne de page, ou une entrée « page » de la barre latérale.
    internal void ShowPlaceMenu(string path, bool file) => Fire(() => PlaceMenuAsync(path, file));

    async Task PlaceMenuAsync(string path, bool file)
    {
        bool special = Places.IsPage(path);
        bool pinned = false;
        if (!file && !special)
        {
            var read = HomeItems.FoldersAsync();
            await Task.WhenAny(read, Task.Delay(MenuWaitMs));
            pinned = read.IsCompletedSuccessfully && read.Result.Any(f => f.Pinned && Norm(f.Path) == Norm(path));
        }
        if (closed)
            return;
        var items = new List<NativeMenu.Item?> { new(PgOpen, L.T("cx.open")) };
        if (file)
            items.Add(new(PgShow,
                Words.Of("Open file location", "Ouvrir l'emplacement du fichier", "Abrir la ubicación del archivo", "Расположение файла")));
        else
        {
            items.Add(new(PgTab, L.T("cx.opentab")));
            items.Add(new(PgWindow,
                Words.Of("Open in new window", "Ouvrir dans une nouvelle fenêtre", "Abrir en una ventana nueva", "Открыть в новом окне")));
        }
        if (!file && !special)
        {
            items.Add(null);
            items.Add(new(PgFavorite, L.T(QuickAccess.IsPinned(path) ? "cx.unpin" : "cx.pin")));
            items.Add(new(PgWindows, pinned
                ? Words.Of("Unpin from Windows Quick access", "Détacher de l'accès rapide de Windows", "Desanclar del acceso rápido de "
                + "Windows", "Открепить от быстрого доступа Windows")
                : Words.Of("Pin to Windows Quick access", "Épingler à l'accès rapide de Windows",
                    "Anclar al acceso rápido de Windows", "Закрепить в быстром доступе Windows")));
            if (Places.IsServer(ParentOf(path) ?? ""))
                items.Add(new(PgConnect, ConnectText));
        }
        if (!special)
        {
            items.Add(null);
            items.Add(new(PgCopy, L.T("cx.copypath.full")));
            items.Add(new(PgProperties, L.M("cx.props", "Alt+Enter")));
        }
        await RunPlace(NativeMenu.Show(Hwnd, items, pageIcons), path, file, pinned);
    }

    async Task RunPlace(uint id, string path, bool file, bool pinned)
    {
        switch (id)
        {
            case PgOpen when file:
                Open(new FileItem(System.IO.Path.GetFileName(path), path, false, 0, default, ""));
                break;
            case PgOpen:
                Active.Go(path);
                break;
            case PgTab:
                AddTab(path);
                break;
            case PgWindow:
                OpenWindow(path);
                break;
            case PgShow when System.IO.Path.GetDirectoryName(path) is { } folder:
                await ShowAt(folder, path);
                break;
            case PgFavorite:
                TogglePin(new List<string> { path });
                Active.Reload();
                break;
            case PgWindows:
                if (!await HomeItems.PinAsync(path, !pinned))
                    Toast(Words.Of("Windows did not change Quick access.", "Windows n'a pas modifié l'accès rapide.", "Windows no modificó "
                        + "el acceso rápido.", "Windows не изменила быстрый доступ."));
                if (!closed && Places.IsHome(Active.Location))
                    Active.Reload();
                break;
            case PgConnect:
                await ConnectDriveAsync(path);
                break;
            case PgCopy:
                await Written(ClipboardAccess.WriteTextAsync(Hwnd, path));
                break;
            case PgProperties:
                ShowProperties(new[] { path });
                break;
        }
    }
}
