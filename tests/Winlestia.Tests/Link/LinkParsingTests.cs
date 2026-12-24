// Winlestia Link : lecteur de lignes, nettoyage des noms de fichiers.
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PanneauxGlass.Link;
namespace Winlestia.Tests.Link;

public class LinkParsingTests
{
    [Fact]
    public void DeviceNamesLoseForbiddenPunctuationAndAreCapped()
    {
        Assert.Equal("Pixel 8", LinkContext.SafeName("Pixel 8!?", "x"));
        Assert.Equal("x", LinkContext.SafeName("...;;", "x"));
        Assert.Equal(32, LinkContext.SafeName(new string('a', 80), "x").Length);
    }

    [Fact]
    public async Task LineReaderSplitsPacketsAndKeepsRemainder()
    {
        var ms = new MemoryStream(Encoding.UTF8.GetBytes("{\"a\":1}\n{\"b\":2}\r\nrest"));
        var reader = new LineReader(ms);
        Assert.Equal("{\"a\":1}", await reader.ReadLineAsync(100, CancellationToken.None));
        Assert.Equal("{\"b\":2}", await reader.ReadLineAsync(100, CancellationToken.None));
        Assert.Null(await reader.ReadLineAsync(100, CancellationToken.None));
    }

    [Fact]
    public async Task LineReaderRefusesOversizedLines()
    {
        var reader = new LineReader(new MemoryStream(new byte[5000].Select(_ => (byte)'x').ToArray()));
        await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadLineAsync(1000, CancellationToken.None));
    }
}

public class FileNameSanitizerTests
{
    [Theory]
    [InlineData("../../evil.txt", "evil.txt")]
    [InlineData("..\\..\\windows\\evil.dll", "evil.dll")]
    [InlineData("C:\\Users\\x\\a.txt", "a.txt")]
    [InlineData("a:b.txt", "a_b.txt")]
    [InlineData("name.txt. ", "name.txt")]
    [InlineData("..", "file")]
    [InlineData("", "file")]
    [InlineData("a<b>c|d?.txt", "a_b_c_d_.txt")]
    [InlineData("IMG_0042.jpg", "IMG_0042.jpg")]
    public void NamesAreReducedToOneSafeSegment(string raw, string expected) => Assert.Equal(expected, FileNameSanitizer.Clean(raw));

    [Theory]
    [InlineData("CON", "_CON")]
    [InlineData("nul.txt", "_nul.txt")]
    [InlineData("COM1.log", "_COM1.log")]
    [InlineData("lpt9", "_lpt9")]
    [InlineData("console.txt", "console.txt")]
    public void ReservedDeviceNamesAreDefused(string raw, string expected) => Assert.Equal(expected, FileNameSanitizer.Clean(raw));

    [Fact]
    public void NullAndControlCharactersAreHandled()
    {
        Assert.Equal("file", FileNameSanitizer.Clean(null));
        Assert.Equal("ab.txt", FileNameSanitizer.Clean("a\u0001b.txt"));
        Assert.DoesNotContain('\u202E', FileNameSanitizer.Clean("a\u202Etxt.exe"));
    }

    [Fact]
    public void LongNamesKeepTheirExtension()
    {
        string name = FileNameSanitizer.Clean(new string('a', 400) + ".jpg");
        Assert.True(name.Length <= 150);
        Assert.EndsWith(".jpg", name);
    }

    [Fact]
    public void DuplicatesGetNumberedSuffixWithoutOverwriting()
    {
        using var dir = new TempDir();
        string path;
        using (FileNameSanitizer.CreateUnique(dir.Path, "a.txt", out path)) { }
        Assert.Equal("a.txt", Path.GetFileName(path));
        using (FileNameSanitizer.CreateUnique(dir.Path, "a.txt", out path)) { }
        Assert.Equal("a (2).txt", Path.GetFileName(path));
        using (FileNameSanitizer.CreateUnique(dir.Path, "a.txt", out path)) { }
        Assert.Equal("a (3).txt", Path.GetFileName(path));
        Assert.Equal("noext (2)", FileNameSanitizer.Numbered("noext", 2));
    }
}
