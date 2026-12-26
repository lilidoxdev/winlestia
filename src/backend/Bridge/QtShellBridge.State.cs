// language: C# 12, file: QtShellBridge.State.cs, target: Windows 11 / .NET 8, état envoyé au frontend
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Devices.Radios;
namespace PanneauxGlass;

internal sealed partial class QtShellBridge
{
    bool shortcutsAnnounced;
    // Au premier état envoyé : un avis pour les raccourcis que Windows vient de refuser, jamais répété pour le même refus.
    // Les champs sont séparés par U+001F : modèle à traduire, puis ses valeurs.
    internal void AnnounceRefusedShortcuts()
    {
        if (shortcutsAnnounced)
            return;
        shortcutsAnnounced = true;
        var refused = owner.Shortcuts.Refused();
        var keys = refused.Select(r => r.Id + ":" + r.Combo).ToList();
        var known = Store.State.WarnedShortcuts ?? new();
        var fresh = refused.Where(r => !known.Contains(r.Id + ":" + r.Combo)).ToArray();
        if (!known.SequenceEqual(keys))
        {
            Store.State.WarnedShortcuts = keys;
            Store.Save();
        }
        if (fresh.Length == 1)
            lateNotice = "Windows a refusé le raccourci « %1 » (%2). Change-le dans les Réglages.\u001f" + fresh[0].Label + "\u001f"
                + fresh[0].Combo;
        else if (fresh.Length > 1)
            lateNotice = "Windows a refusé des raccourcis : %1. Change-les dans les Réglages.\u001f"
                + string.Join(", ", fresh.Select(r => r.Combo));
    }
    object State()
    {
        AnnounceRefusedShortcuts();
        M3.Wallpaper(wallpaper.Monitors, () => owner.SetTheme(Store.State.Theme));
        RefreshTasks();
        var gpu = reading?.Gpus.FirstOrDefault();
        double mem = reading == null || reading.MemoryTotal == 0 ? 0 : 1 - (double)reading.MemoryAvailable / reading.MemoryTotal;
        long total = reading?.Drives.Sum(d => d.Total) ?? 0, free = reading?.Drives.Sum(d => d.Free) ?? 0;
        var uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        var battery = BatteryStatus.Read();
        var visibleApps = Store.Visible().ToList();

        return new
        {
            systemRecent = DesktopRecents.Values,
            wallpapers = wallpaper.Monitors,
            wallpaperRevision = wallpaper.Revision,
            audioMixer = new
            {
                running = mixer.Running,
                ready = mixer.Ready,
                applications = mixer.Applications,
                devices = mixer.Devices
            },
            quickTabs = Store.State.QuickTabs.Select(t => new { id = t.Id, name = t.Name }).ToArray(),
            social = social.Snapshot(),
            bookmarks = bookmarks.Snapshot(),
            link = link.Snapshot(),
            music = music.Snapshot(),
            quick = QuickSnapshot(),
            peripherals = PeripheralsState(),
            @lock = Lock.Snapshot(),
            settings = new
            {
                @lock = Lock.SettingsSnapshot(),
                sensors = SensorsSnapshot(),
                clock = ClockSnapshot(),
                update = UpdateSnapshot(),
                dockBar = Store.State.DockBar.ToArray(),
                dockDrawer = Store.State.DockDrawer.ToArray(),
                recycleFull = RecycleActions.IsFull(),
                dataFolder = Store.DataDir,
                link = new
                {
                    enabled = Store.State.LinkEnabled,
                    deviceName = Store.State.LinkDeviceName,
                    inbox = Store.State.LinkInbox
                },
                music = new
                {
                    enabled = Store.State.MusicEnabled,
                    service = Store.State.MusicService,
                    hasAuddKey = (Store.State.MusicAuddKey ?? "").Length > 0
                },
                version = (System.Reflection
                    .Assembly
                    .GetExecutingAssembly()
                    .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                    .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
                    .FirstOrDefault()?.InformationalVersion
                    ?? "").Split('+')[0],
                accentBorders = Store.State.AccentBorders,
                explorerStatus = explorer.Status,
                explorerTheme = Store.State.ExplorerTheme,
                explorerFolders = Store.State.ExplorerFolders.ToArray(),
                autoTile = Store.State.AutoTile,
                tileExclusions = tiler.Exclusions,
                desktopLogo = Store.State.DesktopLogo,
                osd = Store.State.Osd,
                pill = Store.State.Pill,
                lyrics = Store.State.Lyrics,
                quietFullscreen = Store.State.QuietFullscreen,
                winKeyTarget = PanneauxGlass.WinKeyTarget.Normalize(Store.State.WinKeyTarget),
                altTab = Store.State.AltTab,
                desktopIndicator = Store.State.DesktopIndicator,
                hoverTabs = Store.State.HoverTabs,
                autoCloseOnLeave = Store.State.AutoCloseOnLeave,
                dockDrawerOpen = Store.State.DockDrawerOpen,
                peripheralBattery = Store.State.PeripheralBatteryEnabled,
                activeBorderOnly = Store.State.ActiveBorderOnly,
                reducedEffects = LightRendering,
                customPalette = Store.State.CustomPalette,
                customGlass = Store.State.CustomGlass,
                customGlassOpacity = Store.State.CustomGlassOpacity,
                glassStyle = Store.State.GlassStyle,
                themeMode = Store.State.AutoTheme ? "auto" : Store.State.Theme == "custom" ? "custom" : Store.State.Theme == "shell"
                    ? "light" : "dark",
                screenFrame = Store.State.ScreenFrame,
                topActivationMargin = Store.State.TopActivationMargin,
                dockWidth = Store.State.DockWidth,
                frameThickness = Store.State.FrameThickness,
                pillEdge = Store.State.PillEdge,
                pillPos = Store.State.PillPos,
                glassOpacity = Store.State.GlassOpacity,
                motionScale = EffectiveMotionScale(Store.State.Motion, System.Windows.SystemParameters.ClientAreaAnimation),
                iconSize = Store.State.IconSize,
                autostart = Native.Autostart,
                filesDefaultHandler = Store.State.FilesDefaultHandler,
                filesPreload = Store.State.FilesPreload,
                socialBackground = Store.State.SocialBackground,
                clipboardHistory = Store.State.ClipboardHistory,
                dictationEnabled = Store.State.DictationEnabled,
                dictationKey = Store.State.DictationKey,
                shortcut = GlobalShortcut.Label(Store.State.Shortcut.Modifiers, Store.State.Shortcut.Key),
                paletteShortcut = owner.Keys.PaletteLabel,
                wallpaperShortcut = owner.Keys.WallpaperLabel,
                settingsShortcut = GlobalShortcut.Label(Store.State.SettingsShortcut.Modifiers, Store.State.SettingsShortcut.Key),
                dockVisible = Store.State.DockVisible,
                replaceTaskbar = Store.State.ReplaceTaskbar,
                bookmarksRailVisible = Store.State.BookmarksRailVisible,
                bookmarksIconSize = Store.State.BookmarksIconSize,
                dockScale = Store.State.DockScale,
                uiScalePercent = Store.State.UiScalePercent,
                dockAutoHide = Store.State.DockAutoHide,
                dockFloating = Store.State.DockFloating,
                socialRailVisible = Store.State.SocialRailVisible,
                clipboardImages = Store.State.ClipboardImages,
                clipboardLimit = Store.State.ClipboardLimit,
                shortcuts = owner.Shortcuts.List(),
                shortcutStatus = owner.Shortcuts.Status()
            },
            clipboard = active && page == 6
                ? owner.QtClipboard
                    .Items
                    .Take(80)
                    .Select(c => new { id = c.Id, kind = c.Kind, text = c.Text, image = c.ImagePath, pinned = c.Pinned, at = c.At })
                    .ToArray()
                : Array.Empty<object>(),
            diagnostics = new
            {
                capturingShortcut = CapturingShortcut,
                root = Store.Root,
                frontendEpoch,
                frontendWindowPid,
                launcherPid = frontend?.Id ?? 0,
                cpuSeconds = Process.GetCurrentProcess().TotalProcessorTime.TotalSeconds,
                // Environment : Process.WorkingSet64 relève tous les processus de la machine à chaque instantané.
                workingSet = Environment.WorkingSet
            },
            dark = Store.State.Theme != "shell",
            taskbarEnabled = owner.TaskbarEnabled,
            networkKind = NetworkKindWatcher.Current,
            virtualDesktops = new
            {
                count = VirtualDesktops.Current.Count,
                current = VirtualDesktops.Current.Current,
                names = VirtualDesktops.Current.Names
            },
            fullscreenMonitors = FullscreenWatcher.Current,
            maximizedMonitors = FullscreenWatcher.Maximized,
            winjets = winjets?.Snapshot(),
            location = LocationSnapshot(),
            desktop = new
            {
                explorerEpoch = winjets?.ExplorerEpoch ?? 0
            },
            quiet = Quiet,
            quietForced = QuietPolicy.Label(quietForce),
            performance = new
            {
                cpu = reading?.Cpu,
                cpuTemp = reading?.CpuTemperature,
                cpuTempSource = reading?.CpuTempSource,
                gpu = gpu?.Load,
                gpuTemp = gpu?.Temperature,
                memPercent = mem,
                batteryPerc = battery.percent,
                batteryCharging = battery.charging,
                memUsedKiB = reading == null ? 0 : (reading.MemoryTotal - reading.MemoryAvailable) / 1024d,
                diskPercent = total > 0 ? 1 - (double)free / total : 0,
                diskUsedKiB = (total - free) / 1024d,
                download = reading?.Download,
                upload = reading?.Upload,
                samples = telemetry.Samples,
                sampling = telemetry.Running
            },
            sysInfo = new
            {
                osName = "Windows " + (Environment.OSVersion.Version.Build >= 22000 ? "11" : "10"),
                uptime = $"{(int)uptime.TotalHours} h {uptime.Minutes} min",
                userName = displayUserName.Value
            },
            media = new
            {
                volume = mixer.MediaVolume >= 0 ? Math.Round(mixer.MediaVolume) : 70,
                durationKnown = player?.DurationKnown ?? true,
                rate = player?.Rate ?? 1,
                available = player?.Available ?? false,
                app = player?.App ?? "",
                title = player?.Title ?? "",
                artist = player?.Artist ?? "",
                album = player?.Album ?? "",
                art = player?.Artwork != null ? new Uri(artworkPath).AbsoluteUri : "",
                playing = player?.Playing ?? false,
                position = player?.Position ?? 0,
                duration = player?.Duration ?? 0,
                canToggle = player?.CanToggle ?? false,
                canNext = player?.CanNext ?? false,
                canPrevious = player?.CanPrevious ?? false,
                canSeek = player?.CanSeek ?? false
            },
            controls = new
            {
                volume = sound?.Volume ?? 0,
                muted = sound?.Muted ?? false,
                device = sound?.Device ?? "",
                brightnessAvailable = displays.Any(d => d.Available),
                brightness = displays.FirstOrDefault(d => d.Available)?.Value ?? 0,
                displays = displays.Select(d => new { id = d.Id, name = d.Name, value = d.Value, available = d.Available }).ToArray(),
                wifiOn = connection?.Wifi.On ?? false,
                wifi = wifiVisible ? wifi.Snapshot() : null,
                bluetoothOn = connection?.Bluetooth.On ?? false,
                network = connection?.Network ?? ""
            },
            apps = visibleApps.Select(EntryValue).ToArray(),
            favorites = Store.HomeFavorites().Select(EntryValue).ToArray(),
            recent = Store.RecentEntries().Take(24).Select(EntryValue).ToArray(),
            launchCounts = visibleApps.Select(e => e.Id).Distinct().Where(id => Store.State.LaunchCounts.ContainsKey(id))
                .ToDictionary(id => id, id => Store.State.LaunchCounts[id]),
            websites = Store.State.Websites.Select(w => new { id = w.Id, name = w.Name, icon = w.IconPath }).ToArray(),
            profiles = Store.State.Workspaces.Select(w => new { id = w.Id, name = w.Name }).ToArray(),
            taskbarApps = tasks,
            runningApps = runningApps,
            taskbarStats = taskbarStats,
            trayIcons = TrayState(),
            trayMenu = new
            {
                active = trayMenuActive,
                ends = trayMenuEnds
            },
            icons,
            iconRevision
        };

    }
}
