using System;
using System.Threading.Tasks;
using PanneauxGlass;
using Xunit;

namespace Winlestia.Tests;

// Un mot de passe copié depuis un gestionnaire ne doit jamais entrer dans l'historique du presse-papiers.
public class ClipboardConfidentialTests
{
    static Task<bool> Check(string? format, byte[]? value = null) =>
        ClipboardService.Confidential(name => name == format, () => Task.FromResult(value));

    [Fact]
    public async Task PlainCopyIsKept() => Assert.False(await Check(null));

    [Theory]
    [InlineData("ExcludeClipboardContentFromMonitorProcessing")]
    [InlineData("Clipboard Viewer Ignore")]
    public async Task ExclusionFormatsAreRespected(string format) => Assert.True(await Check(format));

    [Fact]
    public async Task HistoryFlagIsReadByValue()
    {
        Assert.True(await Check("CanIncludeInClipboardHistory", new byte[] { 0, 0, 0, 0 }));
        Assert.False(await Check("CanIncludeInClipboardHistory", new byte[] { 1, 0, 0, 0 }));
    }

    // La dictée emprunte le presse-papiers puis le rend : un marqueur vide doit survivre à l'aller-retour.
    [Theory]
    [InlineData("ExcludeClipboardContentFromMonitorProcessing")]
    [InlineData("Clipboard Viewer Ignore")]
    [InlineData("CanIncludeInClipboardHistory")]
    public async Task DictationRestoresEmptyMarkers(string format)
    {
        var restored = Assert.IsType<System.IO.MemoryStream>(TextInjector.Restorable(format, null));
        Assert.True(await Check(format, restored.ToArray()));
        Assert.Null(TextInjector.Restorable("Text", null));
        Assert.Equal("abc", TextInjector.Restorable(format, "abc"));
    }

    [Fact]
    public async Task UnreadableFlagCountsAsConfidential()
    {
        Assert.True(await Check("CanIncludeInClipboardHistory"));
        Assert.True(await Check("CanIncludeInClipboardHistory", new byte[] { 1 }));
        Assert.True(await ClipboardService.Confidential(name => name == "CanIncludeInClipboardHistory",
            () => throw new InvalidOperationException()));
    }
}
