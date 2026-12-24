// Renommage sur place et clic lent, dans la liste du volet.
using System;
using System.Collections.Generic;
using System.IO;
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
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetDoubleClickTime();

    void WireRename()
    {
        RenameBox.Template = RenameTemplate();
        RenameBox.Height = double.NaN;
        RenameBox.MinHeight = 28;
        RenameBox.FontSize = M3.FontSmall;
        RenameBox.FontFamily = M3.Body;
        RenameBox.Foreground = UI.White;
        RenameBox.CaretBrush = UI.White;
        RenameBox.Padding = new Thickness(M3.Pad2, 2, M3.Pad2, 2);
        RenameBox.VerticalContentAlignment = VerticalAlignment.Center;
        RenameBox.BorderThickness = new Thickness(2);
        RenameBox.BorderBrush = UI.T(M3Role.Primary);
        RenameBox.Background = UI.T(M3Role.SurfaceHigh);
        RenameBox.TextChanged += (_, _) => ValidateRename();
        RenameBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                MainWindow.Fire(CommitRename);
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CancelRename();
            }
        };
        RenameBox.LostKeyboardFocus += (_, _) => { if (Renaming != null) MainWindow.Fire(CommitRename); };
        RenameError.Margin = new Thickness(M3.Pad2, 2, 0, 0);
        RenameError.Visibility = Visibility.Collapsed;
        RenameError.TextWrapping = TextWrapping.Wrap;
        RenamePanel.Children.Add(RenameBox);
        RenamePanel.Children.Add(RenameError);
        Grid.SetRowSpan(RenamePanel, 2);
        Panel.SetZIndex(RenamePanel, 10);
        ListHost.Children.Add(RenamePanel);
        List.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            if (Renaming != null
            && e.VerticalChange != 0 && !PlaceRename(Renaming))
                CancelRename();
        }));

        List.PreviewMouseLeftButtonDown += (_, e) =>
        {
            ClickArm++;
            Pressed = null;
            if (MainWindow.OnCheckBox(e.OriginalSource) || e.OriginalSource is not DependencyObject src
                || ItemsControl.ContainerFromElement(List, src) is not ListBoxItem
                {
                    DataContext: FileItem item
                })
                return;
            if (e.ClickCount == 1 && Keyboard.Modifiers == ModifierKeys.None)
                Pressed = (item, List.SelectedItems.Count == 1 && ReferenceEquals(List.SelectedItem, item), e.OriginalSource is TextBlock t
                    && t.Text == item.DisplayName);
        };
        List.PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (FilesSettings.Data.SingleClick || Pressed is not { alone: true, onName: true } p || List.SelectedItems.Count != 1
                || !ReferenceEquals(List.SelectedItem,
                p.item))
                return;
            MainWindow.Fire(() => SlowClick(p.item));
        };
        List.PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Middle)
                return;
            if (e.OriginalSource is DependencyObject src && ItemsControl.ContainerFromElement(List, src) is ListBoxItem
                {
                    DataContext: FileItem { IsDir: true } dir
                })
            {
                shell.OpenInNewTab(dir.FullPath);
                e.Handled = true;
            }
        };
    }

    internal void RenameSelected()
    {
        if (List.SelectedItems.Count == 1 && List.SelectedItem is FileItem item)
            BeginRename(item);
        else if (List.SelectedItems.Count > 1)
            shell.BatchRename(new PaneTarget(this, Current, Current.Location, Selection()));
    }

    async Task SlowClick(FileItem item)
    {
        int arm = ++ClickArm;
        // une seule fois ; tout clic / touche / double clic incrémente clickArm et l'annule
        await Task.Delay((int)GetDoubleClickTime() + 120);
        if (arm == ClickArm && Shown && shell.IsActivePane(this) && List.SelectedItems.Count == 1
            && ReferenceEquals(List.SelectedItem, item))
            BeginRename(item);
    }

    static TextBlock? FindText(DependencyObject root, string text)
    {
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(root); i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock t && t.Text == text)
                return t;
            if (FindText(child, text) is { } found)
                return found;
        }
        return null;
    }

    // Calque positionné sur l'étiquette de nom du conteneur réalisé (lignes et tuiles).
    internal bool PlaceRename(FileItem item)
    {
        if (List.ItemContainerGenerator.ContainerFromItem(item) is not ListBoxItem box || FindText(box, item.DisplayName) is not { } label)
            return false;
        var cell = box.TransformToAncestor(ListHost).Transform(new Point(0, 0));
        var text = label.TransformToAncestor(ListHost).Transform(new Point(0, 0));
        if (ViewZoom.IsIcon(View))
        {
            RenamePanel.Margin = new Thickness(cell.X + 4, text.Y - 6, 0, 0);
            RenameBox.Width = box.ActualWidth - 8;
            RenameBox.TextWrapping = TextWrapping.Wrap;
            RenameBox.TextAlignment = TextAlignment.Center;
            RenameBox.MaxHeight = 84;
        }
        else
        {
            RenamePanel.Margin = new Thickness(text.X - 8, cell.Y + Math.Max(0, (box.ActualHeight - 28) / 2), 0, 0);
            RenameBox.Width = Math.Max(label.ActualWidth + 8, 180);
            RenameBox.TextWrapping = TextWrapping.NoWrap;
            RenameBox.TextAlignment = TextAlignment.Left;
            RenameBox.MaxHeight = 28;
        }
        return true;
    }

    internal void BeginRename(FileItem item)
    {
        if (shell.RefuseVirtual())
            return;
        if (Renaming != null)
            CancelRename();
        ClickArm++;
        item = Current.Find(item.FullPath) ?? item;   // une actualisation a pu remplacer la fiche depuis le clic
        Unfold(new[] { item });
        List.ScrollIntoView(item);
        List.UpdateLayout();
        if (!PlaceRename(item))
            return;
        Renaming = item;
        RenameBox.Text = item.Name;
        RenameError.Visibility = Visibility.Collapsed;
        RenameBox.BorderBrush = UI.T(M3Role.Primary);
        RenamePanel.Visibility = Visibility.Visible;
        RenamePanel.UpdateLayout();
        RenameBox.Focus();
        Keyboard.Focus(RenameBox);
        int dot = item.IsDir ? -1 : item.Name.LastIndexOf('.');
        if (dot > 0)
            RenameBox.Select(0, dot);
        else
            RenameBox.SelectAll();
    }

    string? RenameProblem(string name)
    {
        if (name.Length == 0)
            return L.T("rename.empty");
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return L.T("rename.invalidchars", "\\ / : * ? \" < > |");
        if (name.EndsWith('.'))
            return L.T("rename.dot");
        if (Renaming != null && !string.Equals(name, Renaming.Name, StringComparison.OrdinalIgnoreCase)
            && Current.Find(Path.Combine(Current.Location, name)) != null)
            return L.T("rename.exists");
        return null;
    }

    internal bool ValidateRename()
    {
        if (Renaming == null)
            return true;
        string? problem = RenameProblem(RenameBox.Text.Trim());
        // Changer l'extension n'est pas une erreur : on prévient sans bloquer.
        bool warn = problem == null && PaneActions.ExtensionChanged(Renaming.Name, RenameBox.Text.Trim(), Renaming.IsDir);
        RenameError.Text = problem ?? (warn ? L.T("rename.extchanged") : "");
        RenameError.Foreground = problem == null ? UI.White : UI.T(M3Role.Error);
        RenameError.Visibility = RenameError.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        RenameBox.BorderBrush = UI.T(problem == null ? M3Role.Primary : M3Role.Error);
        return problem == null;
    }

    void EndRename()
    {
        Renaming = null;
        RenamePanel.Visibility = Visibility.Collapsed;
        if (RenameBox.IsKeyboardFocusWithin)
            List.Focus();
    }

    internal void CancelRename()
    {
        if (Renaming != null)
            EndRename();
    }

    internal async Task CommitRename()
    {
        var item = Renaming;
        if (item == null)
            return;
        var at = new PaneTarget(this, Current, Current.Location, Selection());
        string name = RenameBox.Text.Trim();
        if (name == item.Name)
        {
            EndRename();
            return;
        }
        if (!ValidateRename())
        {
            if (RenameBox.IsKeyboardFocusWithin)
                return;
            EndRename();
            return;
        }   // invalide + focus perdu : on abandonne l'édition
        EndRename();
        var result = await FileOps.Rename(shell.Hwnd, item.FullPath, name, shell.WatchSet());
        shell.journal.Record(result);
        shell.ApplyResult(result, true, at);
    }

    // Même habillage que la pilule d'adresse mais avec le petit rayon et une bordure de focus primary (ou error).
    static ControlTemplate RenameTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(M3.Small));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        var host = new FrameworkElementFactory(typeof(ScrollViewer)) { Name = "PART_ContentHost" };
        host.SetValue(Control.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        host.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(host);
        return new ControlTemplate(typeof(TextBox)) { VisualTree = border };
    }
}
