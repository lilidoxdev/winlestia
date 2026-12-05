using System;

namespace WinlestiaSetup;

// Calcul pur de l'ajustement de la fenêtre d'installation à la zone de travail d'un moniteur (aucun appel système, testable).
internal readonly record struct FitPlan(double Scale, double WidthDip, double HeightDip, int X, int Y, int WidthPx, int HeightPx);

internal static class FitMath
{
    internal const double DesignW = 1040, DesignH = 680, Margin = 8, MinScale = .3;

    // `work*` : zone de travail en pixels physiques (origine éventuellement négative), `dpi` : DPI du moniteur.
    // Réduction uniforme seulement si le design ne tient pas ; fenêtre centrée dans la zone de travail.
    internal static FitPlan Plan(int workLeft, int workTop, int workRight, int workBottom, uint dpi)
    {
        double k = dpi >= 48 && dpi <= 1000 ? dpi / 96d : 1;
        double wDip = (workRight - workLeft) / k, hDip = (workBottom - workTop) / k;
        double scale = Math.Max(MinScale, Math.Min(1, Math.Min((wDip - Margin) / DesignW, (hDip - Margin) / DesignH)));
        double w = DesignW * scale, h = DesignH * scale;
        int wPx = (int)Math.Round(w * k), hPx = (int)Math.Round(h * k);
        return new FitPlan(scale, w, h, workLeft + (workRight - workLeft - wPx) / 2, workTop + (workBottom - workTop - hPx) / 2, wPx, hPx);
    }
}
