// Construction de la liste du volet et gestes de souris : ouverture, sélection, glisser, clic droit.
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
    bool containersLogged;

    // Une seule fois, avant le premier affichage du volet. L'ordre des abonnements à la souris compte : renommage, glisser, rectangle.
    internal void Build(ViewMode mode)
    {
        List.Style = (Style)shell.Resources["ListStyle"];
        List.ItemTemplate = (DataTemplate)shell.Resources["RowTemplate"];
        List.ItemContainerStyle = (Style)shell.Resources["RowStyle"];
        List.SelectionMode = SelectionMode.Extended;
        List.Background = Brushes.Transparent;
        List.BorderThickness = new Thickness(0);
        List.Foreground = UI.White;
        List.FontSize = M3.FontSmall;
        List.Padding = new Thickness(Metrics.WindowPad, 4, 0, M3.Pad3);
        VirtualizingPanel.SetIsVirtualizing(List, true);
        VirtualizingPanel.SetVirtualizationMode(List, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(List, ScrollUnit.Item);
        ScrollViewer.SetCanContentScroll(List, true);
        ScrollViewer.SetVerticalScrollBarVisibility(List, ScrollBarVisibility.Visible);
        ScrollViewer.SetHorizontalScrollBarVisibility(List, ScrollBarVisibility.Disabled);
        List.SelectionChanged += (_, _) => { if (!DropHidden()) UpdateStatus(); };
        if (Perf.Enabled)
            List.ItemContainerGenerator.StatusChanged += (_,
                                                          _) =>
            {
                if (List.ItemContainerGenerator.Status == System.Windows.Controls.Primitives.GeneratorStatus.ContainersGenerated
                && !containersLogged)
                {
                    containersLogged = true;
                    Perf.Mark("first containers generated");
                }
            };
        List.MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left && !FilesSettings.Data.SingleClick
                && !MainWindow.OnCheckBox(e.OriginalSource)
                && e.OriginalSource is DependencyObject source
                && ItemsControl.ContainerFromElement(List, source) is ListBoxItem { DataContext: FileItem item })
            {
                ClickArm++;
                shell.Open(item);
            }
        };
        PreviewMouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control || !ReferenceEquals(Host.Child, ListHost))
                return;
            e.Handled = true;
            Zoom(Math.Sign(e.Delta));
        };
        List.PreviewKeyDown += (_, e) =>
        {
            // L'espace d'un nom tapé ne doit pas cocher l'élément ; une touche de déplacement commence une nouvelle recherche.
            if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None && Typing(e.Timestamp) && !RenameBox.IsKeyboardFocusWithin)
                e.Handled = TypeTo(" ", e.Timestamp);
            else if (e.Key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End or Key.PageUp or Key.PageDown)
                typing.Reset();
        };
        List.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter
                && !RenameBox.IsKeyboardFocusWithin
                && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Control
                && List.SelectedItem != null)
            {
                shell.OpenSelected(Keyboard.Modifiers == ModifierKeys.Control);
                e.Handled = true;
            }
        };

        ListHost = new Grid();
        ListHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Metrics.HeaderHeight) });
        ListHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var header = HeaderRow = Header();
        List.SetValue(Grid.RowProperty, 1);
        ListHost.Children.Add(header);
        ListHost.Children.Add(List);
        BuildFrame();
        ApplyCheckBoxes();
        SetView(mode, false);
        WireGroups();
        WireRename();
        WireDrag();
        WireRubber();
    }

    void OpenClicked(FileItem item)
    {
        if (Shown && !shell.IsGone && Renaming == null && List.SelectedItems.Count == 1 && ReferenceEquals(List.SelectedItem, item))
            shell.Open(item);
    }

    void WireDrag()
    {
        List.PreviewMouseLeftButtonDown += (_, e) =>
        {
            DragItem = null;
            SwallowedPress = null;
            if (e.ClickCount != 1 || Keyboard.Modifiers != ModifierKeys.None || Renaming != null)
                return;
            if (MainWindow.OnCheckBox(e.OriginalSource) || e.OriginalSource is not DependencyObject src
                || ItemsControl.ContainerFromElement(List, src) is not ListBoxItem
                {
                    DataContext: FileItem item
                })
                return;
            DragItem = item;
            DragFrom = e.GetPosition(this);
            // Appuyer dans une multi-sélection doit la conserver (WPF la réduirait à l'appui) : la sélection est tranchée au
            // relâchement si aucun glisser n'a démarré.
            if (List.SelectedItems.Count > 1 && List.SelectedItems.Contains(item))
            {
                SwallowedPress = item;
                e.Handled = true;
                List.Focus();
            }
        };
        List.PreviewMouseDown += (_, _) => typing.Reset();
        // Glisser au bouton droit : même seuil ; relâché sur place, c'est le menu contextuel.
        FileItem? rightItem = null;
        Point rightFrom = default;
        List.PreviewMouseRightButtonDown += (_, e) =>
        {
            rightItem = Renaming == null && e.OriginalSource is DependencyObject src
                && ItemsControl.ContainerFromElement(List, src) is ListBoxItem { DataContext: FileItem item } ? item : null;
            rightFrom = e.GetPosition(this);
        };
        List.PreviewMouseMove += (_, e) =>
        {
            if (rightItem != null)
            {
                var moved = e.GetPosition(this) - rightFrom;
                if (e.RightButton != MouseButtonState.Pressed)
                    rightItem = null;
                else if (Math.Abs(moved.X) >= SystemParameters.MinimumHorizontalDragDistance
                    || Math.Abs(moved.Y) >= SystemParameters.MinimumVerticalDragDistance)
                {
                    rightItem = null;
                    Dispatcher.BeginInvoke(() => shell.StartDrag(this, true), DispatcherPriority.Input);
                }
                return;
            }
            if (DragItem == null)
                return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                DragItem = null;
                SwallowedPress = null;
                return;
            }
            var d = e.GetPosition(this) - DragFrom;
            if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;
            DragItem = null;
            SwallowedPress = null;
            Dispatcher.BeginInvoke(() => shell.StartDrag(this), DispatcherPriority.Input);      // d'abord hors de l'événement d'entrée
        };
        List.PreviewMouseLeftButtonUp += (_, _) =>
        {
            // Simple clic : au relâchement, sur l'élément pressé, et jamais après un glisser ni avec Ctrl ou Maj.
            var opened = FilesSettings.Data.SingleClick && Keyboard.Modifiers == ModifierKeys.None ? DragItem : null;
            if (SwallowedPress != null)
            {
                var item = SwallowedPress;
                List.Select(new[] { item });
            }
            DragItem = null;
            SwallowedPress = null;
            if (opened != null)
                Dispatcher.BeginInvoke(() => OpenClicked(opened), DispatcherPriority.Input);   // après la sélection de la liste
        };
        List.PreviewMouseRightButtonUp += (_, e) =>
        {
            rightItem = null;
            var src = e.OriginalSource as DependencyObject;
            for (var d = src; d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : null)
                if (d is ScrollBar)
                    return;
            e.Handled = true;
            Dispatcher.BeginInvoke(() => shell.ShowContextMenu(src), DispatcherPriority.Input);
        };
    }
}
