// Regroupement des éléments (logique pure) : clés, rang des groupes, ordre stable (le tri courant est conservé dans chaque groupe).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace WinlestiaFiles;

internal enum GroupBy
{
    None, Name, Modified, Type, Size
}

internal sealed record GroupSpec(GroupBy By, bool Ascending)
{
    internal static readonly GroupSpec None = new(GroupBy.None, true);
    // Ordre proposé quand on choisit un critère : A→Z, sauf date et taille (récent / gros d'abord).
    internal static GroupSpec For(GroupBy by) => new(by, by is not (GroupBy.Modified or GroupBy.Size));
}

// Textes propres aux fonctions ajoutées (mêmes quatre langues que L).
internal static class Words
{
    internal static string Of(string en, string fr, string es, string ru) => L.Lang switch { "fr" => fr, "es" => es, "ru" => ru, _ => en };
}

// Une instance par groupe et par vue : Expanded survit au recyclage des conteneurs et aux réécritures de la liste.
internal sealed class GroupKey
{
    internal GroupKey(string key, long rank, string label)
    {
        Key = key;
        Rank = rank;
        Label = label;
    }
    public string Key
    {
        get;
    }
    internal long Rank
    {
        get;
    }
    public string Label
    {
        get;
    }
    public bool Expanded { get; set; } = true;
    public override bool Equals(object? obj) => obj is GroupKey other && other.Key == Key;
    public override int GetHashCode() => Key.GetHashCode();
    public override string ToString() => Label;
}

internal static class Grouping
{
    internal static GroupKey KeyOf(FileItem item, GroupBy by, DateTime now, DayOfWeek firstDay) => by switch
    {
        GroupBy.Name => ByName(item.Name),
        GroupBy.Modified => ByDate(item.Modified, now, firstDay),
        GroupBy.Type => new GroupKey("type:" + item.TypeLabel.ToUpperInvariant(), item.IsDir ? 0 : 1, item.TypeLabel),
        GroupBy.Size => BySize(item.IsDir, item.Size),
        _ => new GroupKey("", 0, "")
    };

    static GroupKey ByName(string name)
    {
        char c = name.Length == 0 ? '#' : name[0];
        c = char.ToUpperInvariant(c.ToString().Normalize(System.Text.NormalizationForm.FormD)[0]);
        if (char.IsDigit(c))
            return new GroupKey("name:0-9", 1, "0 – 9");
        if (!char.IsLetter(c))
            return new GroupKey("name:#", 0, "#");
        return new GroupKey("name:" + c, 2 + c, c.ToString());
    }

    // Rang : plus grand = plus récent.
    internal static GroupKey ByDate(DateTime date, DateTime now, DayOfWeek firstDay)
    {
        DateTime today = now.Date, day = date.Date;
        DateTime week = today.AddDays(-(((int)today.DayOfWeek - (int)firstDay + 7) % 7));
        DateTime month = new(today.Year, today.Month, 1);
        if (day > today)
            return new GroupKey("date:future", 9, Words.Of("Later", "Plus tard", "Más tarde", "Позже"));
        if (day == today)
            return new GroupKey("date:today", 8, Words.Of("Today", "Aujourd’hui", "Hoy", "Сегодня"));
        if (day == today.AddDays(-1))
            return new GroupKey("date:yesterday", 7, Words.Of("Yesterday", "Hier", "Ayer", "Вчера"));
        if (day >= week)
            return new GroupKey("date:week", 6, Words.Of("This week", "Cette semaine", "Esta semana", "На этой неделе"));
        if (day >= week.AddDays(-7))
            return new GroupKey("date:lastweek", 5, Words.Of("Last week", "Semaine dernière", "La semana pasada", "На прошлой неделе"));
        if (day >= month)
            return new GroupKey("date:month", 4, Words.Of("This month", "Ce mois-ci", "Este mes", "В этом месяце"));
        if (day >= month.AddMonths(-1))
            return new GroupKey("date:lastmonth", 3, Words.Of("Last month", "Le mois dernier", "El mes pasado", "В прошлом месяце"));
        if (day.Year == today.Year)
            return new GroupKey("date:year", 2,
                Words.Of("Earlier this year", "Plus tôt cette année", "A principios de año", "Ранее в этом году"));
        return new GroupKey("date:older", 1, Words.Of("Older", "Plus ancien", "Más antiguo", "Давно"));
    }

    internal static GroupKey BySize(bool isDir, long size)
    {
        const long K = 1024, M = K * 1024, G = M * 1024;
        if (isDir)
            return new GroupKey("size:folder", 0, Words.Of("Folders", "Dossiers", "Carpetas", "Папки"));
        if (size <= 0)
            return new GroupKey("size:empty", 1, Words.Of("Empty", "Vides", "Vacíos", "Пустые"));
        if (size <= 16 * K)
            return new GroupKey("size:tiny", 2, Words.Of("Tiny", "Minuscules", "Diminutos", "Крошечные"));
        if (size <= M)
            return new GroupKey("size:small", 3, Words.Of("Small", "Petits", "Pequeños", "Маленькие"));
        if (size <= 128 * M)
            return new GroupKey("size:medium", 4, Words.Of("Medium", "Moyens", "Medianos", "Средние"));
        if (size <= G)
            return new GroupKey("size:large", 5, Words.Of("Large", "Grands", "Grandes", "Большие"));
        if (size <= 4 * G)
            return new GroupKey("size:huge", 6, Words.Of("Huge", "Très grands", "Muy grandes", "Огромные"));
        return new GroupKey("size:giant", 7, Words.Of("Gigantic", "Gigantesques", "Gigantescos", "Гигантские"));
    }

    // Stable : OrderBy conserve l'ordre reçu (celui du tri) à l'intérieur d'un groupe. Le même `now` doit servir au convertisseur.
    internal static List<FileItem> Arrange(IEnumerable<FileItem> sorted, GroupSpec spec, DateTime now, DayOfWeek? firstDay = null)
    {
        if (spec.By == GroupBy.None)
            return sorted.ToList();
        var first = firstDay ?? L.Culture.DateTimeFormat.FirstDayOfWeek;
        var keyed = sorted.Select(i => (Item: i, Key: KeyOf(i, spec.By, now, first)));
        var text = StringComparer.Create(L.Culture, CompareOptions.IgnoreCase);
        var ordered = spec.Ascending
            ? keyed.OrderBy(k => k.Key.Rank).ThenBy(k => k.Key.Label, text)
            : keyed.OrderByDescending(k => k.Key.Rank).ThenByDescending(k => k.Key.Label, text);
        return ordered.Select(k => k.Item).ToList();
    }
}
