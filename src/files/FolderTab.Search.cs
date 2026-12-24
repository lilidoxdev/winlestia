// Onglet : filtre en mémoire et recherche dans les sous-dossiers
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
namespace WinlestiaFiles;

internal sealed partial class FolderTab
{
    // ---- filtre (en mémoire, sur les éléments déjà chargés ; les objets FileItem ne sont jamais reconstruits) -------------------

    static readonly System.Globalization.CompareInfo Compare = System.Globalization.CultureInfo.CurrentCulture.CompareInfo;
    const System.Globalization.CompareOptions Loose = System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions
        .IgnoreNonSpace | System.Globalization.CompareOptions.IgnoreWidth;

    List<FileItem> Visible() => deepMode ? deep : query.IsEmpty ? all
        : all.FindAll(i => query.Matches(i.Name, i.IsDir, i.Size, i.Modified));

    // Mots et jetons (type:, taille:, date:, contenu:…) ; vide tant qu'un jeton est en cours de saisie.
    SearchQuery query = new();
    internal IReadOnlyList<SearchChip> Chips => query.Chips;
    // Remarque discrète de la barre d'état : dossier hors index, résultats partiels.
    internal string SearchNote { get; private set; } = "";
    // Remplaçable au banc.
    internal static Func<IndexedSearch> Searcher = () => new IndexedSearch();

    static string NoteOf(SearchOutcome o) =>
        o.ContentIgnored ? Words.Of("file contents can only be searched in indexed folders",
            "le contenu ne se cherche que dans un dossier indexé",
            "el contenido solo se busca en carpetas indexadas", "поиск по содержимому работает только в индексируемых папках")
        : o.TimedOut || o.Count >= new IndexedSearch().MaxResults
            ? Words.Of("partial results", "résultats partiels", "resultados parciales", "неполные результаты")
        : !o.UsedIndex ? Words.Of("folder not indexed", "dossier non indexé", "carpeta no indexada", "папка не индексируется") : "";

    internal void SetFilter(string text)
    {
        text = text.Trim();
        if (disposed || text == filter || State is LoadState.Loading or LoadState.Denied or LoadState.NotFound or LoadState.Failed)
            return;
        filter = text;
        query = SearchQuery.Parse(text, DateTime.Now, L.Culture.DateTimeFormat.FirstDayOfWeek);
        RestartDeep();
        Mutating?.Invoke(this, Keep.Selection);
        try
        {
            ResetShown();
        }
        finally { Mutating?.Invoke(this, null); }
        Changed?.Invoke(this);
    }

    // ---- recherche dans les sous-dossiers (hors thread UI, annulable, résultats postés par lots) ---------------------------

    // La liste superficielle (`all`) n'est jamais touchée par une recherche profonde : effacer le filtre ou annuler la remet comme avant.
    List<FileItem> deep = new();
    bool deepOption, deepMode;
    CancellationTokenSource? deepCts;
    internal bool DeepOption => deepOption;
    internal bool DeepActive => deepMode;
    internal bool Searching
    {
        get; private set;
    }
    internal int DeepCount => deep.Count;

    internal void SetDeepOption(bool on)
    {
        if (deepOption == on || disposed)
            return;
        deepOption = on;
        if (filter.Length == 0)
            return;
        RestartDeep();
        Mutating?.Invoke(this, Keep.Selection);
        try
        {
            ResetShown();
        }
        finally { Mutating?.Invoke(this, null); }
        Changed?.Invoke(this);
    }

    // Échap : arrête le parcours, garde ce qui a été trouvé jusque-là.
    internal bool CancelDeep()
    {
        if (!Searching)
            return false;
        deepCts?.Cancel();
        Searching = false;
        Changed?.Invoke(this);
        return true;
    }

    void StopDeep()
    {
        deepCts?.Cancel();
        deepCts?.Dispose();
        deepCts = null;
        Searching = false;
    }

    void RestartDeep()
    {
        StopDeep();
        deep = new List<FileItem>();
        SearchNote = "";
        // « contenu: » n'a de sens que par l'index : la recherche profonde s'impose.
        deepMode = (deepOption || query.NeedsContent) && !query.IsEmpty && State is LoadState.Ready or LoadState.Empty
            && !Places.IsPage(Location)
            && Virtual != VirtualKind.Recycle;
        if (!deepMode)
            return;
        var mine = deepCts = new CancellationTokenSource();
        var token = mine.Token;
        string root = Location;
        var search = query;
        bool hidden = ShowHidden;
        Searching = true;
        Task.Run(() => DeepRun(token, root, search, hidden));
    }

    void DeepRun(CancellationToken token, string root, SearchQuery search, bool hidden)
    {
        try
        {
            if (ArchivePath.TrySplit(root, out var zip, out var inner))
            {
                var types0 = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var hits = ArchiveListing.Read(zip).Under(inner).Where(e => search.Matches(e.Name, e.IsDir, e.Size, e.Modified))
                    .Select(e => new FileItem(e.Name, Path.Combine(zip, e.Path), e.IsDir, e.Size, e.Modified,
                        TypeOf(e.Name, e.IsDir, types0))
                    {
                        Where = e.Folder.Length > inner.Length ? e.Folder[(inner.Length == 0 ? 0 : inner.Length + 1)..] : ""
                    }).ToList();
                Post(token, () => DeepDone(hits));
                return;
            }
            var outcome = Searcher().RunAsync(root, search, hidden, slice => Post(token, () => DeepBatch(slice)), token)
                .GetAwaiter().GetResult();
            if (!outcome.Cancelled)
                Post(token, () => { SearchNote = NoteOf(outcome); DeepDone(new List<FileItem>()); });
        }
        catch (OperationCanceledException)
        {
            // Énumération annulée par la navigation : résultat partiel jeté.
        }
        catch (Exception ex) { Perf.Log("deep search: " + ex.Message); Post(token, () => DeepDone(new List<FileItem>())); }
    }

    void DeepBatch(List<FileItem> slice)
    {
        if (!deepMode)
            return;
        deep.AddRange(slice);
        Arranged = false;
        items.AddRange(slice);
        Changed?.Invoke(this);
    }

    void DeepDone(List<FileItem> rest)
    {
        if (!deepMode)
            return;
        deep.AddRange(rest);
        Searching = false;
        deep = FileSort.Sorted(deep, Sort);
        Mutating?.Invoke(this, Keep.Selection);
        try
        {
            ResetShown();
        }
        finally { Mutating?.Invoke(this, null); }
        if (FileSort.Lazy(Sort.Column))
            StartSort();
        Changed?.Invoke(this);
    }
}
