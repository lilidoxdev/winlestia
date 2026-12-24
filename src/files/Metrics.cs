// Toutes les mesures propres à Winlestia Fichiers (DIP). Les jetons partagés (rayons, espacements, polices) restent dans M3.
namespace WinlestiaFiles;

internal static class Metrics
{
    // ---- coque -----------------------------------------------------------------------------------------------
    internal const double WindowPad = 12, Gap = 12, PanelRadius = 20, FieldHeight = 40;
    internal const double TabRowHeight = 40, TabHeight = 34, NavRowHeight = 52, CaptionHeight = 52;
    internal const double MinWindowWidth = 640, DefaultWidth = 1180, DefaultHeight = 760;
    internal const double SearchMin = 200, SearchMax = 300, SearchRatio = .24;

    // ---- colonne latérale ------------------------------------------------------------------------------------
    internal const double SidebarWidth = 232, SidebarCollapsedWidth = 56, SidebarAutoCollapse = 880;
    internal const double SideRow = 36, SideDriveRow = 54, SideIcon = 36, SideRadius = 12, DriveBar = 4, TreeHeight = 330;

    // ---- barres ----------------------------------------------------------------------------------------------
    internal const double CommandBarHeight = 56, CommandHeight = 36, CommandWidth = 40, CommandGroupGap = 16;
    // Double volet : largeur minimale d'un volet ; en dessous de deux volets et l'espace, seul l'actif est montré.
    internal const double PaneMin = 320, PaneGrip = 48, QuietSelection = 0.45;
    // Volet d'aperçu : largeur toujours laissée au contenu, largeur maximale du volet.
    internal const double PreviewMainMin = 420, PreviewMax = 640;
    internal const double StatusHeight = 40, QuickHeight = 28;
    internal const double NewLabelMin = 430, SortLabelMin = 620, QuickLabelMin = 760;

    // ---- détails ---------------------------------------------------------------------------------------------
    internal const double RowComfortable = 40, RowCompact = 32, HeaderHeight = 40;
    internal const int IconColumn = 48, ScrollWidth = 12;
    internal const double ColLocation = 220, ColModified = 190, ColType = 130, ColSize = 100;
    internal const double ColModifiedNarrow = 172, NarrowList = 660;
    internal const double ColLocationNarrow = 120, NameMin = 200;

    // ---- tuiles et liste (cellule = élément + marge) ---------------------------------------------------------
    internal const double TileMargin = 4, LargeW = 148, LargeH = 180, MediumW = 120, MediumH = 148;
    internal const double SmallW = 232, SmallH = 34, TilesW = 276, TilesH = 84, ContentH = 72;
    internal const double ListW = 268, ListRowComfortable = 40, ListRowCompact = 32;

    // ---- menus -----------------------------------------------------------------------------------------------
    internal const double MenuRow = 30, MenuPad = 5, MenuInset = 10, MenuRadius = 5, MenuIcon = 20, MenuMin = 200, MenuMax = 460;

    // ---- Ce PC -----------------------------------------------------------------------------------------------
    internal const double CardMin = 270, CardMax = 380, CardGap = 12;

    internal static bool Compact;
    internal static double RowHeight => Compact ? RowCompact : RowComfortable;
    internal static double ListRowHeight => Compact ? ListRowCompact : ListRowComfortable;
}
