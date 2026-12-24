// Préférences persistantes de Files : <dossier de données>\settings.json, dossier de données = %LOCALAPPDATA%\Winlestia\Files sauf si
// WINLESTIA_FILES_DATA_DIR le redirige (tests).
// Écritures atomiques (.tmp puis remplacement). Un fichier illisible est renommé settings.<horodatage>.bak et les valeurs par défaut
// s'appliquent ; un fichier verrouillé donne des valeurs par défaut en lecture seule (pas de Save). Save fusionne les clés modifiées
// dans la copie disque sous un mutex nommé.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace WinlestiaFiles;

internal sealed class QuickEntry
{
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("label"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Label
    {
        get; set;
    }
}

internal sealed class SortData
{
    [JsonPropertyName("key")] public string Key { get; set; } = "modified";
    [JsonPropertyName("descending")] public bool Descending { get; set; } = true;
    // Absent = dossiers à part. L'ancienne clé « foldersFirst » n'est plus lue : son « false » n'était que l'ancien défaut.
    [JsonPropertyName("mixFolders")]
    public bool MixFolders
    {
        get; set;
    }
}

internal sealed class SettingsData
{
    [JsonPropertyName("quickAccess"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<QuickEntry>? QuickAccess
    {
        get; set;
    }
    [JsonPropertyName("sort"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SortData? Sort
    {
        get; set;
    }
    [JsonPropertyName("view"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? View
    {
        get; set;
    }
    [JsonPropertyName("density"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Density
    {
        get; set;
    }
    [JsonPropertyName("dualPane"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DualPane
    {
        get; set;
    }
    // Part de la largeur donnée au premier volet ; absente : moitié-moitié.
    [JsonPropertyName("dualRatio"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? DualRatio
    {
        get; set;
    }
    [JsonPropertyName("startFolder"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? StartFolder
    {
        get; set;
    }
    [JsonPropertyName("showHidden")]
    public bool ShowHidden
    {
        get; set;
    }
    [JsonPropertyName("hideExtensions"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HideExtensions
    {
        get; set;
    }
    [JsonPropertyName("checkBoxes"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CheckBoxes
    {
        get; set;
    }
    // Volet de droite : absent (masqué), « preview » ou « details ».
    [JsonPropertyName("preview"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Preview
    {
        get; set;
    }
    [JsonPropertyName("previewWidth"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? PreviewWidth
    {
        get; set;
    }
    // Taille d'icône de la vue par défaut ; absent : la taille normale de cette vue.
    [JsonPropertyName("iconSize"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int IconSize
    {
        get; set;
    }
    // Critère de groupe, « -critère » pour l'ordre inverse ; absent : aucun groupe.
    [JsonPropertyName("groupBy"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GroupBy
    {
        get; set;
    }
    // Arborescence dépliée dans la colonne latérale.
    [JsonPropertyName("tree"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Tree
    {
        get; set;
    }
    [JsonPropertyName("singleClick"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SingleClick
    {
        get; set;
    }
    [JsonPropertyName("reopenTabs"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ReopenTabs
    {
        get; set;
    }
    // Onglets de la dernière fenêtre fermée, si reopenTabs.
    [JsonPropertyName("tabs"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Tabs
    {
        get; set;
    }
    // Fichiers protégés du système, séparés des simples fichiers cachés.
    [JsonPropertyName("showSystem"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ShowSystem
    {
        get; set;
    }
    [JsonPropertyName("hideStatus"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HideStatus
    {
        get; set;
    }
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra
    {
        get; set;
    }
}

internal static class FilesSettings
{
    // Le fichier peut être verrouillé un instant (antivirus, indexeur) : on réessaie après une courte pause.
    const int WriteRetryMs = 50;

    static readonly object gate = new();
    static SettingsData? data;
    static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    internal static string Dir => Environment.GetEnvironmentVariable("WINLESTIA_FILES_DATA_DIR") is { Length: > 0 } d ? d
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Winlestia", "Files");
    internal static string FilePath => Path.Combine(Dir, "settings.json");
    // Vrai quand la dernière lecture a trouvé un fichier illisible et l'a mis de côté.
    internal static bool RecoveredFromCorrupt;

    internal static SettingsData Data
    {
        get
        {
            lock (gate)
                return data ??= Read();
        }
    }
    internal static void Reload()
    {
        lock (gate)
            data = null;
    }

    // Vrai quand le fichier n'a pas pu être lu (verrouillé...) : valeurs par défaut en mémoire, et Save() est désactivé pour ne
    // jamais écraser un fichier valide.
    static bool readOnly;
    internal static bool ReadOnly => readOnly;
    // Valeur sérialisée de chaque clé telle que lue/écrite en dernier par cette instance ; une clé dont la valeur actuelle diffère
    // est "modifiée" et l'emporte à la fusion.
    static Dictionary<string, string> baseline = new();
    static readonly JsonSerializerOptions ReadOptions = new() { PropertyNameCaseInsensitive = true };

    static Dictionary<string, string> Snapshot(SettingsData d) => new()
    {
        ["quickAccess"] = JsonSerializer.Serialize(d.QuickAccess),
        ["sort"] = JsonSerializer.Serialize(d.Sort),
        ["view"] = JsonSerializer.Serialize(d.View),
        ["density"] = JsonSerializer.Serialize(d.Density),
        ["dualPane"] = JsonSerializer.Serialize(d.DualPane),
        ["dualRatio"] = JsonSerializer.Serialize(d.DualRatio),
        ["startFolder"] = JsonSerializer.Serialize(d.StartFolder),
        ["showHidden"] = JsonSerializer.Serialize(d.ShowHidden),
        ["hideExtensions"] = JsonSerializer.Serialize(d.HideExtensions),
        ["checkBoxes"] = JsonSerializer.Serialize(d.CheckBoxes),
        ["preview"] = JsonSerializer.Serialize(d.Preview),
        ["previewWidth"] = JsonSerializer.Serialize(d.PreviewWidth),
        ["iconSize"] = JsonSerializer.Serialize(d.IconSize),
        ["groupBy"] = JsonSerializer.Serialize(d.GroupBy),
        ["tree"] = JsonSerializer.Serialize(d.Tree),
        ["singleClick"] = JsonSerializer.Serialize(d.SingleClick),
        ["reopenTabs"] = JsonSerializer.Serialize(d.ReopenTabs),
        ["tabs"] = JsonSerializer.Serialize(d.Tabs),
        ["showSystem"] = JsonSerializer.Serialize(d.ShowSystem),
        ["hideStatus"] = JsonSerializer.Serialize(d.HideStatus)
    };

    static SettingsData Parse(string text)
    {
        var parsed = JsonSerializer.Deserialize<SettingsData>(text, ReadOptions) ?? new SettingsData();
        parsed.QuickAccess = parsed.QuickAccess?.Where(q => q != null && !string.IsNullOrWhiteSpace(q.Path)).ToList();
        return parsed;
    }

    static SettingsData Read()
    {
        RecoveredFromCorrupt = false;
        readOnly = false;
        string file = FilePath;
        SettingsData result = new();
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                if (!File.Exists(file))
                    break;
                result = Parse(File.ReadAllText(file));
                break;
            }
            catch (JsonException ex)
            {
                RecoveredFromCorrupt = true;
                Perf.Log("settings.json unreadable (" + ex.GetType().Name + "), set aside as .bak");
                try
                {
                    string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss"), bak = Path.Combine(Dir, "settings." + stamp + ".bak");
                    for (int i = 1; File.Exists(bak); i++)
                        bak = Path.Combine(Dir, "settings." + stamp + "-" + i + ".bak");
                    File.Move(file, bak, false);
                }
                catch { readOnly = true; }
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt < 2)
                {
                    Thread.Sleep(WriteRetryMs);
                    continue;
                }
                Perf.Log("settings.json locked (" + ex.GetType().Name + "), read-only session");
                readOnly = true;
            }
            catch (Exception ex)
            {
                Perf.Log("settings.json read: " + ex.Message);
                readOnly = true;
                break;
            }
        }
        baseline = Snapshot(result);
        return result;
    }

    internal static void Save()
    {
        try
        {
            lock (gate)
            {
                if (readOnly)
                    return;
                Directory.CreateDirectory(Dir);
                string file = FilePath, tmp = file + "." + Environment.ProcessId + ".tmp";
                var mine = data ??= new SettingsData();
                using var mutex = new Mutex(false, "Winlestia.Files.Settings."
                    + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(
                    Dir).TrimEnd((char)92).ToLowerInvariant())))[..24]);
                bool held = false;
                try
                {
                    held = mutex.WaitOne(5000);
                }
                catch (AbandonedMutexException) { held = true; }
                try
                {
                    SettingsData merged = mine;
                    if (File.Exists(file))
                    {
                        try
                        {
                            var disk = Parse(File.ReadAllText(file));
                            var now = Snapshot(mine);
                            bool Dirty(string k) => now[k] != baseline.GetValueOrDefault(k);
                            if (Dirty("quickAccess"))
                                disk.QuickAccess = mine.QuickAccess;
                            if (Dirty("sort"))
                                disk.Sort = mine.Sort;
                            if (Dirty("view"))
                                disk.View = mine.View;
                            if (Dirty("density"))
                                disk.Density = mine.Density;
                            if (Dirty("dualPane"))
                                disk.DualPane = mine.DualPane;
                            if (Dirty("dualRatio"))
                                disk.DualRatio = mine.DualRatio;
                            if (Dirty("startFolder"))
                                disk.StartFolder = mine.StartFolder;
                            if (Dirty("showHidden"))
                                disk.ShowHidden = mine.ShowHidden;
                            if (Dirty("hideExtensions"))
                                disk.HideExtensions = mine.HideExtensions;
                            if (Dirty("checkBoxes"))
                                disk.CheckBoxes = mine.CheckBoxes;
                            if (Dirty("preview"))
                                disk.Preview = mine.Preview;
                            if (Dirty("previewWidth"))
                                disk.PreviewWidth = mine.PreviewWidth;
                            if (Dirty("iconSize"))
                                disk.IconSize = mine.IconSize;
                            if (Dirty("groupBy"))
                                disk.GroupBy = mine.GroupBy;
                            if (Dirty("tree"))
                                disk.Tree = mine.Tree;
                            if (Dirty("singleClick"))
                                disk.SingleClick = mine.SingleClick;
                            if (Dirty("reopenTabs"))
                                disk.ReopenTabs = mine.ReopenTabs;
                            if (Dirty("tabs"))
                                disk.Tabs = mine.Tabs;
                            if (Dirty("showSystem"))
                                disk.ShowSystem = mine.ShowSystem;
                            if (Dirty("hideStatus"))
                                disk.HideStatus = mine.HideStatus;
                            merged = disk;
                        }
                        catch (JsonException) { merged = mine; }
                    }
                    File.WriteAllText(tmp, JsonSerializer.Serialize(merged, Options));
                    if (File.Exists(file))
                        File.Replace(tmp, file, null);
                    else
                        File.Move(tmp, file);
                    data = merged;
                    baseline = Snapshot(merged);
                }
                finally { Safe.Try(() => { if (File.Exists(tmp)) File.Delete(tmp); }); if (held) mutex.ReleaseMutex(); }
            }
        }
        catch (Exception ex) { Perf.Log("settings save: " + ex.Message); }
    }

    // Réglage simple : modifie puis enregistre.
    internal static void Update(Action<SettingsData> change)
    {
        change(Data);
        Save();
    }

    // ---- sort ----------------------------------------------------------------------------------------------------

    static readonly string[] Keys = { "name", "modified", "type", "size", "extension", "created", "dimensions", "duration", "artist",
        "album",
        "dateTaken", "cloud" };

    // Pas de clé "sort" = profil neuf : date de modification, la plus récente d'abord, dossiers à part.
    internal static SortSpec InitialSort()
    {
        var s = Data.Sort;
        if (s == null)
            return SortSpec.Default;
        int i = Array.FindIndex(Keys, k => string.Equals(k, s.Key, StringComparison.OrdinalIgnoreCase));
        return i < 0 ? SortSpec.Default : new SortSpec((SortColumn)i, !s.Descending, s.MixFolders);
    }

    // « modified » ou « -modified » (ordre décroissant).
    internal static GroupSpec InitialGroup() => ParseGroup(Data.GroupBy);
    internal static GroupSpec ParseGroup(string? text)
    {
        bool down = text?.StartsWith('-') == true;
        return Enum.TryParse<GroupBy>(down ? text![1..] : text, true, out var by) && Enum.IsDefined(by) && by != GroupBy.None
            ? new GroupSpec(by, !down) : GroupSpec.None;
    }
    internal static string? GroupText(GroupSpec spec) => spec.By == GroupBy.None ? null
        : (spec.Ascending ? "" : "-") + spec.By.ToString().ToLowerInvariant();

    internal static void SaveSort(SortSpec spec)
    {
        Data.Sort = SortText(spec);
        Save();
    }
    internal static SortData SortText(SortSpec spec) =>
        new()
        {
            Key = Keys[(int)spec.Column],
            Descending = !spec.Ascending,
            MixFolders = spec.Mixed
        };

    // ---- vue (liste / détails / moyen / grand) ----

    internal static string InitialView() => Data.View is { Length: > 0 } v ? v : "details";
    internal static void SaveView(string view)
    {
        Data.View = view;
        Save();
    }

    internal static void SaveDensity(string? density)
    {
        Data.Density = density;
        Save();
    }

    internal static void SaveDual(bool on, double? ratio)
    {
        Data.DualPane = on;
        Data.DualRatio = ratio;
        Save();
    }

    // ---- ouverture / fichiers cachés ----

    // Dossier d'ouverture sans argument : startFolder s'il existe encore, sinon Ce PC.
    internal static string StartPath()
    {
        string? f = Data.StartFolder;
        try
        {
            if (Places.IsPage(f) && !Places.IsServer(f))
                return f!;
            if (!string.IsNullOrWhiteSpace(f) && Directory.Exists(f))
                return f;
        }
        catch { }
        return ThisPc.Path;
    }

    internal static void SaveStartFolder(string? folder)
    {
        Data.StartFolder = string.IsNullOrWhiteSpace(folder) ? null : folder;
        Save();
    }

    internal static void SaveShowHidden(bool value)
    {
        Data.ShowHidden = value;
        Save();
    }

    internal static void SaveHideExtensions(bool value)
    {
        Data.HideExtensions = value;
        Save();
    }

    internal static void SaveCheckBoxes(bool value)
    {
        Data.CheckBoxes = value;
        Save();
    }

    // « Rétablir le tri par défaut » : supprime la clé pour qu'un lancement ultérieur reparte du défaut.
    internal static void ClearSort()
    {
        Data.Sort = null;
        Save();
    }
}
