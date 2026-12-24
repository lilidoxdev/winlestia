// Barre de commandes au-dessus de la liste (Nouveau, Couper, Copier, Coller, Renommer, Copier le chemin, Supprimer, Trier, Affichage,
// Annuler) et barre d'état en dessous
// (compteurs, taille de la sélection, actions rapides quand quelque chose est sélectionné). Chaque couleur est un jeton de palette
// vivant ; une commande désactivée utilise le rôle outline (jamais l'opacité).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using PanneauxGlass;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    const int WM_CLIPBOARDUPDATE_CMD = 0x031D;

    // Une commande : icône + libellé facultatif (+ chevron pour les menus). Le Button n'est pas focalisable pour que les raccourcis
    // clavier fonctionnent encore après un clic.
    sealed class Cmd
    {
        internal readonly Button Button; internal readonly TextBlock Label; readonly TextBlock glyph; readonly Func<bool> enabled;
        readonly bool accent, small;
        internal readonly Action Run;
        internal string Name = "";
        internal bool Hot, Down;
        bool on;
        // Commande à bascule : fond discret tant qu'elle est active.
        internal void SetOn(bool value)
        {
            on = value;
            Paint();
        }
        internal Cmd(string glyphCode, string? text, string tip, bool chevron, bool small, bool accent, Action click, Func<bool> enabled)
        {
            this.enabled = enabled;
            this.accent = accent;
            this.small = small;
            Run = click;
            glyph = UI.Glyph(glyphCode, small ? 14 : 16);
            glyph.Width = small ? 18 : 20;
            double height = small ? Metrics.QuickHeight : Metrics.CommandHeight;
            Label = UI.Text(text ?? "", M3.FontSmall);
            Label.Margin = new Thickness(small ? 4 : 6, 0, 0, 0);
            Label.VerticalAlignment = VerticalAlignment.Center;
            Label.TextWrapping = TextWrapping.NoWrap;
            if (text == null)
                Label.Visibility = Visibility.Collapsed;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(glyph);
            row.Children.Add(Label);
            if (chevron)
            {
                var c = UI.Glyph("", 8);
                c.Margin = new Thickness(6, 0, 0, 0);
                c.Tag = "chevron";
                row.Children.Add(c);
            }
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(height / 2));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            border.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(presenter);
            Button = new Button
            {
                Content = row,
                Height = height,
                MinWidth = small ? Metrics.QuickHeight : Metrics.CommandWidth,
                Template = new ControlTemplate(typeof(Button)) { VisualTree = border },
                Background = Brushes.Transparent,
                Foreground = UI.White,
                FontFamily = M3.Body,
                FontSize = M3.FontSmall,
                Focusable = false,
                OverridesDefaultStyle = true,
                ToolTip = tip,
                SnapsToDevicePixels = true
            };
            System.Windows.Automation.AutomationProperties.SetName(Button, text ?? tip);
            ToolTipService.SetShowOnDisabled(Button, true);
            SetCompact(false);
            Button.MouseEnter += (_, _) => { Hot = true; Paint(); };
            Button.MouseLeave += (_, _) => { Hot = false; Down = false; Paint(); };
            Button.PreviewMouseLeftButtonDown += (_, _) => { Down = true; Paint(); };
            Button.PreviewMouseLeftButtonUp += (_, _) => { Down = false; Paint(); };
            Button.Click += (_, _) => click();
            Paint();
        }
        internal void SetCompact(bool compact)
        {
            bool hasText = Label.Text.Length > 0;
            Label.Visibility = hasText && !compact ? Visibility.Visible : Visibility.Collapsed;
            Button.Padding = hasText && !compact ? new Thickness(small ? 8 : 14, 0, small ? 12 : 16, 0) : new Thickness(0);
        }
        internal void Refresh()
        {
            Button.IsEnabled = enabled();
            Paint();
        }
        internal void Paint()
        {
            bool live = Button.IsEnabled;
            // la commande mise en valeur garde un fond plein au repos
            Button.Background = !live ? Brushes.Transparent : accent ? UI.T(M3Role.PrimaryContainer, (byte)(Down ? 200 : Hot ? 230 : 255))
                : Down ? UI.Pressed : Hot ? UI.Hover : on ? UI.T(M3Role.SecondaryContainer) : Brushes.Transparent;
            Button.Cursor = live ? Cursors.Hand : Cursors.Arrow;
            Brush fg = live ? UI.White : UI.T(M3Role.Outline);
            if (live && accent)
                fg = UI.T(M3Role.OnPrimaryContainer);
            glyph.Foreground = fg;
            Label.Foreground = fg;
            if (Button.Content is StackPanel p)
                foreach (var c in p.Children)
                    if (c is TextBlock { Tag: "chevron" } t)
                        t.Foreground = live ? UI.Label : fg;
        }
    }

    readonly List<Cmd> cmds = new();
    Cmd cmdUndo = null!, cmdPaste = null!;
    TextBlock searchHint = null!;

    bool RealFolder => activeView == null || !Places.IsPage(Active.Location);
    int SelCount => list.SelectedItems.Count;

    FrameworkElement CommandBar()
    {
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Cmd Add(Panel host, string g, string? text, string tip, Action a, Func<bool> en, bool chevron = false, bool accent = false,
            string? name = null)
        {
            var c = new Cmd(g, text, tip, chevron, false, accent, a, en) { Name = name ?? text ?? tip };
            System.Windows.Automation.AutomationProperties.SetName(c.Button, c.Name);
            cmds.Add(c);
            host.Children.Add(c.Button);
            return c;
        }
        var create = Add(left, "\uE8F4", L.T("cmd.new"), L.Tip("cmd.newfolder", "Ctrl+Shift+N"), () => Fire(ShowNewMenuAsync),
            () => RealFolder && !InVirtual, true, true);
        create.Button.Margin = new Thickness(0, 0, Metrics.CommandGroupGap, 0);
        var cut = Add(left, "\uE8C6", null, L.Tip("cmd.cut", "Ctrl+X"), () => CopySelected(true), () => RealFolder && SelCount > 0,
            name: L.T("cmd.cut"));
        var copy = Add(left, "\uE8C8", null, L.Tip("cmd.copy", "Ctrl+C"), () => CopySelected(false), () => RealFolder && SelCount > 0,
            name: L.T("cmd.copy"));
        cmdPaste = Add(left, "\uE77F", null, L.Tip("cmd.paste", "Ctrl+V"), () => Fire(() => PasteAsync()),
            () => RealFolder && ClipboardAccess.HasFiles(), name: L.T("cmd.paste"));
        var rename = Add(left, "\uE8AC", null, L.Tip("cmd.rename", "F2"), RenameSelected, () => RealFolder && SelCount > 0,
            name: L.T("cmd.rename"));
        rename.Button.Margin = new Thickness(Metrics.CommandGroupGap, 0, 0, 0);
        var path = Add(left, "\uE71B", null, L.Tip("cmd.copypath", "Ctrl+Shift+C"), () => CopyPaths(Selection()), () => SelCount > 0,
            name: L.T("cmd.copypath"));
        var delete = Add(left, "\uE74D", null, L.Tip("cmd.delete", "Delete"), () => Fire(() => DeleteSelectedAsync(false)),
            () => RealFolder && SelCount > 0, name: L.T("cmd.delete"));
        // Débordement : les commandes qui ne tiennent pas passent dans « … », les moins fréquentes d'abord.
        Cmd[] shown = { cut, copy, cmdPaste, rename, path, delete };
        Cmd[] dropOrder = { path, rename, cmdPaste, cut, copy, delete };
        var overflow = new Cmd("\uE712", null, L.T("cmd.more"), false, false, false, () =>
        {
            var hidden = shown.Where(c => c.Button.Visibility != Visibility.Visible).ToList();
            var items = hidden.Select((c, i) => (NativeMenu.Item?)new NativeMenu.Item((uint)i + 1, c.Name, false, !c.Button.IsEnabled))
                .ToArray();
            var at = Target();
            int id = (int)NativeMenu.Show(Hwnd, items);
            if (id >= 1 && id <= hidden.Count && StillCurrent(at))
                hidden[id - 1].Run();
        }, () => true);
        overflow.Button.Visibility = Visibility.Collapsed;
        left.Children.Add(overflow.Button);

        var sort = Add(right, "\uE8CB", L.T("cmd.sort"), L.T("cmd.sort.tip"), ShowSortMenu, () => RealFolder, true);
        sortButton = sort.Button;
        var views = Add(right, "\uECA5", L.T("view.title"), L.T("cmd.view.tip"), ShowViewMenu, () => RealFolder, true);
        cmdPreview = Add(right, "\uE90D", null, PreviewText.T("pane") + " (" + L.Sc("Alt+P") + ")",
            () => TogglePreview(PreviewMode.Preview),
            () => true, name: PreviewText.T("pane"));
        cmdUndo = Add(right, "\uE7A7", null, L.Tip("cmd.undo", "Ctrl+Z"), () => Fire(() => UndoAsync()),
            () => journal.NextUndo != null, name: L.T("cmd.undo"));
        cmdUndo.Button.Margin = new Thickness(M3.Pad2, 0, 0, 0);

        var grid = new Grid { Height = Metrics.CommandBarHeight, Margin = new Thickness(Metrics.WindowPad, 0, Metrics.WindowPad, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        static double Width(FrameworkElement e)
        {
            e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return e.DesiredSize.Width;
        }
        grid.SizeChanged += (_, e) =>
        {
            double width = e.NewSize.Width;
            create.SetCompact(width < Metrics.NewLabelMin);
            sort.SetCompact(width < Metrics.SortLabelMin);
            views.SetCompact(width < Metrics.SortLabelMin);
            foreach (var c in shown)
                c.Button.Visibility = Visibility.Visible;
            overflow.Button.Visibility = Visibility.Collapsed;
            double room = width - Width(right) - M3.Sp2;
            double used = Width(create.Button) + shown.Sum(c => Width(c.Button));
            if (used > room)
            {
                overflow.Button.Visibility = Visibility.Visible;
                used += Width(overflow.Button);
                foreach (var c in dropOrder)
                {
                    if (used <= room)
                        break;
                    used -= Width(c.Button);
                    c.Button.Visibility = Visibility.Collapsed;
                }
            }
            foreach (var c in quickCmds)
                c.SetCompact(width < Metrics.QuickLabelMin);
        };
        void JournalChanged() => Dispatcher.BeginInvoke(UpdateCommands);
        journal.Changed += JournalChanged;
        Closed += (_, _) => journal.Changed -= JournalChanged;
        Activated += (_, _) => UpdateCommands();
        SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(CmdHook);
        UpdateCommands();
        return grid;
    }

    IntPtr CmdHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE_CMD)
            Dispatcher.BeginInvoke(UpdateCommands);
        return IntPtr.Zero;
    }

    readonly List<Cmd> quickCmds = new();

    internal void UpdateCommands()
    {
        if (closed || cmds.Count == 0)
            return;
        foreach (var c in cmds)
            c.Refresh();
        cmdUndo.Button.ToolTip = journal.NextUndo is { } u ? (u.Irreversible ? L.T("cmd.undo.irreversible", u.Why) : L.T("cmd.undo") + " "
            + u.Label
            + " (" + L.Sc("Ctrl+Z") + ")") : L.T("cmd.undo.nothing", L.Sc("Ctrl+Z"));
        cmdPaste.Button.ToolTip = cmdPaste.Button.IsEnabled ? L.Tip("cmd.paste", "Ctrl+V")
            : L.T("cmd.paste.empty", L.Sc("Ctrl+V"));
    }

    // Action rapide de la ligne d'état du volet.
    internal Button QuickOpen()
    {
        var c = new Cmd("", L.T("cmd.open"), L.Tip("cmd.open.tip", "Enter"), false, true, false, () => OpenSelected(false), () => true);
        quickCmds.Add(c);
        return c.Button;
    }

    void ShowViewMenu()
    {
        var id = NativeMenu.Show(Hwnd, new NativeMenu.Item?[] {
            new(49, ViewName(view), Sub: ViewEntries(40).ToArray()),
            GroupMenu(20),
            new(16, Words.Of("Apply this view to all folders", "Appliquer cet affichage à tous les dossiers",
                "Aplicar esta vista a todas las carpetas",
                "Применить этот вид ко всем папкам"), false, Places.IsPage(Active.Location)),
            new(17, Words.Of("Reset this folder's view", "Rétablir l'affichage de ce dossier", "Restablecer la vista de esta carpeta",
                "Сбросить вид этой папки"), false, !Prefs.Has(Active.Location)), null,
            new(5, L.T("view.comfortable"), !Metrics.Compact), new(6, L.T("view.compact"), Metrics.Compact), null,
            new(11, L.M("view.dual", "F6"), dual),
            new(14, PreviewText.T("pane") + "\t" + L.Sc("Alt+P"), FilesSettings.Data.Preview == "preview"),
            new(15, Words.Of("Details pane", "Volet des détails", "Panel de detalles", "Область сведений") + "\t" + L.Sc("Alt+Shift+P"),
                FilesSettings.Data.Preview == "details"), null,
            new(7, L.T("view.checkboxes"), FilesSettings.Data.CheckBoxes),
            new(8, L.T("view.extensions"), !FilesSettings.Data.HideExtensions),
            new(9, L.M("cmd.invert", "Ctrl+Shift+I")), new(10, L.T("cmd.terminal")), null,
            new(12, L.T("pane.copy"), false, !CanSend), new(13, L.T("pane.move"), false, !CanSend) }, viewIcons);
        if (id >= 40)
            SetView((ViewMode)(id - 40));
        else if (id >= 20)
            RunGroupMenu(id - 20);
        else if (id == 16)
            ApplyViewToAll();
        else if (id == 17)
            ResetFolderView();
        else if (id is 5 or 6)
            SetDensity(id == 6);
        else if (id == 7)
            SetCheckBoxes(!FilesSettings.Data.CheckBoxes);
        else if (id == 8)
            SetHideExtensions(!FilesSettings.Data.HideExtensions);
        else if (id == 9)
            InvertSelection();
        else if (id == 10)
            OpenTerminal(Active.Location);
        else if (id == 11)
            ToggleDual();
        else if (id is 14 or 15)
            TogglePreview(id == 14 ? PreviewMode.Preview : PreviewMode.Details);
        else if (id is 12 or 13)
            Fire(() => SendToOtherAsync(id == 13));
    }

    internal static string FormatBytes(long size) => L.Bytes(size);

    // Le champ de recherche nomme le dossier qu'il parcourt.
    void UpdateSearchHint(string location)
    {
        if (searchHint == null)
            return;
        string name = Places.IsPage(location) ? Places.Label(location)
            : System.IO.Path.GetFileName(location.TrimEnd('\\', '/')) is { Length: > 0 } leaf
            ? leaf : location;
        searchHint.Text = L.T("search.in", name);
    }
}
