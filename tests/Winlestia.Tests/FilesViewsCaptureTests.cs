// Captures hors écran (liste groupée, arborescence) par réflexion dans Winlestia.Files. Desktop : hors CI.
// Actif seulement si WINLESTIA_CAPTURE_DIR est défini.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Xunit;
namespace Winlestia.Tests;

[Trait("Category", "Desktop")]
public class FilesViewsCaptureTests
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly Assembly Files = Assembly.Load("Winlestia.Files");
    static Type T(string name) => Files.GetType(name, true)!;
    static object Make(string type, params object[] args) => Activator.CreateInstance(T(type), Any, null, args, null)!;
    static object? Call(object target, string name, params object[] args) =>
        (target as Type ?? target.GetType()).GetMethod(name, Any)!.Invoke(target is Type ? null : target, args);

    static void Pump(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    static Window Show(FrameworkElement content, int width, int height)
    {
        var w = new Window { Content = content, Width = width, Height = height, Left = -20000, Top = 0, WindowStyle = WindowStyle.None,
            ShowActivated = false, ShowInTaskbar = false, FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), FontSize = 14 };
        w.Show();
        Pump(300);
        return w;
    }

    static void Save(Window w, string name)
    {
        var root = (FrameworkElement)w.Content;
        var bitmap = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(Environment.GetEnvironmentVariable("WINLESTIA_CAPTURE_DIR")!, name));
        png.Save(stream);
    }

    static IEnumerable<V> Find<V>(DependencyObject from) where V : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            if (child is V v)
                yield return v;
            foreach (var deeper in Find<V>(child))
                yield return deeper;
        }
    }

    static Border Panel(UIElement child)
    {
        var ui = T("PanneauxGlass.UI");
        var panel = (Brush)ui.GetProperty("Panel", Any)!.GetValue(null)!;
        var white = (Brush)ui.GetProperty("White", Any)!.GetValue(null)!;
        var border = new Border { Background = panel, Padding = new Thickness(8), Child = child };
        border.SetValue(System.Windows.Documents.TextElement.ForegroundProperty, white);
        border.Resources["IconFont"] = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        border.Resources["RowH"] = 40.0;
        border.Resources.MergedDictionaries.Add((ResourceDictionary)Call(T("WinlestiaFiles.Styles"), "Load")!);
        return border;
    }

    [Fact]
    public void Captures()
    {
        if (Environment.GetEnvironmentVariable("WINLESTIA_CAPTURE_DIR") is not { Length: > 0 } dir)
            return;
        Directory.CreateDirectory(dir);
        Sta.Run(() =>
        {
            var itemType = T("WinlestiaFiles.FileItem");
            object Item(string name, DateTime date, long size, bool folder) => Make("WinlestiaFiles.FileItem", name, @"C:\demo\" + name,
                folder, size, date, folder ? "Dossier" : "Fichier " + Path.GetExtension(name).TrimStart('.').ToUpperInvariant());
            var now = DateTime.Now;
            var raw = new[]
            {
                Item("Factures 2026", now, 0, true), Item("Projets", now, 0, true),
                    Item("Compte rendu.docx", now.AddMinutes(-30), 48000, false),
                Item("Budget prévisionnel.xlsx", now.AddDays(-1), 131000, false), Item("Notes.txt", now.AddDays(-2), 900, false),
                Item("Maquette accueil.png", now.AddDays(-7), 2300000, false), Item("Bande-annonce.mp4", now.AddDays(-45), 61000000, false),
                Item("Ambiance.mp3", now.AddDays(-55), 5100000, false), Item("Sauvegarde.zip", now.AddDays(-400), 240000000, false),
            };
            Array Typed(IEnumerable<object> items)
            {
                var source = items.ToArray();
                var array = Array.CreateInstance(itemType, source.Length);
                for (int i = 0; i < source.Length; i++)
                    array.SetValue(source[i], i);
                return array;
            }
            string demo = Path.Combine(Environment.GetEnvironmentVariable("WINLESTIA_CAPTURE_DIR")!, "claude-groupes-arbre");
            foreach (
                var sub in new[] { @"Atelier\Factures 2026", @"Atelier\Projets\Site web", @"Atelier\Projets\Identité visuelle",
                    @"Atelier\Photos de vacances" })
                Directory.CreateDirectory(Path.Combine(demo, sub));
            var tree = (FrameworkElement)Make("WinlestiaFiles.FolderTreeView");
            var host = Panel(tree);
            var treeWindow = Show(host, 260, 620);
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var reveal = (System.Threading.Tasks.Task)Call(tree, "Reveal", Path.Combine(demo, @"Atelier\Projets"))!;
            for (int i = 0; i < 100 && !reveal.IsCompleted; i++)
                Pump(100);
            reveal.GetAwaiter().GetResult();
            Pump(500);
            var view2 = Find<TreeView>(tree).Single();
            Assert.Equal("Projets", view2.SelectedItem?.ToString());
            Save(treeWindow, "arborescence.png");
            treeWindow.Close();
            Directory.Delete(demo, true);
        });
    }
}
