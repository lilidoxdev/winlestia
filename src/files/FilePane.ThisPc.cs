// Page "Ce PC" : une carte par lecteur avec une barre utilisé / libre (pinceaux de la palette ; rôle Error au-delà de 90 % utilisé).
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
    // Ce que la page affiche (auto-test) : racine du lecteur, fraction utilisée, barre dans le rôle Error.
    internal readonly List<(string Root, double Used, bool Alert)> ThisPcCards = new();

    static string Gb(long bytes) => L.Gb(bytes);

    FrameworkElement ThisPcPageView()
    {
        if (ThisPcPage == null)
        {
            ThisPcWrap = new WrapPanel { Margin = new Thickness(Metrics.WindowPad + 4, Metrics.WindowPad + 4, 4, 4) };
            ThisPcPage = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = ThisPcWrap,
                Background = Brushes.Transparent,
                Focusable = false
            };
            ThisPcPage.SizeChanged += (_, _) => FitCards();
            WirePageMenu(ThisPcPage);
        }
        FillThisPc();
        return ThisPcPage;
    }

    internal async void FillThisPc()
    {
        int gen = ++ThisPcGeneration;
        try
        {
            var cards = await Task.Run(ThisPc.Read);
            if (gen != ThisPcGeneration || ThisPcWrap == null || shell.IsGone)
                return;
            BuildCards(cards);
        }
        catch (Exception ex) { App.CrashLog(ex); }
    }

    internal void BuildCards(List<ThisPc.DriveCard> cards)
    {
        ThisPcWrap!.Children.Clear();
        ThisPcCards.Clear();
        foreach (var d in cards)
        {
            double used = d.Total > 0 ? 1.0 - d.Free / (double)d.Total : 0;
            bool alert = d.Total > 0 && used > 0.9;
            ThisPcCards.Add((d.Root, used, alert));
            var icon = UI.Symbol("", "", 32);
            icon.Margin = new Thickness(0, 0, M3.Sp4, 0);
            icon.VerticalAlignment = VerticalAlignment.Top;
            icon.Foreground = UI.Accent;
            string name = (d.Label.Length > 0 ? d.Label : d.Kind) + " (" + d.Root.TrimEnd('\\') + ")";
            var title = UI.Text(name, M3.FontSmall, UI.White);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            var bar = new Grid { Height = 6, Margin = new Thickness(0, 10, 0, 8) };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(used, 0.0001), GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(1 - used, 0.0001), GridUnitType.Star) });
            var track = new Border { CornerRadius = new CornerRadius(3), Background = UI.T(M3Role.OnSurface, 36) };
            Grid.SetColumnSpan(track, 2);
            var fill = new Border { CornerRadius = new CornerRadius(3), Background = UI.T(alert ? M3Role.Error : M3Role.Primary) };
            bar.Children.Add(track);
            bar.Children.Add(fill);
            var sub = UI.Text(d.Ready && d.Total > 0 ? L.T("pc.free", Gb(d.Free), Gb(d.Total)) : L.T("pc.unavailable"), 12, UI.Label);
            sub.TextTrimming = TextTrimming.CharacterEllipsis;
            var texts = new StackPanel();
            texts.Children.Add(title);
            texts.Children.Add(bar);
            texts.Children.Add(sub);
            var row = new DockPanel();
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            row.Children.Add(texts);
            var root = d.Root;
            var card = new PageButton(row, name, root)
            {
                Width = Metrics.CardMin,
                Padding = new Thickness(16),
                Margin = new Thickness(0, 0, Metrics.CardGap, Metrics.CardGap)
            };
            card.Open += tab => { if (tab) shell.OpenInNewTab(root); else Current.Go(root); };
            card.Menu += () => shell.ShowContextMenu(null, root);
            ThisPcWrap.Children.Add(card);
        }
        FitCards();
        UpdateStatus();
    }

    // Les cartes se partagent la largeur disponible, entre CardMin et CardMax.
    void FitCards()
    {
        if (ThisPcWrap != null)
            Fit(ThisPcPage, ThisPcWrap, ThisPcWrap.Margin.Left + ThisPcWrap.Margin.Right);
    }

    static void Fit(ScrollViewer? view, WrapPanel cards, double margin = Metrics.WindowPad + 8)
    {
        if (view == null || view.ActualWidth <= 0)
            return;
        double room = view.ActualWidth - margin - Metrics.ScrollWidth;
        int columns = Math.Max(1, (int)(room / (Metrics.CardMin + Metrics.CardGap)));
        double width = Math.Clamp(Math.Floor(room / columns) - Metrics.CardGap, Math.Min(Metrics.CardMin, room - Metrics.CardGap),
            Metrics.CardMax);
        foreach (FrameworkElement card in cards.Children)
            card.Width = width;
    }
}
