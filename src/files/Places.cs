// Emplacements sans dossier sur disque, montrés par une page et non par une liste : Accueil, Ce PC, Réseau, et un ordinateur du réseau
// (« \\SERVEUR », dont la page liste les partages).
using System;

namespace WinlestiaFiles;

internal static class Places
{
    internal const string Home = VirtualFolders.HomeId, Network = VirtualFolders.NetworkId, Libraries = VirtualFolders.LibrariesId;

    internal static bool IsHome(string? path) => Same(path, Home);
    internal static bool IsNetwork(string? path) => Same(path, Network);
    internal static bool IsLibraries(string? path) => Same(path, Libraries);
    internal static bool IsServer(string? path) => VirtualFolders.IsUnc(path) && NetworkPlaces.IsServer(path!);
    internal static bool IsPage(string? path) => ThisPc.Is(path) || IsHome(path) || IsNetwork(path) || IsLibraries(path) || IsServer(path);

    internal static string HomeLabel => Words.Of("Home", "Accueil", "Inicio", "Главная");
    internal static string NetworkLabel => Words.Of("Network", "Réseau", "Red", "Сеть");
    internal static string LibrariesLabel => Words.Of("Libraries", "Bibliothèques", "Bibliotecas", "Библиотеки");

    // Nom affiché : onglet, fil d'Ariane, historique. Un dossier garde son chemin.
    internal static string Label(string path) => ThisPc.Is(path) ? ThisPc.Label : IsHome(path) ? HomeLabel : IsNetwork(path) ? NetworkLabel
        : IsLibraries(path) ? LibrariesLabel
        : VirtualFolders.IsRecycle(path) ? L.T("sb.recycle") : IsServer(path) ? path.Trim('\\') : path;

    // Dossier parent d'une page ou d'un partage ; null : pas de cas particulier.
    internal static string? ParentOf(string path) => IsServer(path) ? Network
        : VirtualFolders.IsUnc(path) && path.Trim('\\').Split('\\') is { Length: 2 } parts ? @"\\" + parts[0] : null;

    static bool Same(string? path, string id) => path != null && string.Equals(path.TrimEnd('\\'), id, StringComparison.OrdinalIgnoreCase);
}
