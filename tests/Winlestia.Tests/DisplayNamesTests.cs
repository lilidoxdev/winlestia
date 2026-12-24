// C#12 / DisplayNames + CatalogueRules.IsSavedHelper : noms lisibles et processus d'aide déjà enregistrés.
using PanneauxGlass;
namespace Winlestia.Tests;
public class DisplayNamesTests
{
    static string? Run(string target, string name, string? shell = null, string? description = null, string arguments = "")
        => DisplayNames.Resolve(target, name, arguments, _ => shell, _ => description);

    [Fact]
    public void LnkTakesLocalizedShellName()
        => Assert.Equal("Explorateur de fichiers", Run(@"C:\P\File Explorer.lnk", "File Explorer", "Explorateur de fichiers"));

    [Fact]
    public void UntranslatedLnkKeepsCleanedName() => Assert.Null(Run(@"C:\P\Lancer Jeu.lnk", "Jeu", "Lancer Jeu"));

    [Fact]
    public void ExeTakesDescription() => Assert.Equal("Google Chrome", Run(@"C:\P\chrome.exe", "chrome", description: "Google Chrome"));

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("Application")]
    [InlineData("chrome.exe")]
    public void UselessDescriptionIsIgnored(string? text) => Assert.Null(Run(@"C:\P\chrome.exe", "chrome", description: text));

    [Fact]
    public void ChosenNamesArgumentsAndOtherTargetsAreLeftAlone()
    {
        Assert.Null(Run(@"C:\P\chrome.exe", "Navigateur", description: "Google Chrome"));
        Assert.Null(Run(@"C:\P\chrome.exe", "chrome", description: "Google Chrome", arguments: "--app-id=x"));
        Assert.Null(Run("steam://rungameid/1", "1", "x", "y"));
    }

    [Fact]
    public void SavedHelpersAreHiddenUnlessUserChosen()
    {
        var helper = new Entry { Id = @"dock:C:\P\steamwebhelper.exe", Name = "steamwebhelper", Target = @"C:\P\steamwebhelper.exe" };
        Assert.True(CatalogueRules.IsSavedHelper(helper, false));
        Assert.False(CatalogueRules.IsSavedHelper(helper, true));
        Assert.False(CatalogueRules.IsSavedHelper(new Entry { Id = @"dock:C:\P\chrome.exe", Target = @"C:\P\chrome.exe" }, false));
        Assert.False(CatalogueRules.IsSavedHelper(new Entry { Id = "name:x", Target = @"C:\P\setup.exe" }, false));
    }
}
