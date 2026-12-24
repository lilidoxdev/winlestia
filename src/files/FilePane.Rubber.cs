// Rectangle de sélection : glisser depuis une zone vide de la liste sélectionne ce que touche le rectangle, dans toutes les vues (Ctrl
// ajoute à la sélection).
// Le test de collision est de l'arithmétique sur la grille d'éléments (lignes de Cell.H, Cols() colonnes), donc il fonctionne avec la
// virtualisation et ne coûte rien au repos.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PanneauxGlass;

namespace WinlestiaFiles;

internal sealed partial class FilePane
{
    Point rubberFrom;                        // coordonnées du contenu (x, y + pixels défilés)

    void WireRubber()
    {
        RubberBox = new Border
        {
            BorderThickness = new Thickness(1),
            BorderBrush = UI.Accent,
            Background = UI.Tint,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };
        Grid.SetRowSpan(RubberBox, 2);
        System.Windows.Controls.Panel.SetZIndex(RubberBox, 11);
        ListHost.Children.Add(RubberBox);
        List.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (Renaming != null || e.ClickCount != 1 || e.OriginalSource is not DependencyObject src)
                return;
            if (ItemsControl.ContainerFromElement(List, src) is ListBoxItem)
                return;
            for (DependencyObject? d = src; d != null && !ReferenceEquals(d, List);
                d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                ? System.Windows.Media.VisualTreeHelper.GetParent(d) : null)
                if (d is System.Windows.Controls.Primitives.ScrollBar or GroupHeader)
                    return;
            var p = e.GetPosition(List);
            RubberStart(p, (Keyboard.Modifiers & ModifierKeys.Control) != 0);
            List.Focus();
            List.CaptureMouse();
            e.Handled = true;
        };
        List.PreviewMouseMove += (_, e) =>
        {
            if (Rubbing)
            {
                if (e.LeftButton != MouseButtonState.Pressed)
                {
                    List.ReleaseMouseCapture();
                    RubberEnd();
                }
                else
                    RubberMove(e.GetPosition(List));
            }
        };
        List.PreviewMouseLeftButtonUp += (_, _) => { if (Rubbing) { List.ReleaseMouseCapture(); RubberEnd(); } };
        List.LostMouseCapture += (_, _) => { if (Rubbing) RubberEnd(); };
    }

    double ScrolledPixels()
    {
        var sv = ListScroller();
        if (sv == null)
            return 0;
        return Pixels ? sv.VerticalOffset : sv.VerticalOffset * Cell.H;
    }

    // p : position dans les coordonnées propres de la liste (zone visible).
    internal void RubberStart(Point p, bool add)
    {
        Rubbing = true;
        RubberMoved = false;
        RubberAdd = add;
        rubberFrom = new Point(p.X, p.Y + ScrolledPixels());
        RubberBase = add ? List.SelectedItems.Cast<FileItem>().ToHashSet() : new HashSet<FileItem>();
        RubberSet = RubberBase.ToList();
    }

    internal void RubberMove(Point p)
    {
        if (!Rubbing)
            return;
        double top = ScrolledPixels();
        var to = new Point(p.X, p.Y + top);
        if (!RubberMoved && Math.Abs(to.X - rubberFrom.X) < 4 && Math.Abs(to.Y - rubberFrom.Y) < 4)
            return;
        RubberMoved = true;
        double x1 = Math.Min(rubberFrom.X, to.X), x2 = Math.Max(rubberFrom.X, to.X), y1 = Math.Min(rubberFrom.Y, to.Y),
            y2 = Math.Max(rubberFrom.Y, to.Y);
        if (RubberBox != null)
        {
            var host = ListHost;
            double offY = List.TranslatePoint(new Point(0, 0), host).Y;
            RubberBox.Margin = new Thickness(x1, y1 - top + offY, 0, 0);
            RubberBox.Width = Math.Max(1, x2 - x1);
            RubberBox.Height = Math.Max(1, y2 - y1);
            RubberBox.Visibility = Visibility.Visible;
        }
        var hit = RubberHit(x1, y1, x2, y2);
        var next = RubberBase.Union(hit).ToList();
        if (next.Count == RubberSet.Count && next.All(RubberSet.Contains))
            return;
        RubberSet = next;
        List.Select(next);
    }

    internal void RubberEnd()
    {
        if (!Rubbing)
            return;
        Rubbing = false;
        if (RubberBox != null)
            RubberBox.Visibility = Visibility.Collapsed;
        if (!RubberMoved && !RubberAdd)
            List.UnselectAll();      // un simple clic sur un espace vide désélectionne
        UpdateStatus();
    }

    // Éléments touchés par le rectangle (coordonnées du contenu).
    internal List<FileItem> RubberHit(double x1, double y1, double x2, double y2)
    {
        var items = Current.Items;
        var result = new List<FileItem>();
        if (items.Count == 0 || y2 < 0)
            return result;
        double ch = Cell.H, cw = Cell.W;
        int cols = Cols(), r1 = Math.Max(0, (int)(y1 / ch)), r2 = Math.Max(0, (int)(y2 / ch));
        int c1 = 0, c2 = 0;
        if (GridMode)
        {
            c1 = Math.Clamp((int)(x1 / cw), 0, cols - 1);
            c2 = Math.Clamp((int)(x2 / cw), 0, cols - 1);
            if (x2 < 0 || x1 >= cols * cw)
                return result;
        }
        if (Map.On)
        {
            foreach (var (first, last) in Map.Ranges(y1, y2 + 0.01))
                for (int i = first; i <= last && i < items.Count; i++)
                    if (!GridMode || (Map.Cell(i).Col is var c && c >= c1 && c <= c2))
                        result.Add(items[i]);
            return result;
        }
        for (int r = r1; r <= r2; r++)
            for (int c = c1; c <= c2; c++)
            {
                int index = GridMode ? r * cols + c : r;
                if (index >= items.Count)
                    break;
                result.Add(items[index]);
            }
        return result;
    }
}
