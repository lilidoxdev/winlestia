// C#12 / fixture FilesRouter / seuls des fichiers et dossiers temporaires fraîchement créés sont touchés.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using WinlestiaFiles;
namespace Winlestia.Tests;
public class FilesRouterTests
{
    [Fact]
    public void AllChecks()
    {
        string root = Path.Combine(Path.GetTempPath(), "WinlestiaFiles-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string dir = Path.Combine(root, "dossier");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(root, "a.txt");
            File.WriteAllText(file, "x");
            string zip = Path.Combine(root, "b.zip");
            File.WriteAllText(zip, "x");
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            bool IsExplorer(string a, string? expected = null)
            {
                var r = PathRouter.Route(a);
                return !r.IsOwn && r.Value == (expected ?? a);
            }
            string IsOwnValue(string a)
            {
                var r = PathRouter.Route(a);
                Assert.True(r.IsOwn, a);
                return r.Value;
            }
            bool IsOwn(string? a, string expected)
            {
                var r = PathRouter.Route(a);
                return r.IsOwn && r.Value == expected;
            }
            string downloads = IsOwnValue("shell:Downloads");
            Assert.True(Path.IsPathFullyQualified(downloads), "knownFolderResolvesToDisk");
            Assert.True(IsOwn("SHELL:Downloads\\sous", Path.Combine(downloads, "sous")), "shellPrefixIsCaseInsensitive");
            Assert.True(IsOwn("::{645FF040-5081-101B-9F08-00AA002F954E}", VirtualFolders.RecycleId), "recycleGuidIsOwn");
            Assert.True(IsOwn("shell:RecycleBinFolder", VirtualFolders.RecycleId), "recycleNameIsOwn");
            Assert.True(IsOwn("shell:MyComputerFolder", VirtualFolders.ThisPcId), "thisPcIsOwn");
            Assert.True(IsExplorer("shell:ControlPanelFolder"), "controlPanelGoesToExplorer");
            Assert.True(IsExplorer(@"::{20D04FE0-3AEA-1069-A2D8-08002B30309D}\\\?\usb#vid"), "mtpGoesToExplorer");
            Assert.True(IsOwn(@"\\server\share", @"\\server\share"), "uncIsOwn");
            Assert.True(IsOwn("//server/share/d/", @"\\server\share\d"), "uncForwardSlashes");
            Assert.True(IsOwn(@"\\?\UNC\server\share", @"\\server\share"), "extendedUncIsOwn");
            Assert.True(IsOwn(@"\\server", @"\\server"), "bareServerIsOwn");
            Assert.True(IsOwn("shell:Libraries", VirtualFolders.LibrariesId), "librariesAreOwn");
            Assert.True(IsOwn(@"\\?\C:\", @"C:\"), "extendedDrivePrefixIsOwn");
            var shown = PathRouter.Route(file);   // jamais confié tel quel à l'Explorateur, qui l'exécuterait
            Assert.True(shown.IsOwn && shown.Select == file && shown.Value == Path.GetDirectoryName(file), "existingFileIsSelectedInFiles");
            Assert.True(IsOwn(zip, zip), "zipIsOwn");
            Assert.True(IsOwn(Path.Combine(zip, "dedans"), Path.Combine(zip, "dedans")), "insideZipIsOwn");
            Assert.True(IsOwn(Path.Combine(root, "absent.zip"), Path.Combine(root, "absent.zip")), "missingZipNeverGoesToExplorer");
            Assert.True(IsExplorer(Path.Combine(root, "absent")), "nonexistentFolderGoesToExplorer");
            void Selects(string target, string value, string select)
            {
                var r = PathRouter.Route("--select " + target);
                Assert.True(r.IsOwn && r.Value == value && r.Select == select, "select " + target);
            }
            Selects(file, root, file);
            Selects("\"" + dir + "\"", root, dir);
            Selects(zip, root, zip);
            Selects(@"C:\", VirtualFolders.ThisPcId, @"C:\");
            Selects(@"\\srv\share\f.txt", @"\\srv\share", @"\\srv\share\f.txt");
            Assert.True(IsOwn(dir, dir), "existingFolderIsOwn");
            Assert.True(IsOwn("C:", @"C:\"), "driveLetterGetsRootSlash");
            Assert.True(IsOwn(@"C:\", @"C:\"), "driveRootStaysRoot");
            Assert.True(IsOwn("\"" + dir + "\"", dir), "quotedPathIsOwn");
            Assert.True(IsOwn(dir + @"\", dir), "trailingSlashIsRemoved");
            Assert.True(IsOwn(dir.Replace('\\', '/') + "/", dir), "forwardSlashIsNormalized");
            Assert.True(IsOwn("", profile), "emptyIsUserProfile");
            Assert.True(IsOwn(null, profile), "nullIsUserProfile");
            Assert.True(IsExplorer("\"shell:ControlPanelFolder\""), "originalArgIsKeptForExplorer");
            // Les racines de lecteur / partage arrivent avec un guillemet pendant ("<exe>" "%1" avec %1 = C:\)
            Assert.True(IsOwn("C:\"", @"C:\"), "rootCQuote");
            Assert.True(PathRouter.Clean("D:\"") == @"D:\", "rootDQuoteCleaned");
            Assert.True(Directory.Exists(@"Q:\") || IsExplorer("Q:\"", @"Q:\"), "rootUnusedDriveGoesToExplorerNormalised");
            Assert.True(IsOwn("\\\\srv\\share\"", @"\\srv\share"), "uncRootQuoteIsOwn");
            Assert.True(PathRouter.Clean("\\\\srv\\share\"") == @"\\srv\share\"
                && PathRouter.Clean(@"\\srv\share\sub\") == @"\\srv\share\sub\", "uncRootCleanDirect");
            Assert.True(Directory.Exists(@"C:\Program Files") && IsOwn("C:\\Program Files\"", @"C:\Program Files"),
                "programFilesDanglingQuote");
            Assert.True(PathRouter.Clean(@"C:\Users\x") == @"C:\Users\x" && PathRouter.Clean("\"C:\\a b\"") == "\"C:\\a b\""
                && PathRouter.Clean(null) == "", "normalPathUnchanged");
            Assert.True(PathRouter.Clean("a\"\"") == "a\"", "onlyOneQuoteStripped");
            Assert.True(IsOwn(dir, dir), "normalFolderStillOwn");
        }
        finally { TempDir.Delete(root); }
    }
}
