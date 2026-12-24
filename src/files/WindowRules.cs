// Règles pures de la fenêtre (débordement une fois agrandie, suppression définitive, racine de lecteur) : ni fenêtre, ni disque.
using System;
using System.Windows;

namespace WinlestiaFiles;

internal static class WindowRules
{
    // Ce qui dépasse de la zone de travail, en DIP, plafonné : un état transitoire ne doit jamais vider la fenêtre.
    internal static Thickness Overflow(Rect window, Rect work, double dpi)
    {
        double Side(double px) => Math.Clamp(px / dpi, 0, 32);
        return new Thickness(Side(work.Left - window.Left), Side(work.Top - window.Top), Side(window.Right - work.Right),
            Side(window.Bottom - work.Bottom));
    }

    // Suppression définitive : Maj appuyé AU CHOIX, et pas seulement resté enfoncé depuis Maj+F10 ou Maj+clic droit.
    internal static bool Permanent(bool releasedSinceOpen, bool downAtChoice) => releasedSinceOpen && downAtChoice;

    internal static bool IsRoot(string path) => path.Length > 0 && string.Equals(System.IO.Path.GetPathRoot(path)?.TrimEnd('\\'),
        path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
}
