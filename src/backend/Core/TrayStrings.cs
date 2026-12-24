// language: C# 12, file: TrayStrings.cs, target: Windows 11 / .NET 8, textes du menu de la zone de notification (fr, en, es, ru ; langue de
// RescueLanguage)
using System.Collections.Generic;
namespace PanneauxGlass;

static class TrayStrings
{
    static readonly Dictionary<string, string[]> Table = new()
    {
        // ordre : fr, en, es, ru
        ["dashboard"] = new[] { "Ouvrir le tableau de bord", "Open dashboard", "Abrir el panel", "Открыть панель" },
        ["settings"] = new[] { "Paramètres de Winlestia", "Winlestia settings", "Ajustes de Winlestia", "Настройки Winlestia" },
        ["controls"] = new[] { "Contrôles Windows", "Windows controls", "Controles de Windows", "Элементы управления Windows" },
        ["taskbarRestore"] = new[] { "Rétablir la barre Windows", "Restore the Windows taskbar", "Restaurar la barra de Windows",
            "Вернуть панель задач Windows" },
        ["taskbarHide"] = new[] { "Masquer la barre Windows", "Hide the Windows taskbar", "Ocultar la barra de Windows",
            "Скрыть панель задач Windows" },
        ["rescue"] = new[] { "Retrouver le Bureau organisé", "Recover the organised desktop", "Recuperar el escritorio organizado",
            "Вернуть упорядоченный рабочий стол" },
        ["quit"] = new[] { "Quitter", "Quit", "Salir", "Выход" },
        ["importBlocked"] = new[]
        {
            "Import impossible : vos préférences actuelles n'ont pas pu être lues. Relancez Winlestia puis réessayez.",
            "Cannot import: your current preferences could not be read. Restart Winlestia and try again.",
            "No se puede importar: no se pudieron leer sus preferencias actuales. Reinicie Winlestia e inténtelo de nuevo.",
            "Импорт невозможен: не удалось прочитать текущие настройки. Перезапустите Winlestia и повторите попытку."
        },
        ["ambiguousName"] = new[]
        {
            "Windows ne peut pas désigner « {0} » sans risque de le confondre avec « {1} ». Rien n'a été modifié.",
            "Windows cannot refer to “{0}” without the risk of confusing it with “{1}”. Nothing was changed.",
            "Windows no puede designar «{0}» sin riesgo de confundirlo con «{1}». No se ha modificado nada.",
            "Windows не может обратиться к «{0}», не рискуя спутать его с «{1}». Ничего не изменено."
        },
        ["zipWithoutLinks"] = new[]
        {
            "Archive ZIP créée. Les liens et les jonctions n'y sont pas.",
            "ZIP archive created. Links and junctions were left out.",
            "Archivo ZIP creado. No incluye los enlaces ni las uniones.",
            "ZIP-архив создан. Ссылки и точки соединения в него не вошли."
        },
        ["preferencesUnreadable"] = new[]
        {
            "Préférences illisibles : une partie des réglages de cette session ne sera pas enregistrée.",
            "Preferences unreadable: some settings from this session will not be saved.",
            "Preferencias ilegibles: parte de los ajustes de esta sesión no se guardará.",
            "Не удаётся прочитать настройки: часть изменений этого сеанса не будет сохранена."
        },
    };

    internal static string Get(string key)
    {
        int index = RescueLanguage.Effective() switch
        {
            "en" => 1,
            "es" => 2,
            "ru" => 3,
            _ => 0
        };
        return Table[key][index];
    }
}
