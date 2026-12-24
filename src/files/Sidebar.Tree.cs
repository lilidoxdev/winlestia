// Section « Dossiers » de la colonne latérale : arborescence repliable, créée seulement au premier dépliage, qui suit le volet actif.
using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using PanneauxGlass;

namespace WinlestiaFiles;

internal sealed partial class Sidebar
{
    readonly StackPanel treeHost = new();
    Button? treeHeader;
    TextBlock? treeChevron;
    FolderTreeView? tree;
    FolderNode? dropNode;
    string revealed = "";

    internal Action<string>? TreeMenu;
    internal FolderTreeView? Tree => tree;
    internal bool TreeOpen => tree is { Visibility: Visibility.Visible };
    internal bool InTree => tree?.IsKeyboardFocusWithin == true;
    internal void RequestTreeMenu() => tree?.RequestMenu();

    void BuildTree()
    {
        string name = Words.Of("Folders", "Dossiers", "Carpetas", "Папки");
        treeChevron = UI.Glyph("\uE70D", 9);
        treeChevron.Foreground = UI.Label;
        treeChevron.VerticalAlignment = VerticalAlignment.Center;
        treeChevron.Margin = new Thickness(M3.Pad2, 0, 0, 0);
        treeChevron.RenderTransformOrigin = new Point(.5, .5);
        var label = UI.Text(name, 12, UI.Label, true);
        label.VerticalAlignment = VerticalAlignment.Center;
        treeHeader = UI.Flat(new StackPanel { Orientation = Orientation.Horizontal, Children = { label, treeChevron } }, 28,
            new CornerRadius(Metrics.SideRadius));
        treeHeader.HorizontalAlignment = HorizontalAlignment.Left;
        treeHeader.Padding = new Thickness(M3.Pad2, 0, M3.Pad2, 0);
        treeHeader.Margin = new Thickness(16 - M3.Pad2, 14, 0, 2);
        treeHeader.SetResourceReference(FrameworkElement.FocusVisualStyleProperty, "FocusRing");
        treeHeader.Click += (_, _) => SetTree(!TreeOpen);
        treeHost.Children.Add(treeHeader);
        host.Children.Add(treeHost);
        ShowTree(FilesSettings.Data.Tree);
        FoldTree();
    }

    internal void SetTree(bool open)
    {
        FilesSettings.Update(s => s.Tree = open);
        ShowTree(open);
        if (open)   // la section est en bas de la colonne : la montrer dès son dépliage
            treeHost.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => treeHost.BringIntoView());
    }

    void ShowTree(bool open)
    {
        if (open && tree == null)
        {
            tree = new FolderTreeView { Height = Metrics.TreeHeight, ShowHidden = FolderTab.ShowHidden };
            tree.FolderInvoked += p => go(p, false);
            tree.MenuRequested += p => TreeMenu?.Invoke(p);
            treeHost.Children.Add(tree);
        }
        if (tree != null)
            tree.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        treeChevron!.RenderTransform = new RotateTransform(open ? 0 : -90);
        AutomationProperties.SetName(treeHeader!, Words.Of("Folders", "Dossiers", "Carpetas", "Папки") + ", "
            + (open ? Words.Of("expanded", "déplié", "desplegado", "развёрнуто") : Words.Of("collapsed", "replié", "plegado", "свёрнуто")));
        FollowTree();
    }

    // Colonne réduite aux icônes : pas de place pour un arbre.
    void FoldTree() => treeHost.Visibility = Collapsed ? Visibility.Collapsed : Visibility.Visible;

    void FollowTree()
    {
        if (!TreeOpen || current.Length == 0 || revealed == current)
            return;
        revealed = current;
        Reveal(current);
    }

    async void Reveal(string path)
    {
        try
        {
            await tree!.Reveal(path);
        }
        catch (Exception ex) { App.CrashLog(ex); }
    }

    internal async Task RefreshTree()
    {
        if (tree == null)
            return;
        try
        {
            tree.ShowHidden = FolderTab.ShowHidden;
            await tree.Refresh();
            revealed = "";
            FollowTree();
        }
        catch (Exception ex) { App.CrashLog(ex); }
    }
}
