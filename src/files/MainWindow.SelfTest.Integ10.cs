// Banc d'intégration : le menu en verre (clavier, sous-menus, fermeture, place, noms d'accessibilité, durée d'ouverture, fuites).
#if WINLESTIA_SELFTEST
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PanneauxGlass;

namespace WinlestiaFiles;

public partial class MainWindow
{
    // Ouvre le vrai menu, joue `script` pendant qu'il est ouvert et rend le choix ; fermé d'office s'il reste ouvert.
    async Task<uint> Drive(IReadOnlyList<NativeMenu.Item?> items, Func<GlassMenu, Task> script, bool keyboard = true,
        IReadOnlyDictionary<uint, string>? icons = null)
    {
        GlassMenu.BenchKeyboard = keyboard;
        var work = Task.CompletedTask;
        _ = Dispatcher.BeginInvoke(() =>
        {
            async Task Play()
            {
                try { await script(GlassMenu.Current!); }
                catch (Exception ex) { App.CrashLog(ex); Check("(10) script", false, ex.Message); }
            }
            work = Play();
        }, DispatcherPriority.ApplicationIdle);
        var guard = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        guard.Tick += (_, _) => { Check("(10) menu resté ouvert", false); GlassMenu.Current?.Close(); guard.Stop(); };
        guard.Start();
        uint id = GlassMenu.Show(Hwnd, items, icons);
        guard.Stop();
        await work;
        return id;
    }

    async Task Integ10()
    {
        await OpenFixture("lot10", "a.txt", "b.txt", "c.txt");
        var client = PointToScreen(new Point(0, 0));
        GlassMenu.BenchAt = PointToScreen(new Point(200, 150));
        var items = new NativeMenu.Item?[]
        {
            new(1, "Ouvrir\tEntrée"), null, new(2, "Copier\tCtrl+C"), new(3, "Couper", Disabled: true),
            new(0, "Trier", Sub: new NativeMenu.Item?[] { new(10, "Nom", true), new(11, "Taille") }), new(4, "Supprimer")
        };
        try
        {
            list.SelectedIndex = 1;
            ActivePane.FocusList();
            await Task.Delay(200);
            var focus = Keyboard.FocusedElement;
            string trail = "";
            uint id = await Drive(items, m =>
            {
                void Go(Key k) { m.Press(k); trail += "/" + m.BenchPath; }
                trail = m.BenchPath;
                foreach (var k in new[] { Key.Down, Key.Up, Key.Up, Key.Home, Key.End, Key.Up, Key.Right, Key.Down, Key.Left, Key.Right,
                    Key.Escape, Key.Right, Key.Down })
                    Go(k);
                Check("(10a) sous-menu ouvert, deux niveaux", m.BenchLevels.Count == 2);
                Check("(10a) le focus reste dans la liste", ReferenceEquals(Keyboard.FocusedElement, focus),
                    Keyboard.FocusedElement?.ToString());
                m.Press(Key.Enter);
                return Task.CompletedTask;
            });
            Check("(10a) flèches, Origine, Fin, Échap et sous-menu",
                trail == "Ouvrir/Copier/Ouvrir/Supprimer/Ouvrir/Supprimer/Trier/Trier > Nom/Trier > Taille"
                + "/Trier/Trier > Nom/Trier/Trier > Nom/Trier > Taille", trail);
            Check("(10a) Entrée rend le choix", id == 11, id.ToString());
            Check("(10a) la sélection n'a pas bougé", list.SelectedIndex == 1 && ReferenceEquals(Keyboard.FocusedElement, focus));

            id = await Drive(items, async m =>
            {
                m.Type('c');
                m.Type('C');
                Check("(10b) une lettre partagée parcourt sans choisir", m.BenchPath == "Couper", m.BenchPath);
                m.Press(Key.Enter);
                await Task.Delay(50);
                Check("(10b) une entrée grisée ne s'exécute pas", GlassMenu.Current == m);
                m.Type('s');
            });
            Check("(10b) une lettre unique choisit", id == 4, id.ToString());
            id = await Drive(items, m => { m.Press(Key.Escape); return Task.CompletedTask; });
            Check("(10b) Échap ferme sans choix", id == 0 && GlassMenu.Current == null);

            // vraies touches, par la file de messages : la fenêtre ne les voit pas, le menu si
            id = await Drive(items, async m =>
            {
                PostMessageW(Hwnd, 0x100, (IntPtr)0x28, (IntPtr)0x01500001);
                PostMessageW(Hwnd, 0x101, (IntPtr)0x28, unchecked((IntPtr)(int)0xC1500001));
                await Task.Delay(120);
                Check("(10c) flèche reçue par le menu seul", m.BenchPath == "Copier"
                    && list.SelectedIndex == 1, m.BenchPath + " " + list.SelectedIndex);
                PostMessageW(Hwnd, 0x100, (IntPtr)0x53, (IntPtr)0x001F0001);
                PostMessageW(Hwnd, 0x101, (IntPtr)0x53, unchecked((IntPtr)(int)0xC01F0001));
            });
            Check("(10c) lettre frappée", id == 4, id.ToString());

            id = await Drive(items, async m =>
            {
                var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount,
                    MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent };
                InputManager.Current.ProcessInput(args);
                await Task.Delay(50);
            });
            Check("(10d) un clic hors du menu le ferme", id == 0);
            id = await Drive(items, async m => { SendMessageW(Hwnd, 0x1F, IntPtr.Zero, IntPtr.Zero); await Task.Delay(50); });
            Check("(10d) WM_CANCELMODE le ferme", id == 0);
            id = await Drive(items, async m => { SendMessageW(Hwnd, 0x1C, IntPtr.Zero, IntPtr.Zero); await Task.Delay(50); });
            Check("(10d) la perte de focus de l'application le ferme", id == 0);

            id = await Drive(items, async m =>
            {
                var copy = m.BenchPeer(0, 2);
                var sort = m.BenchPeer(0, 4);
                Check("(10e) nom, raccourci, type et rang", copy.GetName() == "Copier" && copy.GetAcceleratorKey() == "Ctrl+C"
                    && copy.GetAutomationControlType() == AutomationControlType.MenuItem && copy.GetPositionInSet() == 2
                    && copy.GetSizeOfSet() == 5,
                    $"{copy.GetName()} {copy.GetPositionInSet()}/{copy.GetSizeOfSet()}");
                Check("(10e) entrée grisée annoncée", !m.BenchPeer(0, 3).IsEnabled());
                var expand = (IExpandCollapseProvider)sort.GetPattern(PatternInterface.ExpandCollapse);
                expand.Expand();
                Check("(10e) sous-menu déplié par l'accessibilité", expand.ExpandCollapseState == ExpandCollapseState.Expanded);
                Check("(10e) coche annoncée", m.BenchPeer(1, 0)
                    .GetPattern(PatternInterface.Toggle) is IToggleProvider { ToggleState: ToggleState.On });
                ((IInvokeProvider)copy.GetPattern(PatternInterface.Invoke)).Invoke();
                await Task.Delay(50);
            });
            Check("(10e) Invoke exécute", id == 2, id.ToString());

            // plus haut que l'écran, ouvert dans le coin bas droit : ramené dans la zone de travail, défilant
            var screen = SystemParameters.WorkArea;
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            GlassMenu.BenchAt = new Point(screen.Right * scale - 3, screen.Bottom * scale - 3);
            var tall = Enumerable.Range(1, 120).Select(i => (NativeMenu.Item?)new NativeMenu.Item((uint)i, "Entrée " + i)).ToList();
            tall[119] = new(0, "Dernier", Sub: new NativeMenu.Item?[] { new(300, "Un"), new(301, "Deux") });
            await Drive(tall, async m =>
            {
                m.Press(Key.End);
                await Task.Delay(80);
                Check("(10f) la dernière entrée est visible", m.BenchVisible());
                m.Press(Key.Right);
                var a = m.BenchLevels[0].Area;
                var b = m.BenchLevels[1].Area;
                var limit = new Rect(screen.X * scale - 1, screen.Y * scale - 1, screen.Width * scale + 2, screen.Height * scale + 2);
                Check("(10f) menu et sous-menu dans l'écran", limit.Contains(a) && limit.Contains(b)
                    && b.Left < a.Left, $"{a} {b} dans {limit}");
                m.Close();
            });
            GlassMenu.BenchAt = PointToScreen(new Point(200, 150));

            var font = new Typeface(UI.Glyph("").FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            var missing = !font.TryGetGlyphTypeface(out var glyphs) ? new List<string> { "police" }
                : AllMenuIcons().Where(i => !glyphs.CharacterToGlyphMap.ContainsKey(i[0])).Select(i => ((int)i[0]).ToString("X")).ToList();
            Check("(10g) toutes les icônes existent", missing.Count == 0, string.Join(" ", missing));

            // durée d'ouverture du plus grand de nos menus, puis cent cycles avec sous-menu
            var real = ContextItems(CtxKind.Background, new List<FileItem>());
            int deep = real.FindIndex(i => i?.Sub != null);
            var times = new List<double>();
            string was = Environment.GetEnvironmentVariable("WINLESTIA_FILES_GLASS_SHELL") ?? "";
            string deepWall =
                System.IO.Path.Combine(Environment.GetEnvironmentVariable("WINLESTIA_FILES_WALLDIR")!, "shell-img0-profond-sombre.json");
            if (System.IO.File.Exists(deepWall))
                await Publish(deepWall, integRoot);
            GlassMenu.BenchWork = new Rect(client.X, client.Y, 1600 * scale, 1000 * scale);
            async Task Cycle() => await Drive(real, m =>
            {
                times.Add(GlassMenu.LastOpenMs);
                for (int i = 0; i < real.Take(deep).Count(r => r != null); i++)
                    m.Press(Key.Down);
                m.Press(Key.Right);
                m.Close();
                return Task.CompletedTask;
            }, true, cxIcons);
            for (int i = 0; i < 20; i++)
                await Cycle();
            var before = Snap();
            times.Clear();
            for (int i = 0; i < 100; i++)
                await Cycle();
            await Task.Delay(200);
            var after = Snap();
            times.Sort();
            T($"MEASURE (10h) ouverture : médiane {times[50]:F1} ms, p95 {times[95]:F1} ms, max {times[99]:F1} ms, verre "
                + $"{GlassMenu.BenchGlass}");
            T($"MEASURE (10h) x100 : handles {before.handles}->{after.handles}; gdi {before.gdi}->{after.gdi}; user "
                + $"{before.user}->{after.user}; Mo {before.mb:F0}->{after.mb:F0}");
            Environment.SetEnvironmentVariable("WINLESTIA_FILES_GLASS_SHELL", was);
            GlassBackdrop.PaletteChanged();
            Check("(10h) ouverture sous 50 ms", times[95] < 50, times[95].ToString("F1"));
            Check("(10h) aucune fuite sur cent cycles", after.handles - before.handles < 20 && (int)after.gdi - (int)before.gdi < 10
                && (int)after.user - (int)before.user < 10);
        }
        finally
        {
            GlassMenu.BenchAt = null;
            GlassMenu.BenchWork = null;
            GlassMenu.BenchKeyboard = false;
        }
    }
}
#endif
