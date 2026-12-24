// Échelle des vues : Ctrl+molette passe de Contenu à Très grandes icônes par ces crans.
using System;

namespace WinlestiaFiles;

// L'ordre des quatre premiers est repris par les menus et le banc.
internal enum ViewMode
{
    List, Details, Medium, Large, Huge, Small, Tiles, Content
}

internal static class ViewZoom
{
    internal const int Medium = 68, Large = 104, Huge = 232;
    internal static readonly string[] Keys = { "list", "details", "medium", "large", "huge", "small", "tiles", "content" };

    static readonly (ViewMode Mode, int Icon)[] steps =
    {
        (ViewMode.Content, 0), (ViewMode.Tiles, 0), (ViewMode.Details, 0), (ViewMode.List, 0), (ViewMode.Small, 0),
        (ViewMode.Medium, Medium), (ViewMode.Medium, 86), (ViewMode.Large, Large), (ViewMode.Large, 136), (ViewMode.Huge, 176),
        (ViewMode.Huge, Huge)
    };

    internal static bool IsIcon(ViewMode mode) => mode is ViewMode.Medium or ViewMode.Large or ViewMode.Huge;
    internal static int Standard(ViewMode mode) => mode switch
    {
        ViewMode.Medium => Medium,
        ViewMode.Large => Large,
        ViewMode.Huge => Huge,
        _ => 0
    };

    // Taille d'icône utilisable : celle demandée si c'est un cran de cette vue, sinon la taille normale de la vue.
    internal static int Icon(ViewMode mode, int asked) => Array.IndexOf(steps, (mode, asked)) >= 0 ? asked : Standard(mode);

    internal static (ViewMode Mode, int Icon) Step(ViewMode mode, int icon, int by)
    {
        int at = Array.IndexOf(steps, (mode, Icon(mode, icon)));
        return steps[Math.Clamp(at + by, 0, steps.Length - 1)];
    }

    internal static ViewMode Parse(string? key)
    {
        int i = Array.IndexOf(Keys, (key ?? "").ToLowerInvariant());
        return i < 0 ? ViewMode.Details : (ViewMode)i;
    }
}
