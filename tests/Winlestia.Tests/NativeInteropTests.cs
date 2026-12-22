// C# 12 / Program.cs / Windows 11. Seule la fenêtre de fixture dédiée est modifiée.
using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Text.Json;
using PanneauxGlass;
using Forms = System.Windows.Forms;
namespace Winlestia.Tests;
[Trait("Category", "Desktop")]
public class NativeInteropTests
{
    [Fact]
    public void AllChecks() => Sta.Run(AllChecksSta);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int a, int b, int c, int d);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h, IntPtr r, bool redraw);
    [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr h, IntPtr r);
    static void AllChecksSta()
    {
        Environment.SetEnvironmentVariable("WINLESTIA_DATA_DIR",
            Path.Combine(Path.GetTempPath(), "Winlestia95-data-" + Guid.NewGuid().ToString("N")));
        var asm = typeof(Entry).Assembly;
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        using var fixture = new Forms.Form { Text = "Winlestia 9.5 isolated fixture", Width = 400, Height = 250 };
        fixture.Show();
        fixture.WindowState = Forms.FormWindowState.Maximized;
        Forms.Application.DoEvents();
        System.Threading.Thread.Sleep(200);
        var type = asm.GetType("PanneauxGlass.ScreenFrameReservations");
        var frame = Activator.CreateInstance(type, true);
        try
        {
            type.GetMethod("RoundMaximized", flags).Invoke(frame, new object[] { fixture.Handle });
            IntPtr region = CreateRectRgn(0, 0, 0, 0);
            Assert.True(GetWindowRgn(fixture.Handle, region) > 0, "maximizedFixtureHasRoundedRegion");
            DeleteObject(region);
            SetWindowRgn(fixture.Handle, IntPtr.Zero, true);
            type.GetMethod("RoundMaximized", flags).Invoke(frame, new object[] { fixture.Handle });
            region = CreateRectRgn(0, 0, 0, 0);
            Assert.True(GetWindowRgn(fixture.Handle, region) > 0, "applicationResetRegionIsRepaired");
            DeleteObject(region);
            fixture.WindowState = Forms.FormWindowState.Normal;
            Forms.Application.DoEvents();
            type.GetMethod("RoundMaximized", flags).Invoke(frame, new object[] { fixture.Handle });
            region = CreateRectRgn(0, 0, 0, 0);
            Assert.True(GetWindowRgn(fixture.Handle, region) == 0, "normalFixtureRestoresOriginalRegion");
            DeleteObject(region);
        }
        finally { ((IDisposable)frame).Dispose(); fixture.Close(); }
        var store = asm.GetType("PanneauxGlass.Store");
        var root = Environment.GetEnvironmentVariable("WINLESTIA_DATA_DIR");
        Directory.CreateDirectory(root);
        store.GetField("Root").SetValue(null, root);
        var prefs = (Preferences)store.GetField("State").GetValue(null);
        prefs.TaskbarPins.AddRange(new[] { "a", "b", "c" });
        var bridgeType = asm.GetType("PanneauxGlass.QtShellBridge");
        var bridge = RuntimeHelpers.GetUninitializedObject(bridgeType);
        bridgeType.GetField("dockEntries", flags).SetValue(bridge, new Dictionary<string,
            Entry> { { "a", new Entry { Id = "a", Target = Environment.ProcessPath } } });
        var dockWindowsField = bridgeType.GetField("dockWindows", flags);
        dockWindowsField.SetValue(bridge, Activator.CreateInstance(dockWindowsField.FieldType));
        bridgeType.GetMethod("DockAction", flags).Invoke(bridge,
            new object[] { JsonSerializer.SerializeToElement(new { id = "a", action = "reorder", index = 2 }) });
        Assert.True(string.Join(",", prefs.TaskbarPins) == "b,c,a", "reorderMovesExistingPin");
        var saved = File.ReadAllText(Path.Combine(root, "preferences-glass.json"));
        Assert.True(saved.IndexOf("\"b\"") < saved.IndexOf("\"a\""), "pinOrderSaved");
        var recentType = asm.GetType("PanneauxGlass.DesktopRecents+Recent");
        var orderType = asm.GetType("PanneauxGlass.RecentOrdering");
        var rows = Array.CreateInstance(recentType, 5);
        string[] names = { "ChatGPT", "OpenCode", "Freebuff", "Canada", "ChatGPT" };
        for (int i = 0; i < 5; i++)
            rows.SetValue(Activator.CreateInstance(recentType,
                new object[] { new Entry { Id = names[i], Name = names[i], Target = names[i] }, DateTime.UtcNow.Date.AddMinutes(i) }), i);
        var sorted = (Array)orderType.GetMethod("Sort", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { rows });
        var sortedNames = new List<string>();
        foreach (var row in sorted)
            sortedNames.Add(((Entry)recentType.GetProperty("Entry").GetValue(row)).Name);
        Assert.True(string.Join(",", sortedNames) == "ChatGPT,Canada,Freebuff,OpenCode", "mixedRecentsSortedAndDeduplicated");
        prefs.Theme = "custom";
        prefs.Normalize();
        Assert.True(prefs.Theme == "custom", "customThemeSurvivesReloadNormalization");
        prefs.CustomPalette["primary"] = "#ff315b";
        prefs.CustomGlass = true;
        prefs.CustomGlassOpacity = .21;
        store.GetMethod("Save").Invoke(null, null);
        var customSaved = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(Path.Combine(root, "preferences-glass.json")),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.True(customSaved.CustomPalette["primary"] == "#ff315b" && customSaved.CustomGlass
            && Math.Abs(customSaved.CustomGlassOpacity - .21) < .001, "customPaletteAndGlassPersist");
        var pinned = (Entry)bridgeType.GetMethod("PersistDockEntry", flags).Invoke(bridge,
            new object[] { new Entry { Id = "volatile-catalogue-id", Name = "Fixture", Target = Environment.ProcessPath,
            IconPath = Environment.ProcessPath } });
        prefs.TaskbarPins.Clear();
        prefs.TaskbarPins.Add(pinned.Id);
        store.GetMethod("Save").Invoke(null, null);
        store.GetMethod("Load").Invoke(null, null);
        var reloaded = (Preferences)store.GetField("State").GetValue(null);
        Assert.True(reloaded.TaskbarPins.Count == 1 && reloaded.TaskbarPins[0] == pinned.Id
            && reloaded.Custom.Exists(e => e.Id == pinned.Id && e.Target == Environment.ProcessPath), "dockPinAndMetadataSurviveReload");
        var recycle = asm.GetType("PanneauxGlass.RecycleActions");
        string za = Path.Combine(root, "a"), zb = Path.Combine(root, "b");
        Directory.CreateDirectory(za);
        Directory.CreateDirectory(zb);
        File.WriteAllText(Path.Combine(za, "été.txt"), "one");
        File.WriteAllText(Path.Combine(zb, "été.txt"), "two");
        string zip = Path.Combine(root, "fixture.zip");
        recycle.GetMethod("Zip", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null,
            new object[] { new[] { Path.Combine(za, "été.txt"), Path.Combine(zb, "été.txt") }, zip });
        using (var archive = System.IO.Compression.ZipFile.OpenRead(zip))
        {
            Assert.True(archive.Entries.Count == 2 && archive.Entries[0].FullName != archive.Entries[1].FullName
                && File.ReadAllText(Path.Combine(za, "été.txt")) == "one" && File.ReadAllText(Path.Combine(zb, "été.txt")) == "two",
                "zipMultiFileDuplicateNamesPreservesOriginals");
        }
    }
}
