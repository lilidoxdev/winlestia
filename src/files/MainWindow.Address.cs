// MainWindow : barre d'adresse (fil d'Ariane, saisie, résolution du chemin).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using PanneauxGlass;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    // ---- address ---------------------------------------------------------------------------------------------

    void BuildCrumbs(string path)
    {
        WireAddressExtras();
        crumbs.Children.Clear();
        currentCrumb = null;
        if (Places.IsPage(path) || VirtualFolders.IsRecycle(path))
        {
            var pcb = UI.Flat(PlaceLabel(path), 30, new CornerRadius(15));
            pcb.Padding = new Thickness(M3.Pad3, 0, M3.Pad3, 0);
            pcb.Foreground = UI.Accent;
            currentCrumb = pcb;
            crumbs.Children.Add(pcb);
            return;
        }
        string root = System.IO.Path.GetPathRoot(path) ?? "";
        var parts = new List<(string label, string target)>();
        if (root.Length > 0)
            parts.Add((root.TrimEnd('\\'), root.EndsWith('\\') ? root : root + "\\"));
        string walk = root;
        foreach (var segment in path.Substring(Math.Min(root.Length, path.Length)).Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            walk = System.IO.Path.Combine(walk, segment);
            parts.Add((segment, walk));
        }
        bool archive = ArchivePath.TrySplit(path, out _, out _);   // le menu des sous-dossiers lit le disque
        for (int i = 0; i < parts.Count; i++)
        {
            var (label, target) = parts[i];
            if (i > 0)
            {
                if (archive)
                {
                    var sep = UI.Glyph("\uE76C", 10);
                    sep.Foreground = UI.Label;
                    crumbs.Children.Add(sep);
                }
                else
                    crumbs.Children.Add(Chevron(parts[i - 1].target, label));
            }
            var b = UI.Flat(label, 30, new CornerRadius(15));
            b.Padding = new Thickness(M3.Pad3, 0, M3.Pad3, 0);
            b.Tag = target;
            b.Click += (_, _) => Active.Go(target);
            crumbs.Children.Add(b);
            if (i < parts.Count - 1)
                continue;
            b.Foreground = UI.Accent;
            currentCrumb = b;
            if (!archive)
                crumbs.Children.Add(Chevron(target, null));
        }
    }

    Button? crumbMore, currentCrumb;

    // Chemin trop long pour la barre : les premiers segments se replient derrière « … », qui les propose en menu ;
    // le dossier courant n'est jamais coupé par la gauche.
    void FitCrumbs()
    {
        double room = crumbScroll.ActualWidth - crumbs.Margin.Left - crumbs.Margin.Right;
        if (crumbMore != null)
            crumbs.Children.Remove(crumbMore);
        double total = 0;
        foreach (UIElement c in crumbs.Children)
        {
            c.Visibility = Visibility.Visible;
            c.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            total += c.DesiredSize.Width;
        }
        if (room <= 0 || total <= room || crumbs.Children.Count < 3)
            return;
        crumbMore ??= MoreCrumbs();
        total += 36;
        for (int i = 0; i + 2 < crumbs.Children.Count && total > room; i += 2)
        {
            total -= crumbs.Children[i].DesiredSize.Width + crumbs.Children[i + 1].DesiredSize.Width;
            crumbs.Children[i].Visibility = crumbs.Children[i + 1].Visibility = Visibility.Collapsed;
        }
        var first = crumbs.Children[0];
        if (first.Visibility == Visibility.Collapsed)
        {
            crumbs.Children.Insert(0, crumbMore);
        }
    }

    void BeginEdit()
    {
        addressBox.Text = VirtualFolders.IsRecycle(Active.Location) ? L.T("sb.recycle") : Active.Location;
        crumbScroll.Visibility = Visibility.Collapsed;
        addressBox.Visibility = Visibility.Visible;
        addressBox.UpdateLayout();
        addressBox.Focus();
        addressBox.SelectAll();
    }

    void EndEdit()
    {
        CloseCompletion();
        if (addressBox.Visibility != Visibility.Visible)
            return;
        addressBox.Visibility = Visibility.Collapsed;
        crumbScroll.Visibility = Visibility.Visible;
    }

    // Les variables d'environnement sont développées, le disque est sondé hors du thread UI. Un chemin inexistant laisse la zone en
    // mode édition avec un message clair.
    enum AddressKind
    {
        Folder,
        File,
        Shell,
        Invalid
    }

    static (AddressKind Kind, string Value) ResolveAddress(string text)
    {
        string value = Environment.ExpandEnvironmentVariables((text ?? "").Trim().Trim('"').Trim());
        if (value.Length == 0)
            return (AddressKind.Invalid, "");
        if (value.Equals(ThisPc.Label, StringComparison.OrdinalIgnoreCase) || value.Equals("This PC", StringComparison.OrdinalIgnoreCase)
            || ThisPc.Is(value))
            return (AddressKind.Folder, ThisPc.Path);
        if (value.Equals(Places.HomeLabel, StringComparison.OrdinalIgnoreCase))
            return (AddressKind.Folder, Places.Home);
        if (value.Equals(Places.NetworkLabel, StringComparison.OrdinalIgnoreCase))
            return (AddressKind.Folder, Places.Network);
        if (value.Equals(Places.LibrariesLabel, StringComparison.OrdinalIgnoreCase))
            return (AddressKind.Folder, Places.Libraries);
        if (value.Equals(L.T("sb.recycle"), StringComparison.OrdinalIgnoreCase))
            return (AddressKind.Folder, VirtualFolders.RecycleId);
        if (value.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) || value.StartsWith("::{", StringComparison.Ordinal))
            return VirtualFolders.ResolveShell(value) is { } known ? (AddressKind.Folder, known) : (AddressKind.Shell, value);
        try
        {
            if (value.Length == 2 && value[1] == ':' && char.IsAsciiLetter(value[0]))
                value += "\\";
            string full = System.IO.Path.GetFullPath(value);
            // Réseau : aucune sonde ici, l'onglet charge avec délai. Archive : le .zip ou un dossier qu'il contient.
            if (VirtualFolders.IsUnc(full))
                return (AddressKind.Folder, full.TrimEnd('\\'));
            if (ArchivePath.TrySplit(full, out var zip, out var inner))
            {
                full = full.TrimEnd('\\');
                if (inner.Length == 0)
                    return (AddressKind.Folder, zip);
                try
                {
                    return (ArchiveListing.Read(zip).HasFolder(inner) ? AddressKind.Folder : AddressKind.File, full);
                }
                catch (ArchiveException) { return (AddressKind.Folder, zip); }
            }
            if (System.IO.Directory.Exists(full))
            {
                string root = System.IO.Path.GetPathRoot(full) ?? "";
                if (full.Length > root.Length)
                    full = full.TrimEnd('\\', '/');
                return (AddressKind.Folder, full);
            }
            if (System.IO.File.Exists(full))
                return (AddressKind.File, full);
            return (AddressKind.Invalid, value);
        }
        catch { return (AddressKind.Invalid, value); }
    }

    async void SubmitAddress(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            EndEdit();
            list.Focus();
            return;
        }
        var tab = Active;
        try
        {
            var (kind, value) = await Task.Run(() => ResolveAddress(text));
            if (kind == AddressKind.Invalid)
            {
                Toast(L.T("addr.notfound", value));
                addressBox.Focus();
                return;
            }
            EndEdit();
            list.Focus();
            if (kind == AddressKind.Folder)
                tab.Go(value);
            else if (kind == AddressKind.File)
                Open(new FileItem(System.IO.Path.GetFileName(value), value, false, 0, DateTime.Now, ""));
            else
                PathRouter.LaunchExplorer(value);
        }
        catch (Exception ex) { App.CrashLog(ex); }
    }

    static string PlaceLabel(string path) => Places.Label(path);

    // ---- historique (clic droit sur précédent / suivant) -------------------------------------------------------

    bool addressExtras;
    void WireAddressExtras()
    {
        if (addressExtras || back == null || forward == null || addressBox == null)
            return;
        addressExtras = true;
        WireHistory(back, true);
        WireHistory(forward, false);
        WireCompletion();
    }

    void WireHistory(Button button, bool past)
    {
        button.PreviewMouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            var tab = Active;
            var entries = tab.History(past);
            if (entries.Count == 0)
                return;
            var menu = entries.Select((h, i) => (NativeMenu.Item?)new NativeMenu.Item((uint)i + 1, PlaceLabel(h.Path).Replace("&", "&&")))
                .ToList();
            uint id = NativeMenu.Show(Hwnd, menu);
            if (id != 0 && id <= entries.Count)
                tab.Jump(entries[(int)id - 1].Offset);
        };
    }

    // ---- complétion des chemins --------------------------------------------------------------------------------

    System.Windows.Controls.Primitives.Popup? completion;
    ListBox? completionList;
    int completionTurn;
    bool completionApplying;

    void WireCompletion()
    {
        completionList = new ListBox
        {
            Focusable = false,
            MaxHeight = 280,
            Background = UI.T(M3Role.SurfaceHigh),
            Foreground = UI.White,
            BorderBrush = UI.Hairline,
            FontFamily = M3.Body,
            FontSize = M3.FontSmall,
            ItemContainerStyle = new Style(typeof(ListBoxItem)) { Setters = { new Setter(UIElement.FocusableProperty, false) } }
        };
        completion = new System.Windows.Controls.Primitives.Popup
        {
            PlacementTarget = addressBox,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            Child = completionList,
            StaysOpen = true
        };
        completionList.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject src && ItemsControl.ContainerFromElement(completionList, src) is ListBoxItem
                {
                    DataContext: string picked
                })
            {
                CloseCompletion();
                SubmitAddress(picked);
            }
        };
        addressBox.TextChanged += (_, _) => Suggest();
        addressBox.PreviewKeyDown += (_, e) =>
        {
            if (completion is not { IsOpen: true })
                return;
            int n = completionList.Items.Count, at = completionList.SelectedIndex;
            if (e.Key is Key.Down or Key.Up)
            {
                completionList.SelectedIndex = e.Key == Key.Down ? Math.Min(n - 1, at + 1) : Math.Max(0, at - 1);
                completionList.ScrollIntoView(completionList.SelectedItem);
                e.Handled = true;
            }
            else if (e.Key == Key.Tab && n > 0)
            {
                addressBox.Text = (string)completionList.Items[Math.Max(0, at)] + "\\";
                addressBox.CaretIndex = addressBox.Text.Length;
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && at >= 0)
            {
                completionApplying = true;
                addressBox.Text = (string)completionList.Items[at];
                completionApplying = false;
                CloseCompletion();              // la touche poursuit vers la validation ordinaire
            }
            else if (e.Key == Key.Escape)
            {
                CloseCompletion();
                e.Handled = true;
            }
        };
    }

    void CloseCompletion()
    {
        completionTurn++;
        if (completion != null)
            completion.IsOpen = false;
    }

    // Sous-dossiers correspondant à la saisie (hors thread UI, au plus 30).
    internal static List<string> Completions(string text)
    {
        var found = new List<string>();
        string value = Environment.ExpandEnvironmentVariables(text.Trim().Trim('"'));
        int cut = value.LastIndexOf('\\');
        if (cut < 2 || value.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            return found;
        try
        {
            var options = new System.IO.EnumerationOptions { IgnoreInaccessible = true };
            foreach (var dir in System.IO.Directory.EnumerateDirectories(value[..(cut + 1)], "*", options))
            {
                if (System.IO.Path.GetFileName(dir).StartsWith(value[(cut + 1)..], StringComparison.CurrentCultureIgnoreCase))
                    found.Add(dir);
                if (found.Count >= 30)
                    break;
            }
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Saisie partielle ou serveur muet : pas de proposition.
        }
        return found;
    }

    async void Suggest()
    {
        if (completionApplying || addressBox.Visibility != Visibility.Visible || !addressBox.IsKeyboardFocusWithin)
            return;
        int turn = ++completionTurn;
        string text = addressBox.Text;
        try
        {
            await Task.Delay(120);
            if (turn != completionTurn)
                return;
            var found = await Task.Run(() => Completions(text));
            if (turn != completionTurn || completion == null)
                return;
            completionList!.ItemsSource = found;
            completion.Width = addressBox.ActualWidth;
            completion.IsOpen = found.Count > 0;
        }
        catch (Exception ex) { App.CrashLog(ex); }
    }

    // Libellés des segments cliquables, de gauche à droite (auto-test).
    // Segments seuls : ni les chevrons, ni le bouton des segments repliés.
    internal List<string> CrumbLabels() => crumbs.Children.OfType<Button>().Select(b => b.Content as string ?? "")
        .Where(t => t is not ("" or "…")).ToList();
}
