// Contenu de la Corbeille lu dans $Recycle.Bin\<SID> (fichiers $I = métadonnées, $R = données). Derrière une interface : les tests
// fournissent leurs propres dossiers temporaires, jamais la vraie Corbeille.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Principal;
using System.Text;

namespace WinlestiaFiles;

internal sealed record RecycledItem(string DataPath, string InfoPath, string OriginalPath, DateTime Deleted, long Size, bool IsDir)
{
    internal string Name => Path.GetFileName(OriginalPath);
}

internal interface IRecycleBin
{
    List<RecycledItem> List();
    // IOException si un élément occupe déjà l'emplacement d'origine (rien n'est écrasé).
    void Restore(RecycledItem item);
    void Delete(RecycledItem item);
}

internal sealed class RecycleBinFiles : IRecycleBin
{
    internal static IRecycleBin Current = new RecycleBinFiles(UserFolders);

    readonly Func<IEnumerable<string>> folders;
    internal RecycleBinFiles(Func<IEnumerable<string>> folders)
    {
        this.folders = folders;
    }

    static IEnumerable<string> UserFolders()
    {
        using var me = WindowsIdentity.GetCurrent();
        string sid = me.User!.Value;
        foreach (var d in DriveInfo.GetDrives())
            if (d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady)
                yield return Path.Combine(d.Name, "$Recycle.Bin", sid);
    }

    public List<RecycledItem> List()
    {
        var list = new List<RecycledItem>();
        foreach (var folder in folders())
        {
            string[] infos;
            try
            {
                if (!Directory.Exists(folder))
                    continue;
                infos = Directory.GetFiles(folder, "$I*");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (var info in infos)
                if (Read(info) is { } item)
                    list.Add(item);
        }
        return list;
    }

    // Format : version (8 octets), taille (8), date FILETIME (8), puis version 2 = longueur + chemin, version 1 = 520 octets.
    static RecycledItem? Read(string info)
    {
        try
        {
            string name = Path.GetFileName(info);
            string data = Path.Combine(Path.GetDirectoryName(info)!, "$R" + name[2..]);
            bool dir = Directory.Exists(data);
            if (!dir && !File.Exists(data))
                return null;
            byte[] b = File.ReadAllBytes(info);
            if (b.Length < 28)
                return null;
            long version = BitConverter.ToInt64(b, 0), size = BitConverter.ToInt64(b, 8), time = BitConverter.ToInt64(b, 16);
            string original = version == 2
                ? Encoding.Unicode.GetString(b, 28, Math.Min(BitConverter.ToInt32(b, 24) * 2, b.Length - 28))
                : Encoding.Unicode.GetString(b, 24, Math.Min(520, b.Length - 24));
            int end = original.IndexOf('\0');
            if (end >= 0)
                original = original[..end];
            if (!Path.IsPathFullyQualified(original))
                return null;
            return new RecycledItem(data, info, original, DateTime.FromFileTime(time), size, dir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    public void Restore(RecycledItem item)
    {
        Links.Demand(item.OriginalPath);
        if (File.Exists(item.OriginalPath) || Directory.Exists(item.OriginalPath))
            throw new IOException(item.OriginalPath);
        Directory.CreateDirectory(Path.GetDirectoryName(item.OriginalPath)!);
        if (item.IsDir)
            Directory.Move(item.DataPath, item.OriginalPath);
        else
            File.Move(item.DataPath, item.OriginalPath);
        File.Delete(item.InfoPath);
    }

    public void Delete(RecycledItem item)
    {
        string data = Links.Exact(item.DataPath);   // les sous-dossiers gardent ce chemin : lecture et suppression visent le même objet
        if (Directory.Exists(data))
            DeleteTree(new DirectoryInfo(data));
        else if (File.Exists(data))
        {
            File.SetAttributes(data, FileAttributes.Normal);
            File.Delete(data);
        }
        File.Delete(item.InfoPath);
    }

    // Les jonctions et liens sont retirés sans jamais être suivis. Seule exception parmi les marques de réanalyse : OneDrive, dont un
    // dossier encore plein ne peut pas être retiré d'un coup.
    static void DeleteTree(DirectoryInfo dir)
    {
        dir.Refresh();   // la liste du dossier parent date : il a pu devenir un lien depuis
        if (!Links.Closed(dir))
        {
            foreach (var sub in dir.GetDirectories())
                DeleteTree(sub);
            foreach (var file in dir.GetFiles())
            {
                file.Attributes = FileAttributes.Normal;
                file.Delete();
            }
            dir.Attributes = FileAttributes.Directory;
        }
        dir.Delete();
    }
}
