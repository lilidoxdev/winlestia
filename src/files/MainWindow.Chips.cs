// Jetons de recherche : suggestions sous le champ quand il a le focus ; un jeton actif est rempli et s'enlève d'un clic.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PanneauxGlass;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    readonly WrapPanel chipsRow = new();
    Border chipsHost = null!;
    Popup chips = null!;

    void BuildChips()
    {
        var hint = UI.Text(Words.Of("Also: size:>5mb, name:report*, content:word, \u2011type:image",
            "Aussi : taille:>5mo, nom:rapport*, contenu:mot, \u2011type:image",
            "También: size:>5mb, name:informe*, content:palabra, \u2011type:image", "Также: size:>5mb, name:отчёт*, content:слово, "
            + "\u2011type:image"),
            M3.FontSmall, UI.Label);
        hint.TextWrapping = TextWrapping.Wrap;
        hint.Margin = new Thickness(M3.Pad1, M3.Pad3, M3.Pad1, 0);
        var body = new StackPanel { Children = { chipsRow, hint } };
        chipsHost = new Border
        {
            Background = UI.T(M3Role.SurfaceHigh),
            BorderBrush = UI.T(M3Role.OutlineVariant),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(M3.Normal),
            Padding = new Thickness(M3.Pad4),
            MinWidth = Metrics.SearchMax,
            MaxWidth = Metrics.SearchMax * 1.3,
            Child = body
        };
        KeyboardNavigation.SetTabNavigation(chipsRow, KeyboardNavigationMode.Continue);
        KeyboardNavigation.SetDirectionalNavigation(chipsRow, KeyboardNavigationMode.Contained);
        chipsHost.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape)
                return;
            ShowFilter(null);
            e.Handled = true;
        };
        chipsHost.IsKeyboardFocusWithinChanged += (_, _) =>
        {
            if (!chipsHost.IsKeyboardFocusWithin && !filterBox.IsKeyboardFocusWithin)
                ShowChips(false);
        };
        chips = new Popup
        {
            PlacementTarget = filterHost,
            Placement = PlacementMode.Custom,
            CustomPopupPlacementCallback = (popup, target, _) =>
                new[] { new CustomPopupPlacement(new Point(target.Width - popup.Width, target.Height + M3.Pad2),
                PopupPrimaryAxis.Horizontal) },
            AllowsTransparency = true,
            StaysOpen = true,
            Child = chipsHost
        };
        Deactivated += (_, _) => ShowChips(false);
        LocationChanged += (_, _) => ShowChips(false);
        SizeChanged += (_, _) => ShowChips(false);
    }

    void ShowChips(bool on)
    {
        if (on && !closed && IsActive)
        {
            PaintChips();
            chips.IsOpen = true;
        }
        else
            chips.IsOpen = false;
    }

    void PaintChips()
    {
        if (chips == null)
            return;
        string? focused = chipsRow.Children.OfType<Button>().FirstOrDefault(b => b.IsKeyboardFocused)?.Tag as string;
        chipsRow.Children.Clear();
        var active = SearchQuery.Parse(filterBox.Text, DateTime.Now).Chips;
        var known = SearchQuery.Suggestions;
        // Les jetons tapés à la main qui ne sont pas proposés viennent d'abord.
        foreach (var chip in active.Where(a => known.All(k => k.Token != a.Token)).Concat(known))
        {
            bool on = active.Any(a => a.Token == chip.Token);
            var button = UI.Flat(chip.Label, 28, new CornerRadius(14));
            button.Tag = chip.Token;
            button.FontSize = M3.FontSmall;
            button.Padding = new Thickness(M3.Pad4, 0, M3.Pad4, 0);
            button.Margin = new Thickness(M3.Pad1 / 2);
            button.Background = UI.T(on ? M3Role.PrimaryContainer : M3Role.SurfaceHighest);
            button.Foreground = on ? UI.T(M3Role.OnPrimaryContainer) : UI.White;
            AutomationProperties.SetName(button, on ? chip.Label + ", " + Words.Of("remove", "retirer", "quitar", "убрать") : chip.Label);
            button.Click += (_, _) => ToggleChip(chip.Token);
            chipsRow.Children.Add(button);
            if (chip.Token == focused)
                button.Focus();
        }
    }

    // Un seul jeton par clé parmi les suggestions de date et de taille ; les types se cumulent (l'un ou l'autre).
    internal void ToggleChip(string token)
    {
        string text = filterBox.Text;
        var active = SearchQuery.Parse(text, DateTime.Now).Chips;
        bool on = active.Any(a => a.Token == token);
        string key = token[..(token.IndexOf(':') + 1)];
        if (on)
            text = SearchQuery.Without(text, token);
        else
        {
            if (key is "date:" or "size:")
                foreach (var other in SearchQuery.Suggestions.Where(s => s.Token.StartsWith(key, StringComparison.Ordinal)))
                    text = SearchQuery.Without(text, other.Token);
            text = (text.TrimEnd() + " " + token).TrimStart();
        }
        filterBox.Text = text.Length == 0 ? "" : text + " ";
        filterBox.CaretIndex = filterBox.Text.Length;
    }
}
