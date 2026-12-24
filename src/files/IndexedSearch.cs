// Recherche : index Windows (SystemIndex, OLE DB par ADODB, sans dépendance) quand le dossier est indexé, sinon parcours récursif.
// Toute valeur saisie est échappée ; résultats par lots, annulation, délai maximal, repli silencieux.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace WinlestiaFiles;

internal static class SearchSql
{
    static string Clean(string value) => new(value.Where(c => !char.IsControl(c)).ToArray());

    internal static string Literal(string value) => "'" + Clean(value).Replace("'", "''") + "'";

    // Texte -> motif LIKE : % _ [ saisis sont littéraux ; * et ? ne deviennent jokers que si demandé.
    internal static string Like(string value, bool wildcard)
    {
        var sb = new StringBuilder(wildcard ? "" : "%");
        foreach (char c in Clean(value))
            sb.Append(c switch
            {
                '%' => "[%]",
                '_' => "[_]",
                '[' => "[[]",
                '*' when wildcard => "%",
                '?' when wildcard => "_",
                _ => c.ToString()
            });
        if (!wildcard)
            sb.Append('%');
        return "'" + sb.ToString().Replace("'", "''") + "'";
    }

    // CONTAINS : expression entre guillemets (aucun opérateur interprété), guillemets saisis retirés.
    internal static string Phrase(string value) => "'\"" + Clean(value).Replace("\"", " ").Replace("'", "''") + "\"'";

    internal static string Build(SearchQuery q, string root, int max)
    {
        var where = new List<string> { "SCOPE=" + Literal("file:" + Path.TrimEndingDirectorySeparator(root).Replace('\\', '/') + "/") };
        foreach (var t in q.Terms)
        {
            string clause = t.Content ? "CONTAINS(System.Search.Contents, " + Phrase(t.Text) + ")"
                : "System.FileName LIKE " + Like(t.Text, t.Wildcard);
            where.Add(t.Negated ? "NOT " + clause : clause);
        }
        var positive = new List<string>();
        foreach (var k in q.Kinds)
        {
            string clause = k.Folders ? "System.ItemType = 'Directory'"
                : "(" + string.Join(" OR ", k.Extensions.Select(e => "System.FileExtension = " + Literal("." + e))) + ")";
            if (k.Negated)
                where.Add("NOT " + clause);
            else
                positive.Add(clause);
        }
        if (positive.Count > 0)
            where.Add("(" + string.Join(" OR ", positive) + ")");
        var inv = CultureInfo.InvariantCulture;
        foreach (var s in q.Sizes)
        {
            string clause = "(System.Size >= " + s.Min.ToString(inv) + (s.Max == long.MaxValue ? ""
                : " AND System.Size <= " + s.Max.ToString(inv)) + ")";
            where.Add(s.Negated ? "NOT " + clause : clause);
        }
        // L'index compare en UTC.
        string Utc(DateTime d) => "'" + d.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss", inv) + "'";
        foreach (var d in q.Dates)
        {
            var parts = new List<string>();
            if (d.From > DateTime.MinValue)
                parts.Add("System.DateModified >= " + Utc(d.From));
            if (d.To < DateTime.MaxValue)
                parts.Add("System.DateModified < " + Utc(d.To));
            if (parts.Count > 0)
                where.Add((d.Negated ? "NOT " : "") + "(" + string.Join(" AND ", parts) + ")");
        }
        return "SELECT TOP " + max.ToString(inv)
            + " System.ItemPathDisplay, System.ItemType, System.Size, System.DateModified, System.FileAttributes"
            + " FROM SystemIndex WHERE " + string.Join(" AND ", where);
    }
}

internal sealed record IndexRow(string Path, bool IsDir, long Size, DateTime Modified, FileAttributes Attributes);

internal static class IndexScope
{
    // Règle la plus longue qui préfixe le dossier : incluse ou exclue.
    internal static bool IsIncluded(IEnumerable<(string Url, bool Include)> rules, string folder)
    {
        string path = Path.TrimEndingDirectorySeparator(folder) + "\\";
        int best = -1;
        bool include = false;
        foreach (var (url, inc) in rules)
        {
            if (!url.StartsWith("file:///", StringComparison.OrdinalIgnoreCase))
                continue;
            string prefix = url[8..].Replace('/', '\\');
            if (prefix.Contains('*'))
                continue;
            if (prefix.Length > best && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                (best, include) = (prefix.Length, inc);
        }
        return include;
    }

    internal static bool Indexed(string folder)
    {
        try
        {
            using var key =
                Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows Search\CrawlScopeManager\Windows\SystemIndex\WorkingSetRules");
            if (key == null)
                return false;
            var rules = new List<(string, bool)>();
            foreach (var name in key.GetSubKeyNames())
            {
                using var rule = key.OpenSubKey(name);
                if (rule?.GetValue("URL") is string url)
                    rules.Add((url, rule.GetValue("Include") is int i && i != 0));
            }
            return IsIncluded(rules, folder);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return false; }
    }

    // Lecture en flux par ADODB (liaison tardive). Toute panne (service arrêté, fournisseur absent) remonte en exception.
    internal static IEnumerable<IndexRow> Query(string sql, int timeoutSeconds)
    {
        var type = Type.GetTypeFromProgID("ADODB.Connection") ?? throw new InvalidOperationException("ADODB");
        dynamic connection = Activator.CreateInstance(type)!;
        try
        {
            connection.ConnectionTimeout = timeoutSeconds;
            connection.CommandTimeout = timeoutSeconds;
            connection.Open("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';");
            dynamic records = connection.Execute(sql);
            while (!(bool)records.EOF)
            {
                dynamic fields = records.Fields;
                object? path = fields[0].Value, kind = fields[1].Value, size = fields[2].Value, date = fields[3].Value,
                    attr = fields[4].Value;
                if (path is string p)
                    yield return new IndexRow(p, kind as string == "Directory", size is null or DBNull ? 0 : Convert.ToInt64(size),
                        date is DateTime d ? System.DateTime.SpecifyKind(d, DateTimeKind.Utc).ToLocalTime() : default,
                        attr is null or DBNull ? 0 : (FileAttributes)Convert.ToInt32(attr));
                records.MoveNext();
            }
        }
        finally
        {
            try
            {
                connection.Close();
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException) { }
            Marshal.FinalReleaseComObject((object)connection);
        }
    }
}

// ContentIgnored : « contenu: » demandé mais index indisponible (aucun résultat renvoyé). TimedOut : liste partielle.
internal sealed record SearchOutcome(int Count, bool UsedIndex, bool TimedOut, bool Cancelled, bool ContentIgnored);

internal sealed class IndexedSearch
{
    internal Func<string, bool> Indexed = IndexScope.Indexed;
    internal Func<string, int, IEnumerable<IndexRow>> Query = IndexScope.Query;
    internal TimeSpan IndexTimeout = TimeSpan.FromSeconds(8), Timeout = TimeSpan.FromSeconds(120);
    internal int MaxResults = 5000;

    // `batch` est appelé sur un thread de travail : à reposter sur l'interface (en revérifiant le jeton).
    internal Task<SearchOutcome> RunAsync(string root, SearchQuery query, bool hidden, Action<List<FileItem>> batch,
        CancellationToken token) =>
        Task.Run(() => Run(root, query, hidden, batch, token));

    SearchOutcome Run(string root, SearchQuery query, bool hidden, Action<List<FileItem>> batch, CancellationToken token)
    {
        if (query.IsEmpty)
            return new SearchOutcome(0, false, false, false, false);
        var sink = new Sink(batch, token, MaxResults);
        var types = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Indexed(root) && FromIndex(root, query, hidden, sink, types, token) is { } done)
            return done;
        if (token.IsCancellationRequested)
            return new SearchOutcome(sink.Count, false, false, true, false);
        if (query.NeedsContent)
            return new SearchOutcome(0, false, false, false, true);
        return Walk(root, query, hidden, sink, types, token);
    }

    // null = échec avant tout résultat : repli sur le parcours. L'interrogation tourne à part : un fournisseur bloqué est abandonné.
    SearchOutcome? FromIndex(string root, SearchQuery query, bool hidden, Sink sink, Dictionary<string, string> types,
        CancellationToken token)
    {
        var rows = new System.Collections.Concurrent.BlockingCollection<IndexRow>();
        using var stop = new CancellationTokenSource();
        var stopped = stop.Token;
        string sql = SearchSql.Build(query, root, MaxResults);
        bool failed = false;
        var reader = new Thread(() =>
        {
            try
            {
                foreach (var row in Query(sql, Math.Max(1, (int)IndexTimeout.TotalSeconds)))
                {
                    if (stopped.IsCancellationRequested)
                        break;
                    rows.Add(row);
                }
            }
            catch (Exception) { failed = true; }          // service arrêté, syntaxe refusée... : repli silencieux
            finally { rows.CompleteAdding(); }
        })
        {
            IsBackground = true,
            Name = "index-search"
        };
        reader.Start();
        var watch = Stopwatch.StartNew();
        bool timedOut = false;
        try
        {
            while (!rows.IsCompleted)
            {
                if (watch.Elapsed > IndexTimeout)
                {
                    timedOut = true;
                    break;
                }
                if (!rows.TryTake(out var row, 50, token))
                {
                    sink.Tick();
                    continue;
                }
                if (HiddenRule.Off(row.Attributes, hidden))
                    continue;
                string name = Path.GetFileName(row.Path);
                // Revérification locale (même règles que le parcours) ; « contenu: » reste à la charge de l'index.
                if (!query.NeedsContent && !query.Matches(name, row.IsDir, row.Size, row.Modified))
                    continue;
                if (!types.TryGetValue(row.IsDir ? "\\" : Path.GetExtension(name), out var type))
                {
                    string ext = Path.GetExtension(name);
                    types[row.IsDir ? "\\" : ext] = type = row.IsDir ? L.T("type.folder")
                        : ext.Length > 1 ? L.T("type.fileext", ext[1..].ToUpperInvariant()) : L.T("type.file");
                }
                sink.Add(new FileItem(name, row.Path, row.IsDir, row.IsDir ? 0 : row.Size, row.Modified, type)
                {
                    Where = Relative(root, Path.GetDirectoryName(row.Path) ?? root)
                });
            }
        }
        catch (OperationCanceledException) { }
        finally { stop.Cancel(); }
        if (!token.IsCancellationRequested && sink.Count == 0 && (failed || timedOut))
            return null;
        sink.Flush();
        return new SearchOutcome(sink.Count, true, timedOut, token.IsCancellationRequested, false);
    }

    static string Relative(string root, string dir)
    {
        string rel = Path.GetRelativePath(root, dir);
        return rel == "." ? "" : rel;
    }

    SearchOutcome Walk(string root, SearchQuery query, bool hidden, Sink sink, Dictionary<string, string> types, CancellationToken token)
    {
        var watch = Stopwatch.StartNew();
        bool timedOut = false;
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = true,
            AttributesToSkip = HiddenRule.Skip(hidden)
        };
        bool Stop() => token.IsCancellationRequested || (timedOut |= watch.Elapsed > Timeout);
        try
        {
            var walk = new FileSystemEnumerable<FileItem>(root, (ref FileSystemEntry e) =>
            {
                var item = FileItem.From(ref e, types);
                item.Where = Relative(root, e.Directory.ToString());
                return item;
            }, options)
            {
                // Le temps est aussi vérifié ici : une arborescence sans résultat doit s'arrêter.
                ShouldIncludePredicate = (ref FileSystemEntry e) =>
                {
                    if (Stop())
                        throw new OperationCanceledException();
                    sink.Tick();
                    return !HiddenRule.Off(e.Attributes, hidden)
                        && query.Matches(e.FileName.ToString(), e.IsDirectory, e.IsDirectory ? 0 : e.Length,
                        e.LastWriteTimeUtc.LocalDateTime);
                },
                // Étiquette illisible : le dossier est écarté, la recherche continue.
                ShouldRecursePredicate = (ref FileSystemEntry e) => !Stop() && !Closed(ref e),
            };
            foreach (var item in walk)
            {
                sink.Add(item);
                if (sink.Full)
                    break;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        sink.Flush();
        return new SearchOutcome(sink.Count, false, timedOut, token.IsCancellationRequested, false);
    }

    // Le chemin n'est composé que pour les rares dossiers marqués.
    static bool Closed(ref FileSystemEntry e) =>
        (e.Attributes & FileAttributes.ReparsePoint) != 0 && Links.Closed(e.ToFullPath(), e.Attributes);

    // Lots de 200 éléments ou toutes les 120 ms ; rien n'est livré après annulation.
    sealed class Sink
    {
        readonly Action<List<FileItem>> batch;
        readonly CancellationToken token;
        readonly int max;
        List<FileItem> pending = new();
        long last = Stopwatch.GetTimestamp();
        internal int Count;
        internal bool Full => Count >= max;

        internal Sink(Action<List<FileItem>> batch, CancellationToken token, int max)
        {
            this.batch = batch;
            this.token = token;
            this.max = max;
        }

        internal void Add(FileItem item)
        {
            if (Full)
                return;
            pending.Add(item);
            Count++;
            if (pending.Count >= 200)
                Flush();
            else
                Tick();
        }

        internal void Tick()
        {
            if (pending.Count > 0 && Stopwatch.GetElapsedTime(last).TotalMilliseconds >= 120)
                Flush();
        }

        internal void Flush()
        {
            last = Stopwatch.GetTimestamp();
            if (pending.Count == 0 || token.IsCancellationRequested)
                return;
            var slice = pending;
            pending = new();
            batch(slice);
        }
    }
}
