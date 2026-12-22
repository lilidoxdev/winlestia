// Winlestia Link : trames et identité KDE Connect, code de vérification, lecteur de lignes, nettoyage des noms de fichiers.
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using PanneauxGlass.Link;
using PanneauxGlass.Link.KdeConnect;
namespace Winlestia.Tests.Link;

public class LinkParsingTests
{
    const string Id = "740bd4b9b4184ee497d6caf1da8151be";

    [Fact]
    public void PacketRoundTripsWithPayload()
    {
        var p = new KdePacket("kdeconnect.share.request", new JsonObject { ["filename"] = "a.png" }) { PayloadSize = 882, PayloadPort = 1739 };
        string line = p.ToLine();
        Assert.EndsWith("\n", line);
        var back = KdePacket.TryParse(line.TrimEnd());
        Assert.NotNull(back);
        Assert.Equal("kdeconnect.share.request", back!.Type);
        Assert.Equal("a.png", back.Str("filename"));
        Assert.Equal(882, back.PayloadSize);
        Assert.Equal(1739, back.PayloadPort);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("{\"id\":0,\"body\":{}}")]
    [InlineData("{\"type\":5}")]
    public void MalformedPacketsAreRejected(string line) => Assert.Null(KdePacket.TryParse(line));

    [Fact]
    public void IdentityIsBuiltAndParsed()
    {
        var packet = KdeIdentity.Build(Id, "PC", 1716, "ffffffffffffffffffffffffffffffff");
        var id = KdeIdentity.From(KdePacket.TryParse(packet.ToLine().TrimEnd()));
        Assert.NotNull(id);
        Assert.Equal(Id, id!.DeviceId);
        Assert.Equal(8, id.ProtocolVersion);
        Assert.Equal(1716, id.TcpPort);
        Assert.Equal("ffffffffffffffffffffffffffffffff", id.TargetDeviceId);
        Assert.Equal("desktop", packet.Str("deviceType"));
        Assert.Contains("kdeconnect.share.request", packet.Body["incomingCapabilities"]!.ToJsonString());
    }

    [Theory]
    [InlineData("short", 8)]
    [InlineData("740bd4b9b4184ee497d6caf1da8151be", 6)]
    [InlineData("740bd4b9b4184ee497d6caf1da8151be", 9)]
    [InlineData("740bd4b9b4184ee497d6caf1da8151b!", 8)]
    public void IdentityWithBadIdOrVersionIsRefused(string id, int version)
    {
        var body = new JsonObject { ["deviceId"] = id, ["protocolVersion"] = (long)version, ["deviceName"] = "x" };
        Assert.Null(KdeIdentity.From(new KdePacket("kdeconnect.identity", body)));
    }

    [Fact]
    public void Protocol7IsAccepted()
    {
        var body = new JsonObject { ["deviceId"] = Id, ["protocolVersion"] = 7L, ["deviceName"] = "Pixel 8", ["deviceType"] = "phone" };
        Assert.Equal(7, KdeIdentity.From(new KdePacket("kdeconnect.identity", body))!.ProtocolVersion);
    }

    [Fact]
    public void DeviceNamesLoseForbiddenPunctuationAndAreCapped()
    {
        Assert.Equal("Pixel 8", LinkContext.SafeName("Pixel 8!?", "x"));
        Assert.Equal("x", LinkContext.SafeName("...;;", "x"));
        Assert.Equal(32, LinkContext.SafeName(new string('a', 80), "x").Length);
    }

    [Fact]
    public void VerificationCodeIgnoresKeyOrderAndUsesTimestamp()
    {
        byte[] a = { 1, 2, 3 }, b = { 9, 8, 7 };
        string code = KdeCodes.Verification(a, b, 1700000000);
        Assert.Equal(8, code.Length);
        Assert.Equal(code, KdeCodes.Verification(b, a, 1700000000));
        Assert.NotEqual(code, KdeCodes.Verification(a, b, 1700000001));
        var expected = System.Security.Cryptography.SHA256.HashData(new byte[] { 1, 2, 3, 9, 8, 7 }.Concat(Encoding.UTF8.GetBytes("1700000000")).ToArray());
        Assert.Equal(Convert.ToHexString(expected)[..8].ToLowerInvariant(), code);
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

    [Fact]
    public async Task PlainLineReaderDoesNotSwallowFollowingBytes()
    {
        var ms = new MemoryStream(Encoding.UTF8.GetBytes("hello\nTLS"));
        Assert.Equal("hello", await LineReader.ReadPlainLineAsync(ms, 100, CancellationToken.None));
        Assert.Equal('T', ms.ReadByte());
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
        Assert.Equal("a_b.txt", FileNameSanitizer.Clean("a\u0001b.txt"));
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
