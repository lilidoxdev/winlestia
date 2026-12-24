// Syntaxe de recherche française et anglaise (logique pure, tolérante : ce qui n'est pas compris reste du texte).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace WinlestiaFiles;

internal sealed record SearchTerm(string Text, bool Negated = false, bool Phrase = false, bool Content = false)
{
    internal bool Wildcard => !Phrase && !Content && (Text.Contains('*') || Text.Contains('?'));
}

// Extensions vide = dossiers (type:dossier).
internal sealed record ExtensionFilter(IReadOnlyList<string> Extensions, bool Folders, bool Negated);
internal sealed record SizeFilter(long Min, long Max, bool Negated);
// [From, To[ en heure locale.
internal sealed record DateFilter(DateTime From, DateTime To, bool Negated);
internal sealed record SearchChip(string Label, string Token);

internal sealed class SearchQuery
{
    internal List<SearchTerm> Terms { get; } = new();
    internal List<ExtensionFilter> Kinds { get; } = new();
    internal List<SizeFilter> Sizes { get; } = new();
    internal List<DateFilter> Dates { get; } = new();
    // Filtres reconnus, dans l'ordre de saisie : puces affichables, retirables avec Without.
    internal List<SearchChip> Chips { get; } = new();
    internal bool IsEmpty => Terms.Count == 0 && Kinds.Count == 0 && Sizes.Count == 0 && Dates.Count == 0;
    internal bool NeedsContent => Terms.Any(t => t.Content);

    static readonly Dictionary<string, string> KindExtensions = new()
    {
        ["image"] = "jpg jpeg png gif bmp webp tif tiff heic avif svg ico raw cr2 nef arw dng",
        ["video"] = "mp4 mkv avi mov wmv webm m4v mpg mpeg flv",
        ["audio"] = "mp3 wav flac m4a aac ogg opus wma aiff",
        ["document"] = "pdf doc docx odt rtf txt md xls xlsx ods csv ppt pptx odp",
        ["archive"] = "zip 7z rar tar gz bz2 xz iso",
        ["app"] = "exe msi bat cmd ps1 lnk appx msix",
    };

    static readonly Dictionary<string, string> KindWords = new()
    {
        ["image"] = "image",
        ["images"] = "image",
        ["photo"] = "image",
        ["photos"] = "image",
        ["picture"] = "image",
        ["video"] = "video",
        ["videos"] = "video",
        ["film"] = "video",
        ["audio"] = "audio",
        ["musique"] = "audio",
        ["music"] = "audio",
        ["son"] = "audio",
        ["document"] = "document",
        ["documents"] = "document",
        ["doc"] = "document",
        ["archive"] = "archive",
        ["archives"] = "archive",
        ["app"] = "app",
        ["application"] = "app",
        ["programme"] = "app",
        ["program"] = "app",
        ["dossier"] = "folder",
        ["dossiers"] = "folder",
        ["folder"] = "folder",
        ["repertoire"] = "folder",
    };

    internal static IReadOnlyList<SearchChip> Suggestions => new SearchChip[]
    {
        new(Words.Of("Images", "Images", "Imágenes", "Изображения"), "type:image"),
        new(Words.Of("Videos", "Vidéos", "Vídeos", "Видео"), "type:video"),
        new(Words.Of("Music", "Musique", "Música", "Музыка"), "type:audio"),
        new(Words.Of("Documents", "Documents", "Documentos", "Документы"), "type:document"),
        new(Words.Of("Folders", "Dossiers", "Carpetas", "Папки"), "type:folder"),
        new("PDF", "ext:pdf"),
        new(Words.Of("Today", "Aujourd’hui", "Hoy", "Сегодня"), "date:today"),
        new(Words.Of("This week", "Cette semaine", "Esta semana", "Эта неделя"), "date:week"),
        new(Words.Of("This month", "Ce mois-ci", "Este mes", "Этот месяц"), "date:month"),
        new(Words.Of("Over 10 MB", "Plus de 10 Mo", "Más de 10 MB", "Больше 10 МБ"), "size:>10mb"),
        new(Words.Of("Over 1 GB", "Plus de 1 Go", "Más de 1 GB", "Больше 1 ГБ"), "size:>1gb"),
    };

    // Minuscules sans accents, pour reconnaître les mots-clés.
    static string Fold(string s) => new(s.Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).Select(char.ToLowerInvariant).ToArray());

    // Jetons séparés par des espaces ; les guillemets protègent les espaces (guillemet non fermé toléré).
    static IEnumerable<string> Tokens(string text)
    {
        var current = new StringBuilder();
        bool quoted = false;
        foreach (char c in text)
        {
            if (c is '"' or '“' or '”')
            {
                quoted = !quoted;
                current.Append('"');
            }
            else if (!quoted && (char.IsWhiteSpace(c) || char.IsControl(c)))
            {
                if (current.Length > 0)
                    yield return current.ToString();
                current.Clear();
            }
            else
                current.Append(c);
        }
        if (current.Length > 0)
            yield return current.ToString();
    }

    internal static string Without(string text, string token)
    {
        var tokens = Tokens(text).ToList();
        tokens.Remove(token);
        return string.Join(" ", tokens);
    }

    internal static SearchQuery Parse(string text, DateTime now, DayOfWeek firstDay = DayOfWeek.Monday)
    {
        var q = new SearchQuery();
        foreach (var token in Tokens(text ?? ""))
        {
            bool negated = token.Length > 1 && token[0] == '-';
            string body = negated ? token[1..] : token;
            int colon = body.StartsWith('"') ? -1 : body.IndexOf(':');
            if (colon > 0)
            {
                string key = Fold(body[..colon]), value = body[(colon + 1)..].Trim('"');
                bool known = key is "type" or "kind" or "ext" or "taille" or "size" or "date" or "modifie" or "modified"
                    or "contenu" or "content" or "nom" or "name";
                if (known && value.Length == 0)
                    continue;                                   // saisie en cours ("type:")
                if (known && q.Filter(key, value, negated, now, firstDay))
                {
                    q.Chips.Add(new SearchChip(token, token));
                    continue;
                }
            }
            bool phrase = body.StartsWith('"');
            string word = body.Replace("\"", "");
            if (word.Length > 0 && !(word.All(c => c == '*')))
                q.Terms.Add(new SearchTerm(word, negated, phrase));
        }
        return q;
    }

    bool Filter(string key, string value, bool negated, DateTime now, DayOfWeek firstDay)
    {
        switch (key)
        {
            case "nom" or "name":
                Terms.Add(new SearchTerm(value, negated));
                return true;
            case "contenu" or "content":
                Terms.Add(new SearchTerm(value, negated, Content: true));
                return true;
            case "ext":
                var list = value.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(e => e.Trim().TrimStart('*').TrimStart('.').ToLowerInvariant()).Where(e => e.Length > 0).ToList();
                if (list.Count == 0)
                    return false;
                Kinds.Add(new ExtensionFilter(list, false, negated));
                return true;
            case "type" or "kind":
                if (!KindWords.TryGetValue(Fold(value), out var kind))
                    return false;
                Kinds.Add(kind == "folder" ? new ExtensionFilter(Array.Empty<string>(), true, negated)
                    : new ExtensionFilter(KindExtensions[kind].Split(' '), false, negated));
                return true;
            case "taille" or "size":
                if (!TrySize(Fold(value), out long min, out long max))
                    return false;
                Sizes.Add(new SizeFilter(min, max, negated));
                return true;
            default:
                if (!TryDate(Fold(value), now.Date, firstDay, out var from, out var to))
                    return false;
                Dates.Add(new DateFilter(from, to, negated));
                return true;
        }
    }

    static bool TryBytes(string s, out long bytes)
    {
        bytes = 0;
        int i = 0;
        while (i < s.Length && (char.IsAsciiDigit(s[i]) || s[i] is '.' or ','))
            i++;
        if (!double.TryParse(s[..i].Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n))
            return false;
        int power = s[i..].Trim() switch
        {
            "" or "o" or "b" => 0,
            "k" or "ko" or "kb" => 1,
            "m" or "mo" or "mb" => 2,
            "g" or "go" or "gb" => 3,
            "t" or "to" or "tb" => 4,
            _ => -1
        };
        if (power < 0)
            return false;
        bytes = (long)Math.Min(n * Math.Pow(1024, power), long.MaxValue / 2);
        return true;
    }

    static bool TrySize(string v, out long min, out long max)
    {
        min = 0;
        max = long.MaxValue;
        int range = v.IndexOf("..", StringComparison.Ordinal);
        if (range > 0)
            return TryBytes(v[..range], out min) && TryBytes(v[(range + 2)..], out max) && min <= max;
        string op = v.StartsWith(">=") || v.StartsWith("<=") ? v[..2] : v.StartsWith('>') || v.StartsWith('<') ? v[..1] : "";
        if (!TryBytes(v[op.Length..], out var n))
            return false;
        switch (op)
        {
            case ">":
                min = n + 1;
                break;
            case "<":
                max = n - 1;
                break;
            case "<=":
                max = n;
                break;
            default:
                min = n;
                break;              // sans opérateur : « au moins »
        }
        return true;
    }

    static bool TryDate(string v, DateTime today, DayOfWeek firstDay, out DateTime from, out DateTime to)
    {
        from = DateTime.MinValue;
        to = DateTime.MaxValue;
        int range = v.IndexOf("..", StringComparison.Ordinal);
        if (range > 0)
        {
            if (!TryPeriod(v[..range], today, firstDay, out from, out _) || !TryPeriod(v[(range + 2)..], today, firstDay, out _, out to))
                return false;
            return from < to;
        }
        string op = v.StartsWith(">=") || v.StartsWith("<=") ? v[..2] : v.StartsWith('>') || v.StartsWith('<') ? v[..1] : "";
        if (!TryPeriod(v[op.Length..], today, firstDay, out var a, out var b))
            return false;
        (from, to) = op switch
        {
            ">" => (b, DateTime.MaxValue),
            ">=" => (a, DateTime.MaxValue),
            "<" => (DateTime.MinValue, a),
            "<=" => (DateTime.MinValue, b),
            _ => (a, b)
        };
        return true;
    }

    static bool TryPeriod(string v, DateTime today, DayOfWeek firstDay, out DateTime from, out DateTime to)
    {
        var week = today.AddDays(-(((int)today.DayOfWeek - (int)firstDay + 7) % 7));
        var month = new DateTime(today.Year, today.Month, 1);
        var year = new DateTime(today.Year, 1, 1);
        (from, to) = v.Replace("-", "").Replace("_", "").Replace("'", "").Replace("’", "") switch
        {
            "aujourdhui" or "today" => (today, today.AddDays(1)),
            "hier" or "yesterday" => (today.AddDays(-1), today),
            "semaine" or "week" => (week, week.AddDays(7)),
            "semainederniere" or "lastweek" => (week.AddDays(-7), week),
            "mois" or "month" => (month, month.AddMonths(1)),
            "moisdernier" or "lastmonth" => (month.AddMonths(-1), month),
            "annee" or "year" => (year, year.AddYears(1)),
            "anneederniere" or "lastyear" => (year.AddYears(-1), year),
            _ => (default(DateTime), default(DateTime))
        };
        if (to != default)
            return true;
        var inv = CultureInfo.InvariantCulture;
        foreach (var (format, step) in new (string, int)[] { ("yyyy-MM-dd", 0), ("dd/MM/yyyy", 0), ("yyyy-MM", 1), ("yyyy", 2) })
            if (DateTime.TryParseExact(v, format, inv, DateTimeStyles.None, out var d) && d.Year is > 1600 and < 9999)
            {
                (from, to) = (d, step == 0 ? d.AddDays(1) : step == 1 ? d.AddMonths(1) : d.AddYears(1));
                return true;
            }
        return false;
    }

    static readonly CompareInfo Compare = CultureInfo.CurrentCulture.CompareInfo;
    const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreWidth;

    // Motif * et ? sur le nom entier, sans expression régulière (temps borné).
    internal static bool Glob(string pattern, string name)
    {
        int p = 0, n = 0, star = -1, mark = 0;
        while (n < name.Length)
        {
            if (p < pattern.Length && pattern[p] == '*')
            {
                star = p++;
                mark = n;
            }
            else if (p < pattern.Length && (pattern[p] == '?' || char.ToUpperInvariant(pattern[p]) == char.ToUpperInvariant(name[n])))
            {
                p++;
                n++;
            }
            else if (star >= 0)
            {
                p = star + 1;
                n = ++mark;
            }
            else
                return false;
        }
        while (p < pattern.Length && pattern[p] == '*')
            p++;
        return p == pattern.Length;
    }

    // Les termes « contenu: » sont ignorés ici : seul l'index sait les évaluer.
    internal bool Matches(string name, bool isDir, long size, DateTime modified)
    {
        foreach (var t in Terms)
        {
            if (t.Content)
                continue;
            bool hit = t.Wildcard ? Glob(t.Text, name) : Compare.IndexOf(name, t.Text, Loose) >= 0;
            if (hit == t.Negated)
                return false;
        }
        string ext = isDir ? "" : Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
        // Plusieurs filtres de type positifs : l'un OU l'autre ; les exclusions s'appliquent toutes.
        bool any = false, one = false;
        foreach (var k in Kinds)
        {
            bool hit = k.Folders ? isDir : !isDir && k.Extensions.Contains(ext);
            if (k.Negated)
            {
                if (hit)
                    return false;
            }
            else
            {
                any = true;
                one |= hit;
            }
        }
        if (any && !one)
            return false;
        foreach (var s in Sizes)
            if (isDir || (size >= s.Min && size <= s.Max) == s.Negated)
                return false;
        foreach (var d in Dates)
            if ((modified >= d.From && modified < d.To) == d.Negated)
                return false;
        return true;
    }
}
