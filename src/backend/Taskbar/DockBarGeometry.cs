// C# 12 / DockBarGeometry.cs / calculs purs de la réservation du bord bas (dock en barre fixe) : aucun appel système.
using System;
namespace PanneauxGlass;

internal static class DockBarGeometry
{
    // Marge historique ajoutée à l'épaisseur du cadre pour la bande réservée (px logiques).
    const int FrameMargin = 4;

    // Réservation du cadre sur un bord (px physiques) : épaisseur + marge, mise à l'échelle de l'écran.
    internal static int FrameInset(int thickness, double scale) => (int)Math.Round((thickness + FrameMargin) * scale);

    // Réservation de la barre fixe (px physiques). `logicalHeight` = hauteur logique de la barre, bande du cadre incluse ;
    // 0 ou négatif : pas de barre fixe.
    internal static int BarInset(double logicalHeight, double scale)
        => logicalHeight > 0 && scale > 0 ? Math.Max(1, (int)Math.Round(logicalHeight * scale)) : 0;

    // Réservation finale du bord bas de l'écran du dock : la barre englobe la bande du cadre, donc le maximum et non la somme.
    internal static int BottomInset(bool frameOn, int thickness, double logicalBarHeight, double scale)
        => Math.Max(frameOn ? FrameInset(thickness, scale) : 0, BarInset(logicalBarHeight, scale));

    // Rectangle réservé en bas de `bounds` (limites physiques de l'écran) : pleine largeur, `inset` px de haut, borné à l'écran.
    internal static Native.Rect BottomRect(Native.Rect bounds, int inset)
    {
        int height = Math.Clamp(inset, 0, Math.Max(0, bounds.Bottom - bounds.Top));
        return new Native.Rect { Left = bounds.Left, Top = bounds.Bottom - height, Right = bounds.Right, Bottom = bounds.Bottom };
    }

    // Vrai si la zone de travail `work` exclut bien la bande réservée `reserved` sur `edge` (0 gauche, 1 haut, 2 droite, 3 bas).
    // Faux = Windows a effacé la zone de travail alors que l'appbar est toujours enregistré : il faut renvoyer ABM_SETPOS.
    internal static bool Honoured(uint edge, Native.Rect reserved, Native.Rect work) => edge switch
    {
        0 => work.Left >= reserved.Right,
        1 => work.Top >= reserved.Bottom,
        2 => work.Right <= reserved.Left,
        3 => work.Bottom <= reserved.Top,
        _ => true
    };
}
