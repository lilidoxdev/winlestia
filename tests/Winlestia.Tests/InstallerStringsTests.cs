using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Xunit;

namespace Winlestia.Tests;

public class InstallerStringsTests
{
    static Dictionary<string, string> Read(string lang, [CallerFilePath] string here = "") =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!,
            "..", "..", "installer", "WinlestiaSetup", "Strings", lang + ".json")))!;

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("ru")]
    public void Installer_languages_have_the_french_keys_and_placeholders(string lang)
    {
        var fr = Read("fr");
        var other = Read(lang);
        Assert.Equal(fr.Keys.Order(), other.Keys.Order());
        foreach (var (key, text) in fr)
        {
            Assert.False(string.IsNullOrWhiteSpace(other[key]), key);
            for (int i = 0; i < 3; i++) Assert.Equal(text.Contains("{" + i + "}"), other[key].Contains("{" + i + "}"));
        }
    }
}
