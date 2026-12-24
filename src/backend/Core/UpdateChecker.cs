// language: C# 12, file: UpdateChecker.cs, target: Windows 11 / .NET 8, fonctions pures : lecture de releases/latest de GitHub, comparaison
// de versions, choix de l'installateur
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PanneauxGlass;

internal sealed record UpdateAsset(string Name, string Url, long Size, string Digest = "");

internal sealed record UpdateRelease(string Tag, bool Draft, bool Prerelease, IReadOnlyList<UpdateAsset> Assets);

// status : upToDate, available ou error. Url et Name ne sont renseignés que pour « available ».
internal sealed record UpdateResult(string Status, string Version, string Url, string Name, long Size, string Digest = "");

internal static class UpdateChecker
{
    internal const string LatestUrl = "https://api.github.com/repos/lilidoxdev/winlestia/releases/latest";
    internal const long MaxDownload = 600L * 1024 * 1024;
    // Délai global du téléchargement et de sa vérification : 450 Mo passent à partir d'environ 2 Mbit/s.
    internal static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(30);
    // Passer à true quand les versions publiées sont signées. Tant que c'est false, rien n'est téléchargé (un installateur
    // non signé serait refusé après coup) : le bouton ouvre la page officielle des versions. La vérification Authenticode reste.
    internal static readonly bool ReleasesSigned = false;

    static readonly Regex Setup = new(@"^Winlestia-Setup-[0-9][0-9A-Za-z.+\-]*\.exe$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex Plain = new(@"^WinlestiaSetup[A-Za-z0-9._\-]*\.exe$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal const string ReleasesPage = "https://github.com/lilidoxdev/winlestia/releases/latest";
    const string AssetPrefix = "/lilidoxdev/winlestia/releases/download/";

    // Lien d'un asset de release : https, hôte github.com exactement, chemin du dépôt Winlestia.
    internal static bool AssetUrlAllowed(Uri uri)
        => uri.Scheme == Uri.UriSchemeHttps && uri.IdnHost.ToLowerInvariant() == "github.com" && uri.IsDefaultPort
            && uri.AbsolutePath.StartsWith(AssetPrefix, StringComparison.OrdinalIgnoreCase);

    // Adresse de l'API de releases : https, api.github.com exactement.
    internal static bool ApiUrlAllowed(Uri uri)
        => uri.Scheme == Uri.UriSchemeHttps && uri.IdnHost.ToLowerInvariant() == "api.github.com" && uri.IsDefaultPort;

    // Redirections : https seulement, et seulement les hôtes de stockage des assets GitHub.
    internal static bool HostAllowed(Uri uri)
        => uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort
            && uri.IdnHost.ToLowerInvariant() is "objects.githubusercontent.com" or "release-assets.githubusercontent.com";

    // « sha256:abcd... » -> hex minuscule de 64 caractères ; chaîne vide si absent ou illisible.
    internal static string ParseDigest(string? digest)
    {
        if (digest == null || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            return "";
        string hex = digest[7..].Trim().ToLowerInvariant();
        return hex.Length == 64 && hex.All(Uri.IsHexDigit) ? hex : "";
    }

    // « v1.2.3-beta.1+build » -> numéros (1,2,3) et identifiants de pré-version. Faux si le texte n'est pas une version.
    internal static bool TryParse(string? text, out int[] numbers, out string[] pre)
    {
        numbers = Array.Empty<int>();
        pre = Array.Empty<string>();
        if (string.IsNullOrWhiteSpace(text))
            return false;
        string s = text.Trim();
        if (s.Length > 0 && (s[0] == 'v' || s[0] == 'V'))
            s = s[1..];
        int plus = s.IndexOf('+');
        if (plus >= 0)
            s = s[..plus];
        string core = s;
        int dash = s.IndexOf('-');
        if (dash >= 0)
        {
            core = s[..dash];
            pre = s[(dash + 1)..].Split('.', StringSplitOptions.RemoveEmptyEntries);
        }
        var parts = core.Split('.');
        if (parts.Length is < 1 or > 4)
            return false;
        var list = new List<int>();
        foreach (var part in parts)
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int n))
                return false;
            list.Add(n);
        }
        numbers = list.ToArray();
        return true;
    }

    // < 0 : a plus ancienne que b ; 0 : égales ; > 0 : a plus récente. Une pré-version est plus ancienne que sa version finale.
    // Null si l'une des deux n'est pas une version lisible.
    internal static int? Compare(string? a, string? b)
    {
        if (!TryParse(a, out var na, out var pa) || !TryParse(b, out var nb, out var pb))
            return null;
        for (int i = 0; i < Math.Max(na.Length, nb.Length); i++)
        {
            int x = i < na.Length ? na[i] : 0, y = i < nb.Length ? nb[i] : 0;
            if (x != y)
                return x < y ? -1 : 1;
        }
        if (pa.Length == 0 || pb.Length == 0)
            return pa.Length == pb.Length ? 0 : pa.Length == 0 ? 1 : -1;
        for (int i = 0; i < Math.Min(pa.Length, pb.Length); i++)
        {
            bool xn = int.TryParse(pa[i], NumberStyles.None, CultureInfo.InvariantCulture, out int x);
            bool yn = int.TryParse(pb[i], NumberStyles.None, CultureInfo.InvariantCulture, out int y);
            int c = xn && yn ? x.CompareTo(y) : xn ? -1 : yn ? 1 : string.CompareOrdinal(pa[i], pb[i]);
            if (c != 0)
                return c < 0 ? -1 : 1;
        }
        return pa.Length.CompareTo(pb.Length) switch
        {
            < 0 => -1,
            > 0 => 1,
            _ => 0
        };
    }

    internal static bool IsNewer(string? tag, string? current) => Compare(tag, current) is > 0;

    // Réponse JSON de releases/latest. Null si le texte n'est pas une release exploitable.
    internal static UpdateRelease? ParseRelease(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("tag_name", out var tag)
                || tag.ValueKind != JsonValueKind.String)
                return null;
            var assets = new List<UpdateAsset>();
            if (root.TryGetProperty("assets", out var array) && array.ValueKind == JsonValueKind.Array)
                foreach (var item in array.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object
                        || !item.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String
                        || !item.TryGetProperty("browser_download_url", out var url) || url.ValueKind != JsonValueKind.String)
                        continue;
                    long size = item.TryGetProperty("size", out var s) && s.ValueKind == JsonValueKind.Number
                        && s.TryGetInt64(out long n) ? n : 0;
                    string digest = item.TryGetProperty("digest", out var d)
                        && d.ValueKind == JsonValueKind.String ? ParseDigest(d.GetString()) : "";
                    assets.Add(new UpdateAsset(name.GetString()!, url.GetString()!, size, digest));
                }
            return new UpdateRelease(tag.GetString()!, Flag(root, "draft"), Flag(root, "prerelease"), assets);
        }
        catch (JsonException) { return null; }
    }

    static bool Flag(JsonElement root, string name)
        => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    // Installateur .exe : Winlestia-Setup-x.y.z.exe (celui de la version de la release en premier), sinon WinlestiaSetup*.exe.
    // Les liens hors github.com/lilidoxdev/winlestia en https, trop gros ou à nom douteux sont écartés.
    internal static UpdateAsset? PickInstaller(UpdateRelease release)
    {
        var usable = release.Assets.Where(a => Uri.TryCreate(a.Url, UriKind.Absolute, out var u) && AssetUrlAllowed(u)
            && (a.Size <= 0 || a.Size <= MaxDownload)).ToList();
        string version = release.Tag.TrimStart('v', 'V');
        return usable.FirstOrDefault(a => string.Equals(a.Name, "Winlestia-Setup-" + version + ".exe", StringComparison.OrdinalIgnoreCase))
            ?? usable.FirstOrDefault(a => Setup.IsMatch(a.Name))
            ?? usable.FirstOrDefault(a => Plain.IsMatch(a.Name));
    }

    // Verdict pour la version courante. Brouillons et pré-versions de la release sont ignorés (« à jour »).
    internal static UpdateResult Evaluate(string? json, string? current)
    {
        var release = ParseRelease(json);
        if (release == null || Compare(release.Tag, current) is null)
            return new UpdateResult("error", "", "", "", 0);
        string version = release.Tag.Trim().TrimStart('v', 'V');
        if (release.Draft || release.Prerelease || !IsNewer(release.Tag, current))
            return new UpdateResult("upToDate", version, "", "", 0);
        var asset = PickInstaller(release);
        return asset == null
            ? new UpdateResult("error", version, "", "", 0)
            : new UpdateResult("available", version, asset.Url, asset.Name, asset.Size, asset.Digest);
    }

    // Nom de fichier local sûr pour l'installateur téléchargé (jamais un chemin).
    internal static bool SafeFileName(string name)
        => name == System.IO.Path.GetFileName(name) && (Setup.IsMatch(name) || Plain.IsMatch(name));
}
