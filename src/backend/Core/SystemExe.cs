// Outils de Windows toujours lancés par chemin complet : un nom nu est d'abord cherché dans le dossier de l'application.
using System;
using System.IO;

namespace PanneauxGlass;

internal static class SystemExe
{
    internal static string Explorer => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
    internal static string In32(string name) => Path.Combine(Environment.SystemDirectory, name);
}
