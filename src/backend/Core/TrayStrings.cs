// language: C# 12, file: TrayStrings.cs, target: Windows 11 / .NET 8, textes du menu de la zone de notification (fr, en, es, ru ; langue de RescueLanguage)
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
        ["taskbarRestore"] = new[] { "Rétablir la barre Windows", "Restore the Windows taskbar", "Restaurar la barra de Windows", "Вернуть панель задач Windows" },
        ["taskbarHide"] = new[] { "Masquer la barre Windows", "Hide the Windows taskbar", "Ocultar la barra de Windows", "Скрыть панель задач Windows" },
        ["rescue"] = new[] { "Retrouver le Bureau organisé", "Recover the organised desktop", "Recuperar el escritorio organizado", "Вернуть упорядоченный рабочий стол" },
        ["quit"] = new[] { "Quitter", "Quit", "Salir", "Выход" },
    };

    internal static string Get(string key)
    {
        int index = RescueLanguage.Effective() switch { "en" => 1, "es" => 2, "ru" => 3, _ => 0 };
        return Table[key][index];
    }
}
