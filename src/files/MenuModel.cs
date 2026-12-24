// Règles du menu (sans interface) : libellé, raccourci et lettre d'accès, déplacement au clavier, place dans l'écran.
using System;
using System.Collections.Generic;
using System.Windows;

namespace WinlestiaFiles;

internal static class MenuModel
{
    // « &Copier\tCtrl+C » : « && » est une esperluette, un « & » seul désigne la lettre d'accès ; sinon la première lettre du libellé.
    internal static (string Label, string Shortcut, char Key) Split(string text)
    {
        int tab = text.IndexOf('\t');
        string shortcut = tab < 0 ? "" : text[(tab + 1)..];
        string raw = tab < 0 ? text : text[..tab];
        var label = new System.Text.StringBuilder(raw.Length);
        char key = '\0';
        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i] == '&' && i + 1 < raw.Length)
            {
                i++;
                if (raw[i] != '&')
                    key = raw[i];
            }
            label.Append(raw[i]);
        }
        if (key == '\0')
            foreach (char c in label.ToString())
                if (char.IsLetterOrDigit(c))
                {
                    key = c;
                    break;
                }
        return (label.ToString(), shortcut, char.ToUpperInvariant(key));
    }

    // Entrée suivante dans le sens `step`, en boucle ; les séparateurs (clé nulle) sont sautés. -1 : menu vide.
    internal static int Next(IReadOnlyList<char?> keys, int from, int step)
    {
        int n = keys.Count, at = from < 0 ? (step > 0 ? -1 : n) : from;
        for (int i = 0; i < n; i++)
        {
            at = ((at + step) % n + n) % n;
            if (keys[at] != null)
                return at;
        }
        return -1;
    }

    // Entrée atteinte par une lettre : la suivante après `from` ; `Only` : seule à la porter, elle est donc choisie aussitôt.
    internal static (int Index, bool Only) Find(IReadOnlyList<char?> keys, int from, char letter)
    {
        char wanted = char.ToUpperInvariant(letter);
        int found = -1, count = 0, n = keys.Count;
        for (int i = 1; i <= n; i++)
        {
            int at = (from + i + n) % n;
            if (keys[at] != wanted)
                continue;
            count++;
            if (found < 0)
                found = at;
        }
        return (found, count == 1);
    }

    // Menu ouvert en un point : vers la droite et le bas, de l'autre côté s'il déborde, toujours dans la zone de travail.
    internal static Rect Place(Point at, Size size, Rect work)
    {
        double x = at.X + size.Width > work.Right ? at.X - size.Width : at.X, y = at.Y + size.Height > work.Bottom ? at.Y - size.Height
            : at.Y;
        return Inside(new Point(x, y), size, work);
    }

    // Sous-menu : à droite du menu parent, sinon à gauche, première entrée en face de la sienne.
    internal static Rect PlaceSub(Rect parent, double top, Size size, Rect work, double overlap)
    {
        double x = parent.Right - overlap;
        if (x + size.Width > work.Right)
            x = parent.Left - size.Width + overlap;
        return Inside(new Point(x, top), size, work);
    }

    static Rect Inside(Point at, Size size, Rect work)
    {
        double w = Math.Min(size.Width, work.Width), h = Math.Min(size.Height, work.Height);
        return new Rect(Math.Max(work.Left, Math.Min(at.X, work.Right - w)), Math.Max(work.Top, Math.Min(at.Y, work.Bottom - h)), w, h);
    }
}
