using System;
using System.IO;
using System.Linq;
using WinlestiaFiles;
using Xunit;

namespace Winlestia.Tests;

public class FilesLibrariesTests
{
    [Fact]
    public void Lit_les_dossiers_dedoublonnes_et_ignore_le_reste()
    {
        using var dir = new TempDir();
        string file = dir.Combine("Projets.library-ms");
        string One(string url) => "<searchConnectorDescription><simpleLocation><url>" + url
            + "</url></simpleLocation></searchConnectorDescription>";
        File.WriteAllText(
            file, "<?xml version=\"1.0\"?><libraryDescription "
            + "xmlns=\"http://schemas.microsoft.com/windows/2009/library\"><searchConnectorDescriptionList>"
            + One(@"C:\A\") + One(@"c:\a") + One("mapi://x") + One("knownfolder:{pas-un-guid}")
            + One("knownfolder:{FDD39AD0-238F-46AF-ADB4-6C85480369C7}")
            + "</searchConnectorDescriptionList></libraryDescription>");
        var folders = Libraries.Folders(file);
        Assert.Equal(@"C:\A", folders[0]);
        Assert.Equal(2, folders.Count);
        Assert.True(Path.IsPathFullyQualified(folders[1]));
    }

    [Fact]
    public void Un_fichier_abime_ou_avec_DTD_ne_donne_rien()
    {
        using var dir = new TempDir();
        string bad = dir.Combine("a.library-ms"), dtd = dir.Combine("b.library-ms");
        File.WriteAllText(bad, "<library");
        File.WriteAllText(dtd, "<!DOCTYPE a [<!ENTITY x \"y\">]><a><simpleLocation><url>C:\\A</url></simpleLocation></a>");
        Assert.Empty(Libraries.Folders(bad));
        Assert.Empty(Libraries.Folders(dtd));
        Assert.Empty(Libraries.Folders(dir.Combine("absent.library-ms")));
    }

    [Theory]
    [InlineData(FileAttributes.Normal, false)]
    [InlineData(FileAttributes.System, false)]
    [InlineData(FileAttributes.Hidden | FileAttributes.System, true)]
    public void Les_fichiers_proteges_restent_masques_avec_les_caches_affiches(FileAttributes attributes, bool off) =>
        Assert.Equal(off, HiddenRule.Off(attributes, true));
}
