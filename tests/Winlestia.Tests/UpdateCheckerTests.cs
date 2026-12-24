using System;
using PanneauxGlass;
using Xunit;

namespace Winlestia.Tests;

public class UpdateCheckerTests
{
    const string Json = """
        {"tag_name":"v1.0.5","draft":false,"prerelease":false,"assets":[
          {"name":"notes.txt",
              "browser_download_url":"https://github.com/lilidoxdev/winlestia/releases/download/v1.0.5/notes.txt","size":10},
          {"name":"WinlestiaSetup.exe",
              "browser_download_url":"https://github.com/lilidoxdev/winlestia/releases/download/v1.0.5/WinlestiaSetup.exe","size":1000},
          {"name":"Winlestia-Setup-1.0.5.exe",
          "browser_download_url":"https://github.com/lilidoxdev/winlestia/releases/download/v1.0.5/Winlestia-Setup-1.0.5.exe","size":2000}]}
        """;

    [Theory]
    [InlineData("v1.0.5", "1.0.4", 1)]
    [InlineData("1.0.4", "1.0.4", 0)]
    [InlineData("v1.0.3", "1.0.4", -1)]
    [InlineData("1.0.10", "1.0.9", 1)]
    [InlineData("1.1", "1.1.0", 0)]
    [InlineData("1.0.5-beta.1", "1.0.5", -1)]
    [InlineData("1.0.5", "1.0.5-rc.1", 1)]
    [InlineData("1.0.5-beta.2", "1.0.5-beta.10", -1)]
    [InlineData("1.0.5+abc", "1.0.5", 0)]
    public void ComparesVersions(string a, string b, int expected)
        => Assert.Equal(expected, Math.Sign(UpdateChecker.Compare(a, b)!.Value));

    [Theory]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData("1.x")]
    public void UnreadableVersionsDoNotCompare(string tag)
        => Assert.Null(UpdateChecker.Compare(tag, "1.0.4"));

    [Fact]
    public void ParsesReleaseAndPicksVersionedInstaller()
    {
        var release = UpdateChecker.ParseRelease(Json)!;
        Assert.Equal("v1.0.5", release.Tag);
        Assert.Equal(3, release.Assets.Count);
        Assert.Equal("Winlestia-Setup-1.0.5.exe", UpdateChecker.PickInstaller(release)!.Name);
    }

    [Fact]
    public void FallsBackToPlainSetupName()
    {
        var release = new UpdateRelease("v1.0.5", false, false, new[]
        {
            new UpdateAsset("WinlestiaSetup.exe", "https://github.com/lilidoxdev/winlestia/releases/download/v1.0.5/WinlestiaSetup.exe", 5),
            new UpdateAsset("other.exe", "https://github.com/lilidoxdev/winlestia/other.exe", 5)
        });
        Assert.Equal("WinlestiaSetup.exe", UpdateChecker.PickInstaller(release)!.Name);
    }

    [Fact]
    public void RejectsDisallowedHostsAndSchemes()
    {
        var release = new UpdateRelease("v1.0.5", false, false, new[]
        {
            new UpdateAsset("Winlestia-Setup-1.0.5.exe", "https://evil.example.com/Winlestia-Setup-1.0.5.exe", 5),
            new UpdateAsset("WinlestiaSetup.exe", "http://github.com/lilidoxdev/winlestia/releases/download/v1/WinlestiaSetup.exe", 5),
            new UpdateAsset("WinlestiaSetup2.exe", "https://github.com.evil.com/WinlestiaSetup2.exe", 5)
        });
        Assert.Null(UpdateChecker.PickInstaller(release));
        Assert.False(UpdateChecker.HostAllowed(new Uri("https://notgithub.com/x")));
        Assert.False(UpdateChecker.HostAllowed(new Uri("https://githubusercontent.com.evil.io/x")));
        Assert.False(UpdateChecker.HostAllowed(new Uri("https://github.com/x")));
        Assert.False(UpdateChecker.HostAllowed(new Uri("http://objects.githubusercontent.com/x")));
        Assert.False(UpdateChecker.HostAllowed(new Uri("https://other.githubusercontent.com/x")));
        Assert.True(UpdateChecker.HostAllowed(new Uri("https://release-assets.githubusercontent.com/x")));
        Assert.True(UpdateChecker.HostAllowed(new Uri("https://objects.githubusercontent.com/x")));
    }

    [Theory]
    [InlineData("https://github.com/lilidoxdev/winlestia/releases/download/v1/a.exe", true)]
    [InlineData("https://github.com/other/winlestia/releases/download/v1/a.exe", false)]
    [InlineData("https://github.com/lilidoxdev/winlestia/archive/a.exe", false)]
    [InlineData("https://github.com/lilidoxdev/winlestia/releases/download/../../x", false)]
    [InlineData("http://github.com/lilidoxdev/winlestia/releases/download/v1/a.exe", false)]
    [InlineData("https://objects.githubusercontent.com/lilidoxdev/winlestia/releases/download/v1/a.exe", false)]
    [InlineData("https://github.com:444/lilidoxdev/winlestia/releases/download/v1/a.exe", false)]
    public void AssetUrlNeedsGithubHostAndRepoPath(string url, bool expected)
        => Assert.Equal(expected, UpdateChecker.AssetUrlAllowed(new Uri(url)));

    [Fact]
    public void ParsesSha256DigestOnly()
    {
        string hex = new string('A', 64);
        Assert.Equal(new string('a', 64), UpdateChecker.ParseDigest("sha256:" + hex));
        Assert.Equal("", UpdateChecker.ParseDigest("sha1:" + hex));
        Assert.Equal("", UpdateChecker.ParseDigest("sha256:zz"));
        Assert.Equal("", UpdateChecker.ParseDigest(null));
    }

    [Fact]
    public void UnsignedReleasesAreNotDownloadedAndASignedInstallerFits()
    {
        // À inverser avec la première version signée (UpdateChecker.ReleasesSigned).
        Assert.False(UpdateChecker.ReleasesSigned);
        Assert.Equal("https://github.com/lilidoxdev/winlestia/releases/latest", UpdateChecker.ReleasesPage);
        Assert.True(UpdateChecker.MaxDownload > 450L * 1024 * 1024);
        Assert.True(UpdateChecker.DownloadTimeout >= TimeSpan.FromMinutes(30));
    }

    [Fact]
    public void RejectsOversizedInstaller()
    {
        var release = new UpdateRelease("v1.0.5", false, false, new[]
        {
            new UpdateAsset("WinlestiaSetup.exe", "https://github.com/lilidoxdev/winlestia/releases/download/v1.0.5/WinlestiaSetup.exe",
                UpdateChecker.MaxDownload + 1)
        });
        Assert.Null(UpdateChecker.PickInstaller(release));
    }

    [Fact]
    public void EvaluateGivesAvailableUpToDateOrError()
    {
        var available = UpdateChecker.Evaluate(Json, "1.0.4");
        Assert.Equal("available", available.Status);
        Assert.Equal("1.0.5", available.Version);
        Assert.EndsWith("Winlestia-Setup-1.0.5.exe", available.Url);
        Assert.Equal("upToDate", UpdateChecker.Evaluate(Json, "1.0.5").Status);
        Assert.Equal("upToDate", UpdateChecker.Evaluate(Json, "1.1.0").Status);
        Assert.Equal("upToDate", UpdateChecker.Evaluate(Json.Replace("\"prerelease\":false", "\"prerelease\":true"), "1.0.4").Status);
        Assert.Equal("error", UpdateChecker.Evaluate("not json", "1.0.4").Status);
        Assert.Equal("error", UpdateChecker.Evaluate("{\"tag_name\":\"v1.0.5\",\"assets\":[]}", "1.0.4").Status);
        Assert.Equal("error", UpdateChecker.Evaluate(Json, "").Status);
    }

    [Fact]
    public void LocalFileNameMustBeAnInstallerName()
    {
        Assert.True(UpdateChecker.SafeFileName("Winlestia-Setup-1.0.5.exe"));
        Assert.True(UpdateChecker.SafeFileName("WinlestiaSetup.exe"));
        Assert.False(UpdateChecker.SafeFileName("..\\Winlestia-Setup-1.0.5.exe"));
        Assert.False(UpdateChecker.SafeFileName("evil.exe"));
    }
}
