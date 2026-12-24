// Outils communs aux moteurs du shell.
//   ShellSta.Run(nom, corps, occupe)   exécute le corps sur un thread STA dédié (COM du shell, dialogues Windows) ; occupe = vrai retarde
//                                      le recyclage de l'instance résidente, comme une opération de fichiers.
//   Staging.NewDir()                   dossier temporaire où préparer un fichier avant de le copier par FileOps. Gardé un jour pour que
//                                      « Rétablir » retrouve sa source, puis supprimé à la préparation suivante.
//   Staging.Unique(dossier, nom)       chemin libre : « nom.ext », « nom (2).ext »...
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace WinlestiaFiles;

internal static class ShellSta
{
    internal static Task<T> Run<T>(string name, Func<T> body, bool busy = false)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var hold = busy ? FileOps.Busy() : null;
        var thread = new Thread(() =>
        {
            try
            {
                done.TrySetResult(body());
            }
            catch (Exception ex) { done.TrySetException(ex); }
            finally { hold?.Dispose(); }
        })
        {
            IsBackground = true,
            Name = name
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }
}

internal static class Staging
{
    static string Root => Path.Combine(Path.GetTempPath(), "Winlestia.Files.Staging");

    internal static string NewDir()
    {
        string root = Root;
        Directory.CreateDirectory(root);
        Safe.Try(() =>
        {
            foreach (var old in new DirectoryInfo(root).EnumerateDirectories())
            {
                if (Guid.TryParseExact(old.Name, "N", out _) && old.CreationTimeUtc < DateTime.UtcNow.AddDays(-1))
                    Safe.Try(() => old.Delete(true));
            }
        });
        return Directory.CreateDirectory(Path.Combine(root, Guid.NewGuid().ToString("N"))).FullName;
    }

    internal static string Unique(string folder, string name, Func<string, bool>? taken = null)
    {
        taken ??= p => File.Exists(p) || Directory.Exists(p);
        string stem = Path.GetFileNameWithoutExtension(name), ext = Path.GetExtension(name), path = Path.Combine(folder, name);
        for (int n = 2; taken(path); n++)
            path = Path.Combine(folder, $"{stem} ({n}){ext}");
        return path;
    }

    // Nom de fichier valide : caractères interdits retirés, longueur bornée (extension comprise dans les 255 du système de fichiers).
    internal static string CleanName(string name, int max = 200)
    {
        var clean = string.Concat(name.Split(Path.GetInvalidFileNameChars())).Trim().TrimEnd('.');
        return clean.Length > max ? clean[..max].TrimEnd(' ', '.') : clean;
    }
}
