// Localisation de l'interface (en / fr / es / ru) : dictionnaires en mémoire, langue résolue une seule fois au démarrage.
// Clé absente d'une langue -> anglais ; absente de l'anglais -> l'identifiant lui-même.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace WinlestiaFiles;

internal static class L
{
    static readonly string[] Supported = { "en", "fr", "es", "ru" };
    static readonly Dictionary<string, string> En = new(), Fr = new(), Es = new(), Ru = new();

    internal static string Lang { get; private set; } = "en";
    internal static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
    static Dictionary<string, string> cur = En;

    static L()
    {
        Fill();
        Init(Resolve());
    }

    static void Init(string lang)
    {
        Lang = lang;
        cur = lang switch
        {
            "fr" => Fr,
            "es" => Es,
            "ru" => Ru,
            _ => En
        };
        try
        {
            Culture = CultureInfo.GetCultureInfo(lang switch
            {
                "fr" => "fr-FR",
                "es" => "es-ES",
                "ru" => "ru-RU",
                _ => "en-US"
            });
        }
        catch { Culture = CultureInfo.InvariantCulture; }
    }

    // <DataDir>\Caelestia\language.json {"language": "auto|fr|en|es|ru"} (lecture seule, fichier absent ou invalide toléré) ;
    // "auto" / absent -> langue de l'interface Windows si prise en charge, sinon anglais (même règle que frontend/localization.py).
    static string Resolve()
    {
#if WINLESTIA_SELFTEST
        // Les assertions des auto-tests comparent du texte français.
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINLESTIA_FILES_SELFTEST")))
            return "fr";
#endif
        string pref = "auto";
        try
        {
            string path = System.IO.Path.Combine(PanneauxGlass.Store.DataDir, "Caelestia", "language.json");
            if (File.Exists(path))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("language", out var v)
                    && v.ValueKind == JsonValueKind.String)
                    pref = (v.GetString() ?? "auto").Trim().ToLowerInvariant();
            }
        }
        catch { pref = "auto"; }
        if (Array.IndexOf(Supported, pref) >= 0)
            return pref;
        string sys = "en";
        try
        {
            sys = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
        }
        catch { }
        return Array.IndexOf(Supported, sys) >= 0 ? sys : "en";
    }

    // ---- accès ----

    static string Get(string id)
    {
        if (cur.TryGetValue(id, out var s))
            return s;
        return En.TryGetValue(id, out s) ? s : id;
    }

    internal static string T(string id, params object[] args)
    {
        string s = Get(id);
        if (args.Length == 0)
            return s;
        try
        {
            return string.Format(Culture, s, args);
        }
        catch (FormatException) { return s; }
    }

    // Pluriel : idOne / idMany ; russe : idMany + ".few" pour 2-4 (hors 12-14) si défini. Sans argument, {0} = count.
    internal static string N(string idOne, string idMany, long count, params object[] args)
    {
        long a = Math.Abs(count);
        string id;
        if (Lang == "ru")
        {
            long m10 = a % 10, m100 = a % 100;
            if (m10 == 1 && m100 != 11)
                id = idOne;
            else if (m10 is >= 2 and <= 4 && m100 is < 12 or > 14 && Has(idMany + ".few"))
                id = idMany + ".few";
            else
                id = idMany;
        }
        else if (Lang == "fr")
            id = a < 2 ? idOne : idMany;
        else
            id = a == 1 ? idOne : idMany;
        return T(id, args.Length == 0 ? new object[] { count } : args);
    }

    static bool Has(string id) => cur.ContainsKey(id) || En.ContainsKey(id);

    // Raccourci : "Ctrl+Shift+N" -> "Ctrl+Maj+N" (fr) ; les parties inconnues restent telles quelles.
    internal static string Sc(string shortcut)
    {
        var parts = shortcut.Split('+');
        for (int i = 0; i < parts.Length; i++)
            if (parts[i].Length > 1 && Has("key." + parts[i]))
                parts[i] = Get("key." + parts[i]);
        return string.Join("+", parts);
    }

    internal static string Tip(string id, string shortcut) => T(id) + " (" + Sc(shortcut) + ")";
    internal static string M(string id, string shortcut) => T(id) + "\t" + Sc(shortcut);

    // ---- tailles et dates ----

    static readonly Dictionary<string, string[]> Units = new()
    {
        ["en"] = new[] { "B", "KB", "MB", "GB", "TB" },
        ["fr"] = new[] { "o", "Ko", "Mo", "Go", "To" },
        ["es"] = new[] { "B", "KB", "MB", "GB", "TB" },
        ["ru"] = new[] { "Б", "КБ", "МБ", "ГБ", "ТБ" },
    };

    static string[] U => Units[Lang];

    internal static string Bytes(long size)
    {
        var u = U;
        if (size < 1024)
            return size.ToString(Culture) + " " + u[0];
        if (size < 1024 * 1024)
            return Math.Ceiling(size / 1024.0).ToString(Culture) + " " + u[1];
        if (size < 1024L * 1024 * 1024)
            return (size / 1048576.0).ToString("0.#", Culture) + " " + u[2];
        if (size < 1024L * 1024 * 1024 * 1024)
            return (size / 1073741824.0).ToString("0.##", Culture) + " " + u[3];
        return (size / 1099511627776.0).ToString("0.##", Culture) + " " + u[4];
    }

    // Capacité de disque : To au-delà de 1 To, sinon Go.
    internal static string Gb(long bytes, string format = "0.#") =>
        bytes >= 1L << 40 ? (bytes / (double)(1L << 40)).ToString("0.#", Culture) + " " + U[4]
        : (bytes / (double)(1L << 30)).ToString(format, Culture) + " " + U[3];

    internal static string DateTime(System.DateTime d) => d.ToString("g", Culture);

    // ---- données ----

    static void A(string id, string en, string? fr = null, string? es = null, string? ru = null)
    {
        En[id] = en;
        if (fr != null)
            Fr[id] = fr;
        if (es != null)
            Es[id] = es;
        if (ru != null)
            Ru[id] = ru;
    }

    static void Fill()
    {
        // touches
        A("key.Shift", "Shift", "Maj", "Mayús", "Shift");
        A("key.Enter", "Enter", "Entrée", "Intro", "Enter");
        A("key.Delete", "Del", "Suppr", "Supr", "Del");
        A("key.Esc", "Esc", "Échap", "Esc", "Esc");
        A("key.Left", "Left", "Gauche", "Izquierda", "←");
        A("key.Right", "Right", "Droite", "Derecha", "→");
        A("key.PgUp", "PgUp", "Pg préc", "Re Pág", "PgUp");
        A("key.PgDn", "PgDn", "Pg suiv", "Av Pág", "PgDn");
        A("key.Up", "Up", "Haut", "Arriba", "↑");

        // général
        A("app.title", "Winlestia Files", "Winlestia Fichiers", "Winlestia Archivos", "Winlestia Файлы");
        A("cancel", "Cancel", "Annuler", "Cancelar", "Отмена");
        A("fmt.colon", "{0}: {1}", "{0} : {1}", "{0}: {1}", "{0}: {1}");
        A("op.failed", "Failed: {0}", "Échec : {0}", "Error: {0}", "Ошибка: {0}");
        A("ops.ambiguous", "Windows cannot refer to “{0}” without the risk of confusing it with “{1}”. Nothing was changed.",
            "Windows ne peut pas désigner « {0} » sans risque de le confondre avec « {1} ». Rien n'a été modifié.",
            "Windows no puede designar «{0}» sin riesgo de confundirlo con «{1}». No se ha modificado nada.",
            "Windows не может обратиться к «{0}», не рискуя спутать его с «{1}». Ничего не изменено.");
        A("clip.busy", "The clipboard is in use by another program. Try again.",
            "Le presse-papiers est utilisé par un autre programme. Réessayez.",
            "Otro programa está usando el portapapeles. Inténtelo de nuevo.",
            "Буфер обмена занят другой программой. Повторите попытку.");
        A("clip.late", "The clipboard is not responding yet. The copy may still go through.",
            "Le presse-papiers ne répond pas encore. La copie peut encore aboutir.",
            "El portapapeles aún no responde. Es posible que la copia se complete.",
            "Буфер обмена пока не отвечает. Копирование ещё может завершиться.");
        A("thispc", "This PC", "Ce PC", "Este equipo", "Этот компьютер");

        // types
        A("type.folder", "Folder", "Dossier", "Carpeta", "Папка");
        A("type.file", "File", "Fichier", "Archivo", "Файл");
        A("type.fileext", "{0} file", "Fichier {0}", "Archivo {0}", "Файл {0}");
        A("col.location", "Location", "Emplacement", "Ubicación", "Расположение");

        // tri / affichage
        A("sort.by", "Sort by", "Trier par", "Ordenar por", "Сортировать по");
        A("sort.name", "Name", "Nom", "Nombre", "Имя");
        A("sort.modified", "Date modified", "Date de modification", "Fecha de modificación", "Дата изменения");
        A("sort.type", "Type", "Type", "Tipo", "Тип");
        A("sort.size", "Size", "Taille", "Tamaño", "Размер");
        A("sort.asc", "Ascending", "Croissant", "Ascendente", "По возрастанию");
        A("sort.desc", "Descending", "Décroissant", "Descendente", "По убыванию");
        A("sort.mix", "Mix folders and files", "Mélanger dossiers et fichiers", "Mezclar carpetas y archivos",
            "Папки и файлы вперемешку");
        A("sort.reset", "Reset default sort", "Rétablir le tri par défaut", "Restablecer orden predeterminado", "Сбросить сортировку");
        A("view.title", "View", "Affichage", "Vista", "Вид");
        A("view.list", "List", "Liste", "Lista", "Список");
        A("view.dual", "Dual pane", "Double volet", "Panel doble", "Две панели");
        A("pane.left", "Left pane", "Volet gauche", "Panel izquierdo", "Левая панель");
        A("pane.right", "Right pane", "Volet droit", "Panel derecho", "Правая панель");
        A("pane.splitter", "Pane splitter", "Séparateur des volets", "Separador de paneles", "Разделитель панелей");
        A("pane.open", "Open in other pane", "Ouvrir dans l'autre volet", "Abrir en el otro panel", "Открыть в другой панели");
        A("pane.copy", "Copy to other pane", "Copier vers l'autre volet", "Copiar al otro panel", "Копировать в другую панель");
        A("pane.move", "Move to other pane", "Déplacer vers l'autre volet", "Mover al otro panel", "Переместить в другую панель");
        A("pane.nofolder", "The other pane does not show a folder", "L'autre volet ne montre pas un dossier",
            "El otro panel no muestra una carpeta", "В другой панели не открыта папка");
        A("pane.same", "Both panes show the same folder", "Les deux volets montrent le même dossier",
            "Ambos paneles muestran la misma carpeta", "В обеих панелях одна и та же папка");
        A("view.details", "Details", "Détails", "Detalles", "Таблица");
        A("view.medium", "Medium icons", "Icônes moyennes", "Iconos medianos", "Обычные значки");
        A("view.large", "Large icons", "Grandes icônes", "Iconos grandes", "Крупные значки");
        A("view.comfortable", "Comfortable", "Confortable", "Cómoda", "Обычная плотность");
        A("view.compact", "Compact", "Compacte", "Compacta", "Компактная плотность");
        A("view.checkboxes", "Item check boxes", "Cases à cocher", "Casillas de verificación", "Флажки элементов");
        A("view.extensions", "File name extensions", "Extensions de noms de fichiers", "Extensiones de nombre de archivo",
            "Расширения имён файлов");
        A("cmd.invert", "Invert selection", "Inverser la sélection", "Invertir selección", "Обратить выделение");
        A("cmd.terminal", "Open in Terminal", "Ouvrir dans le terminal", "Abrir en el terminal", "Открыть в терминале");
        A("terminal.failed", "Could not open a terminal here", "Impossible d'ouvrir un terminal ici",
            "No se pudo abrir un terminal aquí", "Не удалось открыть терминал здесь");
        A("rename.extchanged", "The extension changes: the file may no longer open.",
            "L'extension change : le fichier pourrait ne plus s'ouvrir.",
            "La extensión cambia: es posible que el archivo ya no se abra.",
            "Расширение меняется: файл может перестать открываться.");
        A("sb.collapse", "Collapse sidebar", "Réduire la barre latérale", "Contraer la barra lateral", "Свернуть боковую панель");
        A("sb.expand", "Expand sidebar", "Développer la barre latérale", "Expandir la barra lateral", "Развернуть боковую панель");
        A("cmd.more", "More commands", "Autres commandes", "Más comandos", "Другие команды");
        A("win.minimize", "Minimize", "Réduire la fenêtre", "Minimizar", "Свернуть");
        A("win.maximize", "Maximize or restore", "Agrandir ou restaurer", "Maximizar o restaurar", "Развернуть или восстановить");
        A("tab.close.window", "Close window", "Fermer la fenêtre", "Cerrar la ventana", "Закрыть окно");

        // barre de commandes
        A("cmd.new", "New", "Nouveau", "Nuevo", "Создать");
        A("cmd.newfolder", "New folder", "Nouveau dossier", "Nueva carpeta", "Новая папка");
        A("cmd.cut", "Cut", "Couper", "Cortar", "Вырезать");
        A("cmd.copy", "Copy", "Copier", "Copiar", "Копировать");
        A("cmd.paste", "Paste", "Coller", "Pegar", "Вставить");
        A("cmd.rename", "Rename", "Renommer", "Cambiar nombre", "Переименовать");
        A("cmd.copypath", "Copy path", "Copier le chemin", "Copiar ruta de acceso", "Копировать путь");
        A("cmd.delete", "Delete", "Supprimer", "Eliminar", "Удалить");
        A("cmd.sort", "Sort", "Trier", "Ordenar", "Сортировка");
        A("cmd.sort.tip", "Sort (right-click the header: columns) - includes “Reset default sort”",
            "Trier (clic droit sur l'en-tête : colonnes) - inclut « Rétablir le tri par défaut »",
            "Ordenar (clic derecho en el encabezado: columnas) - incluye «Restablecer orden predeterminado»",
            "Сортировка (правый щелчок по заголовку: столбцы) - включает «Сбросить сортировку»");
        A("cmd.view.tip", "View: List, Details, Icons", "Affichage : Liste, Détails, Icônes", "Vista: Lista, Detalles, Iconos",
            "Вид: список, таблица, значки");
        A("cmd.undo", "Undo", "Annuler", "Deshacer", "Отменить");
        A("cmd.redo", "Redo", "Rétablir", "Rehacer", "Повторить");
        A("cmd.undo.irreversible", "Undo (impossible: {0})", "Annuler (impossible : {0})", "Deshacer (imposible: {0})",
            "Отменить (невозможно: {0})");
        A("cmd.undo.nothing", "Undo ({0}): nothing to undo", "Annuler ({0}) : rien à annuler", "Deshacer ({0}): nada que deshacer",
            "Отменить ({0}): нечего отменять");
        A("cmd.paste.empty", "Paste ({0}): the clipboard contains no files", "Coller ({0}) : le presse-papiers ne contient aucun fichier",
            "Pegar ({0}): el portapapeles no contiene archivos", "Вставить ({0}): в буфере обмена нет файлов");
        A("cmd.open", "Open", "Ouvrir", "Abrir", "Открыть");
        A("cmd.open.tip", "Open selection", "Ouvrir la sélection", "Abrir la selección", "Открыть выбранное");
        A("cmd.excl.folders", "(excluding folders)", "(hors dossiers)", "(sin carpetas)", "(без папок)");
        A("search.in", "Search in {0}", "Rechercher dans {0}", "Buscar en {0}", "Поиск в: {0}");

        // onglets / navigation
        A("tab.new", "New tab", "Nouvel onglet", "Nueva pestaña", "Новая вкладка");
        A("tab.close", "Close", "Fermer", "Cerrar", "Закрыть");
        A("tab.duplicate", "Duplicate tab", "Dupliquer l'onglet", "Duplicar pestaña", "Дублировать вкладку");
        A("tab.detach", "Move to a new window", "Déplacer dans une nouvelle fenêtre", "Mover a una ventana nueva",
            "Переместить в новое окно");
        A("tab.left", "Move left", "Déplacer à gauche", "Mover a la izquierda", "Переместить влево");
        A("tab.right", "Move right", "Déplacer à droite", "Mover a la derecha", "Переместить вправо");
        A("tab.reopen", "Reopen closed tab", "Rouvrir l'onglet fermé", "Reabrir la pestaña cerrada", "Открыть закрытую вкладку");
        A("tab.recent", "Recently closed", "Fermés récemment", "Cerradas recientemente", "Недавно закрытые");
        A("tab.closeothers", "Close other tabs", "Fermer les autres onglets", "Cerrar las demás pestañas", "Закрыть другие вкладки");
        A("tab.closeright", "Close tabs to the right", "Fermer les onglets à droite", "Cerrar las pestañas de la derecha",
            "Закрыть вкладки справа");
        A("tab.noclosed", "No closed tab to reopen", "Aucun onglet fermé à rouvrir", "No hay pestañas cerradas", "Нет закрытых вкладок");
        A("tab.toomany", "Too many tabs open", "Trop d'onglets ouverts", "Demasiadas pestañas abiertas", "Открыто слишком много вкладок");
        A("nav.back", "Back", "Précédent", "Atrás", "Назад");
        A("nav.forward", "Forward", "Suivant", "Adelante", "Вперёд");
        A("nav.up", "Parent folder", "Dossier parent", "Carpeta superior", "Родительская папка");

        // menu contextuel
        A("cx.more", "Show more options", "Afficher plus d'options", "Mostrar más opciones", "Показать дополнительные параметры");
        A("cx.open", "Open", "Ouvrir", "Abrir", "Открыть");
        A("cx.opennewtab", "Open in new tab", "Ouvrir dans un nouvel onglet", "Abrir en una pestaña nueva", "Открыть в новой вкладке");
        A("cx.openwith", "Open with…", "Ouvrir avec…", "Abrir con…", "Открыть с помощью…");
        A("cx.openexplorer", "Open in Explorer", "Ouvrir dans Explorer", "Abrir en el Explorador", "Открыть в проводнике");
        A("cx.props", "Properties", "Propriétés", "Propiedades", "Свойства");
        A("cx.folderprops", "Folder properties", "Propriétés du dossier", "Propiedades de la carpeta", "Свойства папки");
        A("cx.props.unavailable", "Properties unavailable for this selection", "Propriétés indisponibles pour cette sélection",
            "Propiedades no disponibles para esta selección", "Свойства недоступны для этого выделения");
        A("cx.menu.unavailable", "Windows has no menu for this whole selection. Refresh, or select fewer items.",
            "Windows n'a pas de menu pour toute cette sélection. Actualise, ou sélectionne moins d'éléments.",
            "Windows no tiene un menú para toda esta selección. Actualiza o selecciona menos elementos.",
            "У Windows нет меню для всего выделения. Обновите список или выделите меньше элементов.");
        A("cx.refresh", "Refresh", "Actualiser", "Actualizar", "Обновить");
        A("cx.pin", "Pin to Quick access", "Épingler dans Accès rapide", "Anclar a Acceso rápido", "Закрепить в панели быстрого доступа");
        A("cx.unpin", "Unpin from Quick access", "Désépingler de l'Accès rapide", "Desanclar de Acceso rápido",
            "Открепить от панели быстрого доступа");
        A("cx.unpin.short", "Unpin", "Désépingler", "Desanclar", "Открепить");
        A("cx.copypath.full", "Copy as path", "Copier le chemin d'accès", "Copiar como ruta de acceso", "Копировать как путь");

        // recherche
        A("filter.tip", "Search ({0} or {1}, {2} to clear)", "Rechercher ({0} ou {1}, {2} pour effacer)",
            "Buscar ({0} o {1}, {2} para borrar)", "Поиск ({0} или {1}, {2} для очистки)");
        A("filter.hint", "Search", "Rechercher", "Buscar", "Поиск");
        A("filter.clear", "Clear search", "Effacer la recherche", "Borrar búsqueda", "Очистить поиск");
        A("filter.subfolders", "Subfolders", "Sous-dossiers", "Subcarpetas", "Вложенные");
        A("filter.subfolders.tip", "Search in subfolders", "Rechercher dans les sous-dossiers", "Buscar en subcarpetas",
            "Искать во вложенных папках");
        A("filter.none", "No results", "Aucun résultat", "Sin resultados", "Ничего не найдено");
        A("filter.none.body", "No item matches “{0}”.", "Aucun élément ne correspond à « {0} ».", "Ningún elemento coincide con «{0}».",
            "Нет элементов, соответствующих «{0}».");

        // suppression / renommage / annuler
        A("del.perm.title", "Delete permanently?", "Supprimer définitivement ?", "¿Eliminar definitivamente?", "Удалить безвозвратно?");
        A("del.perm.one", "“{0}” will be permanently deleted, bypassing the Recycle Bin.",
            "« {0} » sera supprimé définitivement, sans passer par la Corbeille.",
            "«{0}» se eliminará definitivamente, sin pasar por la Papelera de reciclaje.",
            "«{0}» будет удалён безвозвратно, минуя корзину.");
        A("del.perm.many.one", "{0} item will be permanently deleted, bypassing the Recycle Bin.",
            "{0} élément sera supprimé définitivement, sans passer par la Corbeille.",
            "{0} elemento se eliminará definitivamente, sin pasar por la Papelera de reciclaje.",
            "{0} элемент будет удалён безвозвратно, минуя корзину.");
        A("del.perm.many.many", "{0} items will be permanently deleted, bypassing the Recycle Bin.",
            "{0} éléments seront supprimés définitivement, sans passer par la Corbeille.",
            "{0} elementos se eliminarán definitivamente, sin pasar por la Papelera de reciclaje.",
            "{0} элементов будет удалено безвозвратно, минуя корзину.");
        A("del.perm.many.many.few", "{0} items will be permanently deleted, bypassing the Recycle Bin.", null, null,
            "{0} элемента будет удалено безвозвратно, минуя корзину.");
        A("del.perm.confirm", "Delete permanently", "Supprimer définitivement", "Eliminar definitivamente", "Удалить безвозвратно");
        A("rename.empty", "The name cannot be empty.", "Le nom ne peut pas être vide.", "El nombre no puede estar vacío.",
            "Имя не может быть пустым.");
        A("rename.invalidchars", "A name cannot contain: {0}", "Un nom ne peut pas contenir : {0}", "Un nombre no puede contener: {0}",
            "Имя не может содержать: {0}");
        A("rename.dot", "A name cannot end with a period.", "Un nom ne peut pas se terminer par un point.",
            "Un nombre no puede terminar con un punto.", "Имя не может заканчиваться точкой.");
        A("rename.exists", "This name already exists in this folder.", "Ce nom existe déjà dans ce dossier.",
            "Este nombre ya existe en esta carpeta.", "Это имя уже существует в этой папке.");
        A("undo.done", "Undone", "Annulé", "Deshecho", "Отменено");
        A("undo.nothing", "Nothing to undo", "Rien à annuler", "Nada que deshacer", "Нечего отменять");
        A("redo.done", "Redone", "Rétabli", "Rehecho", "Повторено");
        A("redo.nothing", "Nothing to redo", "Rien à rétablir", "Nada que rehacer", "Нечего повторять");
        A("undo.cannot", "Cannot undo: {0}", "Impossible d'annuler : {0}", "No se puede deshacer: {0}", "Невозможно отменить: {0}");
        A("undo.why.permdelete", "permanent deletion", "suppression définitive", "eliminación definitiva", "безвозвратное удаление");
        A("undo.why.replace", "file replacement", "remplacement de fichier", "reemplazo de archivo", "замена файла");
        A("undo.why.occupied", "an item named “{0}” already exists at the original location",
            "un élément nommé « {0} » existe déjà à l'emplacement d'origine",
            "ya existe un elemento llamado «{0}» en la ubicación original",
            "элемент с именем «{0}» уже существует в исходном расположении");
        A("undo.why.modified", "“{0}” was modified since the copy", "« {0} » a été modifié depuis la copie",
            "«{0}» se modificó después de la copia", "«{0}» был изменён после копирования");
        A("undo.why.other", "“{0}” is no longer the same item: it was replaced since",
            "« {0} » n'est plus le même élément : il a été remplacé depuis",
            "«{0}» ya no es el mismo elemento: se reemplazó después", "«{0}» — уже другой элемент: он был заменён");
        A("undo.unsure.title", "Undo without a full check?", "Annuler sans vérification complète ?",
            "¿Deshacer sin comprobación completa?", "Отменить без полной проверки?");
        A("undo.unsure.body", "“{0}” could not be fully compared with its state after the operation. It may have changed since.",
            "« {0} » n'a pas pu être comparé entièrement à son état d'après l'opération. Il a peut-être changé depuis.",
            "«{0}» no se pudo comparar por completo con su estado tras la operación. Puede haber cambiado.",
            "Не удалось полностью сравнить «{0}» с состоянием после операции. Возможно, он изменился.");
        A("undo.unsure.confirm", "Undo anyway", "Annuler l'opération", "Deshacer de todos modos", "Всё равно отменить");
        A("undo.why.notempty", "the folder now contains items", "le dossier contient maintenant des éléments",
            "la carpeta ahora contiene elementos", "папка теперь содержит элементы");
        A("undo.why.nobin", "“{0}” cannot go to the Recycle Bin, and nothing was deleted permanently",
            "« {0} » ne peut pas aller dans la Corbeille, et rien n'a été supprimé définitivement",
            "«{0}» no puede ir a la Papelera de reciclaje y no se ha eliminado nada definitivamente",
            "«{0}» нельзя поместить в корзину, и ничего не было удалено безвозвратно");
        A("undo.label.permdelete", "Permanent deletion", "Suppression définitive", "Eliminación definitiva", "Безвозвратное удаление");
        A("undo.label.replace", "File replacement", "Remplacement de fichier", "Reemplazo de archivo", "Замена файла");
        A("undo.label.move", "Move", "Déplacer", "Mover", "Переместить");
        A("undo.items.one", "{0} item", "{0} élément", "{0} elemento", "{0} элемент");
        A("undo.items.many", "{0} items", "{0} éléments", "{0} elementos", "{0} элементов");
        A("undo.items.many.few", "{0} items", null, null, "{0} элемента");
        A("undo.notinbin", "Not found in the Recycle Bin: {0}", "Introuvable dans la Corbeille : {0}",
            "No se encuentra en la Papelera de reciclaje: {0}", "Не найдено в корзине: {0}");
        A("undo.restorefail", "Restore failed: {0}", "Restauration impossible : {0}", "No se pudo restaurar: {0}",
            "Не удалось восстановить: {0}");

        // pages vides / statut
        A("empty.denied", "Access denied", "Accès refusé", "Acceso denegado", "Доступ запрещён");
        A("empty.denied.body", "You do not have permission to open this folder.", "Vous n'avez pas l'autorisation d'ouvrir ce dossier.",
            "No tiene permiso para abrir esta carpeta.", "У вас нет разрешения на открытие этой папки.");
        A("empty.notfound", "Folder not found", "Dossier introuvable", "Carpeta no encontrada", "Папка не найдена");
        A("empty.notfound.body", "This folder does not exist or is no longer available.",
            "Ce dossier n'existe pas ou n'est plus disponible.", "Esta carpeta no existe o ya no está disponible.",
            "Эта папка не существует или больше недоступна.");
        A("empty.goup", "Go up", "Remonter", "Subir", "Вверх");
        A("empty.failed", "Cannot open this folder", "Impossible d'ouvrir ce dossier", "No se puede abrir esta carpeta",
            "Не удаётся открыть эту папку");
        A("empty.empty", "This folder is empty", "Ce dossier est vide", "Esta carpeta está vacía", "Эта папка пуста");
        A("empty.empty.body", "This folder contains no items.", "Ce dossier ne contient aucun élément.",
            "Esta carpeta no contiene elementos.", "В этой папке нет элементов.");
        A("status.drives.one", "{0} drive", "{0} lecteur", "{0} unidad", "{0} диск");
        A("status.drives.many", "{0} drives", "{0} lecteurs", "{0} unidades", "{0} дисков");
        A("status.drives.many.few", "{0} drives", null, null, "{0} диска");
        A("status.items.one", "{0} item", "{0} élément", "{0} elemento", "{0} элемент");
        A("status.items.many", "{0} items", "{0} éléments", "{0} elementos", "{0} элементов");
        A("status.items.many.few", "{0} items", null, null, "{0} элемента");
        A("status.filtered.one", "{0} of {1} item", "{0} sur {1} élément", "{0} de {1} elemento", "{0} из {1} элемента");
        A("status.filtered.many", "{0} of {1} items", "{0} sur {1} éléments", "{0} de {1} elementos", "{0} из {1} элементов");
        A("status.selected.one", "{0} selected", "{0} sélectionné", "{0} seleccionado", "выбран {0}");
        A("status.selected.many", "{0} selected", "{0} sélectionnés", "{0} seleccionados", "выбрано {0}");
        A("status.searching", "Searching…", "Recherche en cours…", "Buscando…", "Идёт поиск…");
        A("notice.folder.gone", "Folder deleted or renamed: back to the parent folder",
            "Dossier supprimé ou renommé : retour au dossier parent",
            "Carpeta eliminada o renombrada: volviendo a la carpeta superior",
            "Папка удалена или переименована: переход в родительскую папку");
        A("addr.notfound", "Path not found: {0}", "Chemin introuvable : {0}", "Ruta no encontrada: {0}", "Путь не найден: {0}");

        // barre latérale / Ce PC
        A("sb.quick", "Quick access", "Accès rapide", "Acceso rápido", "Быстрый доступ");
        A("sb.drives", "Drives", "Lecteurs", "Unidades", "Диски");
        A("sb.desktop", "Desktop", "Bureau", "Escritorio", "Рабочий стол");
        A("sb.documents", "Documents", "Documents", "Documentos", "Документы");
        A("sb.downloads", "Downloads", "Téléchargements", "Descargas", "Загрузки");
        A("sb.pictures", "Pictures", "Images", "Imágenes", "Изображения");
        A("sb.music", "Music", "Musique", "Música", "Музыка");
        A("sb.videos", "Videos", "Vidéos", "Vídeos", "Видео");
        A("sb.recycle", "Recycle Bin", "Corbeille", "Papelera de reciclaje", "Корзина");
        A("cx.settings", "Settings", "Paramètres", "Configuración", "Параметры");
        A("set.open", "Open in", "Ouvrir dans", "Abrir en", "Открывать в");
        A("set.custom", "Choose folder...", "Choisir un dossier...", "Elegir carpeta...", "Выбрать папку...");
        A("set.custom.title", "Folder to open at startup", "Dossier à ouvrir au démarrage", "Carpeta que se abre al iniciar",
            "Папка при запуске");
        A("set.hidden", "Show hidden files", "Afficher les fichiers cachés", "Mostrar archivos ocultos", "Показывать скрытые файлы");
        A("set.close", "Close", "Fermer", "Cerrar", "Закрыть");
        A("sb.hint", "Right-click an item: Pin to Quick access", "Clic droit sur un élément : Épingler dans Accès rapide",
            "Clic derecho en un elemento: Anclar a Acceso rápido", "Правый щелчок по элементу: закрепить в быстром доступе");
        A("sb.missing", "Not found: {0}", "Introuvable : {0}", "No encontrado: {0}", "Не найдено: {0}");
        A("sb.removeshortcut", "Remove shortcut", "Retirer le raccourci", "Quitar acceso directo", "Удалить ярлык");
        A("sb.relocate", "Locate target…", "Retrouver la cible…", "Buscar destino…", "Найти цель…");
        A("sb.relocate.title", "Locate the target of “{0}”", "Retrouver la cible de « {0} »", "Buscar el destino de «{0}»",
            "Найти цель «{0}»");
        A("sb.moveup", "Move up", "Monter", "Subir", "Выше");
        A("sb.movedown", "Move down", "Descendre", "Bajar", "Ниже");
        A("sb.renamelabel", "Rename label", "Renommer le libellé", "Cambiar nombre de la etiqueta", "Переименовать подпись");
        A("sb.removequick", "Remove from Quick access", "Retirer de l'Accès rapide", "Quitar de Acceso rápido",
            "Удалить из быстрого доступа");
        A("sb.openlocation", "Open location", "Ouvrir l'emplacement", "Abrir ubicación", "Открыть расположение");
        A("drive.local", "Local Disk", "Disque local", "Disco local", "Локальный диск");
        A("drive.removable", "Removable device", "Périphérique amovible", "Dispositivo extraíble", "Съёмное устройство");
        A("drive.network", "Network drive", "Lecteur réseau", "Unidad de red", "Сетевой диск");
        A("drive.optical", "Optical drive", "Lecteur optique", "Unidad óptica", "Оптический дисковод");
        A("pc.free", "{0} free of {1}", "{0} libres sur {1}", "{0} disponibles de {1}", "Свободно {0} из {1}");
        A("pc.unavailable", "Not available", "Non disponible", "No disponible", "Недоступно");

        // archives .zip, Corbeille interne, réseau
        A("zip.title", "Archive", "Archive", null, null);
        A("zip.readonly", "Archive: read-only",
            "Archive en lecture seule : extrayez les fichiers pour les modifier", null, null);
        A("zip.opencopy", "Read-only temporary copy",
            "Copie temporaire en lecture seule : les modifications ne vont pas dans l'archive", null, null);
        A("zip.extractall", "Extract all…", "Extraire tout…", null, null);
        A("zip.extracthere", "Extract here", "Extraire ici", null, null);
        A("zip.extractsel", "Extract selection here", "Extraire la sélection ici", null, null);
        A("zip.compress", "Compress to .zip", "Compresser en .zip", null, null);
        A("zip.reading", "Reading the archive…", "Lecture de l'archive…", null, null);
        A("zip.extracting", "Extracting…", "Extraction…", null, null);
        A("zip.compressing", "Compressing…", "Compression…", null, null);
        A("zip.cancelled", "Cancelled", "Opération annulée", null, null);
        A("zip.done", "{0} file(s) extracted", "{0} fichier(s) extrait(s)", null, null);
        A("zip.done.partial", "{0} extracted, {1} refused", "{0} fichier(s) extrait(s), {1} refusé(s)", null, null);
        A("zip.rejected", "Read-only archive: {0} dangerous item(s) hidden",
            "Archive en lecture seule : {0} élément(s) au nom dangereux ignoré(s)", null, null);
        A("zip.bomb.title", "Unusually large archive", "Archive anormalement volumineuse", null, null);
        A("zip.bomb", "{0} items, {1} once extracted. It may be a decompression bomb. Continue only if you trust its origin.",
            "{0} éléments, {1} une fois extraits. Il peut s'agir d'une bombe de décompression. " +
            "Continuez seulement si vous faites confiance à sa provenance.", null, null);
        A("zip.bomb.confirm", "Extract anyway", "Extraire quand même", null, null);
        A("zip.conflict", "“{0}” already exists.", "« {0} » existe déjà.", null, null);
        A("zip.conflict.all", "Apply to all", "Appliquer à tous les conflits", null, null);
        A("zip.replace", "Replace", "Remplacer", null, null);
        A("zip.skip", "Skip", "Ignorer", null, null);
        A("zip.keepboth", "Keep both", "Conserver les deux", null, null);
        A("zip.missing", "The archive no longer exists.", "L'archive est introuvable.", null, null);
        A("zip.startfail", "Cannot open the archive: {0}", "Impossible d'ouvrir l'archive : {0}", null, null);
        A("zip.nozone", "The Internet mark could not be kept: the file was not opened. Extract it first.",
            "La marque « provenant d'Internet » n'a pas pu être conservée : le fichier n'a pas été ouvert.", null, null);
        A("zip.dragtoobig", "Too large to drag: copy or extract instead",
            "Trop volumineux pour un glisser : utilisez Copier ou Extraire", null, null);
        A("zip.err.corrupt", "This archive is damaged or uses an unsupported format.",
            "Cette archive est abîmée ou utilise un format non pris en charge.", null, null);
        A("zip.err.encrypted", "This archive is password protected, which Files cannot open.",
            "Cette archive est protégée par mot de passe : Fichiers ne sait pas l'ouvrir.", null, null);
        A("zip.err.toomany", "This archive holds too many items.", "Cette archive contient trop d'éléments.", null, null);
        A("zip.err.space", "Not enough free space.", "Espace disque insuffisant.", null, null);
        A("zip.err.unsafe", "Unsafe content refused.", "Contenu dangereux refusé.", null, null);
        A("bin.restore", "Restore", "Restaurer", null, null);
        A("bin.delete", "Delete permanently", "Supprimer définitivement", null, null);
        A("bin.empty", "Empty Recycle Bin", "Vider la Corbeille", null, null);
        A("bin.empty.ask", "All items in the Recycle Bin will be permanently deleted.",
            "Tous les éléments de la Corbeille seront supprimés définitivement.", null, null);
        A("bin.restorefirst", "Restore the item first", "Élément dans la Corbeille : restaurez-le d'abord", null, null);
        A("bin.failed", "{0} item(s) could not be processed",
            "{0} élément(s) impossible(s) à traiter (emplacement d'origine occupé ou accès refusé)", null, null);
        A("unc.timeout", "The server is not responding.", "Le serveur ne répond pas.", null, null);
    }
}
