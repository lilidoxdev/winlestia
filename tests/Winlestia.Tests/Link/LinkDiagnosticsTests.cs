// Winlestia Link : journal de diagnostic (link.log : plafond, rotation, raisons de rejet) et état réseau (profil public, pare-feu).
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using PanneauxGlass.Link;
namespace Winlestia.Tests.Link;

public class LinkDiagnosticsTests
{
    static string Read(string path)
    {
        if (!File.Exists(path))
            return "";
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var r = new StreamReader(f, Encoding.UTF8);
        return r.ReadToEnd();
    }

    [Fact]
    public void LogLinesAreTimestampedAndCategorised()
    {
        using var box = new LinkSandbox();
        var log = new LinkLog(box.Dir.Combine("link"));
        log.Write("kde", "hello");
        string text = Read(log.FilePath);
        Assert.Matches(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3} \[kde\] hello\r?\n$", text);
        Assert.Equal("link.log", Path.GetFileName(log.FilePath));
    }

    [Fact]
    public void LogRollsOverToOldFileAtTheCap()
    {
        using var box = new LinkSandbox();
        var log = new LinkLog(box.Dir.Combine("link"), 2048);
        for (int i = 0; i < 100; i++)
            log.Write("kde", "line " + i.ToString("D3") + " " + new string('x', 40));
        Assert.True(File.Exists(log.OldFilePath));
        Assert.True(new FileInfo(log.FilePath).Length <= 2048);
        Assert.True(new FileInfo(log.OldFilePath).Length <= 2048);
        Assert.Contains("line 099", Read(log.FilePath));
        Assert.DoesNotContain("line 000", Read(log.FilePath));
    }

    [Fact]
    public void LogResumesItsLengthAfterARestartAndSurvivesParallelWriters()
    {
        using var box = new LinkSandbox();
        string dir = box.Dir.Combine("link");
        new LinkLog(dir).Write("kde", "first");
        var log = new LinkLog(dir);
        Parallel.For(0, 200, i => log.Write("kde", "p" + i));
        string[] lines = Read(log.FilePath).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(201, lines.Length);
        Assert.All(lines, l => Assert.Contains("[kde]", l));
    }

    [Fact]
    public void LogNeverThrowsAndClipsHostileFields()
    {
        using var box = new LinkSandbox();
        string blocked = box.Dir.Combine("not-a-dir");
        File.WriteAllText(blocked, "x");
        new LinkLog(Path.Combine(blocked, "sub")).Write("kde", "unwritable folder");
        string clipped = LinkLog.Clip("a\r\nb\u0007" + new string('z', 500), 20);
        Assert.DoesNotContain('\n', clipped);
        Assert.DoesNotContain('\r', clipped);
        Assert.True(clipped.Length <= 21);
    }

    // ---- état réseau ----

    static LinkService Service(LinkSandbox box, Func<LinkLog, LinkNetworkState> probe) => new(new LinkOptions
    {
        DataDir = box.Dir.Path, WatchNetwork = false, Inbox = () => box.Dir.Combine("inbox"), NetworkProbe = probe,
        LocalSend = new PanneauxGlass.Link.LocalSend.LocalSendOptions { Port = 0, Discovery = false }
    }, a => a(), () => { }, (_, _) => { });

    [Fact]
    public void SnapshotCarriesANetworkObjectEvenWhileDisabled()
    {
        using var box = new LinkSandbox();
        using var service = Service(box, _ => new LinkNetworkState(true, false));
        var net = service.Snapshot()["network"]!.AsObject();
        Assert.False(net["publicProfile"]!.GetValue<bool>());
        Assert.Null(net["firewallRule"]);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task EnablingLinkPublishesTheProbedNetworkState(bool publicProfile, bool rule)
    {
        using var box = new LinkSandbox();
        using var service = Service(box, _ => new LinkNetworkState(publicProfile, rule));
        service.SetEnabled(true);
        await LinkSandbox.WaitUntil(() => service.Snapshot()["network"]!["firewallRule"] != null);
        var net = service.Snapshot()["network"]!.AsObject();
        Assert.Equal(publicProfile, net["publicProfile"]!.GetValue<bool>());
        Assert.Equal(rule, net["firewallRule"]!.GetValue<bool>());
        string log = Read(Path.Combine(box.Dir.Path, "link", "link.log"));
        Assert.Contains("Link running", log);
        service.SetEnabled(false);
        Assert.Null(service.Snapshot()["network"]!["firewallRule"]);
    }

    [Fact]
    public async Task UnknownFirewallStateStaysNull()
    {
        using var box = new LinkSandbox();
        using var service = Service(box, _ => new LinkNetworkState(true, null));
        service.SetEnabled(true);
        await LinkSandbox.WaitUntil(() => service.Snapshot()["network"]!["publicProfile"]!.GetValue<bool>());
        Assert.Null(service.Snapshot()["network"]!["firewallRule"]);
    }

    [Theory]
    [InlineData("1716", true)]
    [InlineData("1714-1764", true)]
    [InlineData("80,1716,443", true)]
    [InlineData("*", true)]
    [InlineData("1717-1764", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void RulePortsAreMatchedByNumberRangeAndWildcard(string? ports, bool expected)
        => Assert.Equal(expected, LinkNetwork.CoversPort(ports, 1716));

    [Fact]
    public void TheRealProbeIsReadOnlyAndNeverThrows()
    {
        using var box = new LinkSandbox();
        var state = LinkNetwork.Probe(new LinkLog(box.Dir.Combine("link")), exePath: @"C:\definitely\not\here\Winlestia.exe");
        Assert.Contains("publicProfile=" + (state.PublicProfile ? "True" : "False"), Read(Path.Combine(box.Dir.Path, "link", "link.log")));
        Assert.Contains("[network]", Read(Path.Combine(box.Dir.Path, "link", "link.log")));
    }
}
