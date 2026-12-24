// C# 12, fichier Log.cs, cible Windows 11 / .NET 8, journal court de l'assistant (aucune donnée personnelle)
using System;
using System.IO;

namespace WinlestiaSensors;

internal static class Log
{
    const long MaxBytes = 64 * 1024;
    static readonly object gate = new();

    // Seulement dans Program Files (réservé aux administrateurs) ; jamais dans un dossier modifiable par un utilisateur.
    internal static string Folder => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        "Winlestia", "Sensors");

    // Vrai pendant l'installation, avant la copie dans Program Files.
    internal static volatile bool Suspended;

    internal static string Path => System.IO.Path.Combine(Folder, "sensors.log");

    // Résumé sans message d'exception (peut contenir nom d'utilisateur ou chemins) : type et HRESULT.
    internal static string Describe(Exception ex) => ex.GetType().Name + " 0x" + ex.HResult.ToString("X8");

    // Journal de secours : avant la copie (Program Files absent) ou pendant l'installation. Dossier créé avec une ACL réservée aux
    // administrateurs (lecture pour les utilisateurs), jamais suivi s'il est remplacé par un lien.
    internal static string FallbackFolder => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Winlestia");

    internal static string FallbackPath => System.IO.Path.Combine(FallbackFolder, "sensors-install.log");

    internal static void Write(string message)
    {
        lock (gate)
        {
            try
            {
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + Environment.NewLine;
                var dir = new DirectoryInfo(Folder);
                // Pas de dossier (avant la copie de l'installation) ou installation en cours : journal de secours.
                if (Suspended || !dir.Exists || dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    Append(FallbackFolder, FallbackPath, line, true);
                    return;
                }
                Append(Folder, Path, line, false);
            }
            catch (Exception) { }
        }
    }

    static void Append(string folder, string path, string line, bool create)
    {
        var dir = new DirectoryInfo(folder);
        if (!dir.Exists)
        {
            if (!create)
                return;
            var security = new System.Security.AccessControl.DirectorySecurity();
            security.SetAccessRuleProtection(true, false);
            const System.Security.AccessControl.InheritanceFlags inherit = System.Security.AccessControl.InheritanceFlags.ContainerInherit
                | System.Security.AccessControl.InheritanceFlags.ObjectInherit;
            foreach (var sid in new[] { System.Security.Principal.WellKnownSidType.LocalSystemSid,
                System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid })
                security.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(
                    new System.Security.Principal.SecurityIdentifier(sid, null), System.Security.AccessControl.FileSystemRights.FullControl,
                    inherit, System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
            security.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(
                new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinUsersSid, null),
                System.Security.AccessControl.FileSystemRights.ReadAndExecute, inherit,
                System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
            dir.Create(security);
            dir.Refresh();
        }
        if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
            return;
        // Dossier de secours (ProgramData, accessible en écriture à la création) : propriétaire Administrateurs ou SYSTEM exigé.
        if (create && !OwnedByAdminOrSystem(dir))
            return;
        var info = new FileInfo(path);
        bool truncate = false;
        if (info.Exists)
        {
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                return;
            truncate = info.Length > MaxBytes;
        }
        // Jamais de suppression : au-delà de la limite, le fichier est tronqué à l'ouverture.
        using var stream = new FileStream(path, truncate ? FileMode.Create : FileMode.Append, FileAccess.Write, FileShare.Read);
        if (LinkCount(stream) > 1)
            return;
        var bytes = new System.Text.UTF8Encoding(false).GetBytes(line);
        stream.Write(bytes, 0, bytes.Length);
    }

    static bool OwnedByAdminOrSystem(DirectoryInfo dir)
    {
        try
        {
            var owner = dir.GetAccessControl(System.Security.AccessControl.AccessControlSections.Owner)
                .GetOwner(typeof(System.Security.Principal.SecurityIdentifier)) as System.Security.Principal.SecurityIdentifier;
            return owner != null && (owner.IsWellKnown(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid)
                || owner.IsWellKnown(System.Security.Principal.WellKnownSidType.LocalSystemSid));
        }
        catch (Exception) { return false; }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct ByHandleInfo
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Creation, Access, Write;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file, out ByHandleInfo info);

    // Nombre de liens physiques du fichier ouvert ; 1 si inconnu.
    static uint LinkCount(FileStream stream)
        => GetFileInformationByHandle(stream.SafeFileHandle, out var info) ? info.Links : 1;
}
