// Touche Windows en plein écran : classement des touches (DockKeyPolicy) et filet de secours contre le menu Démarrer natif.
using System;
using System.Linq;
using PanneauxGlass;
namespace Winlestia.Tests;
public class WindowsDockKeyTests
{
    [Fact]
    public void LoneWindowPressRevealsAndIsConsumed()
    {
        var policy = new DockKeyPolicy();
        Assert.True(policy.Feed(0x5B, false).Consume);
        var up = policy.Feed(0x5B, true);
        Assert.True(up.Consume);
        Assert.True(up.Reveal);
    }

    [Fact]
    public void ChordForwardsWindowKeyAndDoesNotReveal()
    {
        var policy = new DockKeyPolicy();
        policy.Feed(0x5B, false);
        var other = policy.Feed(0x45, false);
        Assert.False(other.Consume);
        Assert.Equal(0x5B, other.Down);
        var up = policy.Feed(0x5B, true);
        Assert.False(up.Reveal);
        Assert.Equal(0x5B, up.Up);
    }

    [Fact]
    public void LastWasChordTracksTheLatestWinPress()
    {
        var policy = new DockKeyPolicy();
        policy.Feed(0x5B, false);
        Assert.False(policy.LastWasChord);
        policy.Feed(0x41, false);
        policy.Feed(0x5B, true);
        Assert.True(policy.LastWasChord);
        policy.Feed(0x5B, false);
        Assert.False(policy.LastWasChord);
    }

    [Fact]
    public void MouseDuringWinIsAChord()
    {
        var policy = new DockKeyPolicy();
        policy.Feed(0x5B, false);
        policy.Mouse();
        var up = policy.Feed(0x5B, true);
        Assert.True(up.Consume);
        Assert.False(up.Reveal);
        Assert.Equal(0, up.Up);
        Assert.True(policy.LastWasChord);
        policy.Feed(0x5B, false);
        Assert.True(policy.Feed(0x5B, true).Reveal);
    }

    [Fact]
    public void MouseWithoutWinChangesNothing()
    {
        var policy = new DockKeyPolicy();
        policy.Mouse();
        policy.Feed(0x5B, false);
        Assert.True(policy.Feed(0x5B, true).Reveal);
    }

    [Fact]
    public void ResetAfterSessionChangeLetsTheNextPressReveal()
    {
        var policy = new DockKeyPolicy();
        policy.Feed(0x5B, false);
        policy.Feed(0x4C, false);
        Assert.Equal(0x5B, policy.Reset());
        policy.Feed(0x5B, false);
        Assert.True(policy.Feed(0x5B, true).Reveal);
    }

    [Fact]
    public void LostReleaseIsDetectedOnTheNextPress()
    {
        var policy = new DockKeyPolicy();
        policy.Feed(0x5B, false, 1000);
        policy.Feed(0x4C, false, 1100);                       // Win+L, relâchement perdu
        Assert.Equal(0x5B, policy.Feed(0x5B, false, 9000).Up);   // la touche rejouée est relâchée
        Assert.True(policy.Feed(0x5B, true, 9050).Reveal);
    }

    [Fact]
    public void AutoRepeatKeepsTheSamePress()
    {
        var policy = new DockKeyPolicy();
        policy.Feed(0x5B, false, 1000);
        for (long t = 2000; t <= 6000; t += 30)
            Assert.Equal(0, policy.Feed(0x5B, false, t).Up);
        Assert.Equal(0x5B, policy.Feed(0x45, false, 6010, _ => false).Down);
    }

    [Theory]
    [InlineData(true, 5_000L)]     // répétée puis muette : relâchement perdu
    [InlineData(false, 2_000L)]    // jamais répétée, touches filtres désactivées : une Win tenue se serait répétée
    public void TypingAfterALostLoneWinDoesNotForwardIt(bool repeated, long gap)
    {
        var policy = new DockKeyPolicy();
        policy.Feed(0x5B, false, 1000);
        if (repeated)
            policy.Feed(0x5B, false, 1500);
        var letter = policy.Feed(0x41, false, 1500 + gap);
        Assert.Equal(0, letter.Down);
        Assert.False(policy.Held);
    }

    [Theory]
    [InlineData(false)]   // touches filtres : aucune répétition
    [InlineData(true)]    // l'autre Win enfoncée puis relâchée : la première ne se répète plus
    public void AWinHeldSilentlyStillChords(bool otherWin)
    {
        var policy = new DockKeyPolicy { FilterKeys = !otherWin };
        policy.Feed(0x5B, false, 1000);
        if (otherWin)
        {
            policy.Feed(0x5B, false, 1500);
            policy.Feed(0x5C, false, 1600);
            policy.Feed(0x5C, true, 1700);
        }
        Assert.Equal(0x5B, policy.Feed(0x45, false, 6000).Down);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReleasingAKeyHeldBeforeWinKeepsWinHeld(bool repeatedFirst)
    {
        var policy = new DockKeyPolicy();
        policy.Feed(0x57, false, 500);                           // W tenue en jeu
        policy.Feed(0x5B, false, 1000);
        if (repeatedFirst)
            policy.Feed(0x5B, false, 1500);
        policy.Feed(0x57, true, 1600);
        Assert.Equal(0x5B, policy.Feed(0x45, false, 6000).Down);
    }

    // Win rejouée à tort (relâchement perdu puis frappe immédiate) : elle se lit enfoncée, la frappe l'abandonne.
    [Fact]
    public void AForwardedWinDoesNotSurviveOrdinaryTyping()
    {
        var policy = new DockKeyPolicy();
        policy.Feed(0x5B, false, 1000);
        Assert.Equal(0x5B, policy.Feed(0x44, false, 1200, _ => true).Down);
        policy.Feed(0x44, true, 1250);
        Assert.Equal(0, policy.Feed(0x52, false, 1400, _ => true).Up);
        Assert.Equal(0x5B, policy.Feed(0x45, false, 1600, _ => true).Up);
        Assert.False(policy.Held);
    }

    [Theory]
    [InlineData(0x25)]   // flèche
    [InlineData(0x31)]   // chiffre
    [InlineData(0x09)]   // Tab
    [InlineData(0x20)]   // Espace (langue de saisie)
    [InlineData(0x54)]   // T (barre des tâches)
    public void AHeldWinKeepsRepeatedShortcuts(byte key)
    {
        var policy = new DockKeyPolicy();
        policy.Feed(0x5B, false, 1000);
        for (long t = 1100; t < 30_000; t += 1000)
        {
            Assert.Equal(0, policy.Feed(key, false, t, _ => true).Up);
            policy.Feed(key, true, t + 50);
        }
        Assert.Equal(0x5B, policy.Feed(0x5B, true, 30_100).Up);
    }

    [Theory]
    [InlineData(1_400L, true)]
    [InlineData(1_600L, false)]
    public void TheLockNeedsARecentWinEvent(long gap, bool expected)
    {
        var policy = new DockKeyPolicy { FilterKeys = true };
        policy.Feed(0x5B, false, 1000, _ => false);
        Assert.Equal(expected, policy.Feed(0x4C, false, 1000 + gap, _ => false).Lock);
    }

    [Fact]
    public void WinPressedRightAfterALostReleaseStillReveals()
    {
        var policy = new DockKeyPolicy();
        policy.Feed(0x5B, false, 1000);                          // relâchement perdu
        for (long t = 1100; t < 9000; t += 300)
            policy.Feed(0x41, false, t);
        policy.Feed(0x5B, false, 9100);
        var up = policy.Feed(0x5B, true, 9150);
        Assert.True(up.Reveal);
        Assert.False(policy.Held);
    }

    [Fact]
    public void AButtonHeldBeforeWinIsNotAChordButAClickDuringIs()
    {
        var policy = new DockKeyPolicy();
        policy.Feed(0x5B, false, buttons: 2);
        Assert.True(policy.Feed(0x5B, true, buttons: 2).Reveal);
        policy.Feed(0x5B, false, buttons: 2);
        Assert.False(policy.Feed(0x5B, true, buttons: 6).Reveal);
    }

    [Fact]
    public void UnlockReleasesOnlyAForwardedWinStillSeenDownAndNotHeld()
    {
        var policy = new DockKeyPolicy();
        Assert.Equal(0, policy.Unlock(_ => true));               // rien n'a été rejoué
        policy.Feed(0x5B, false);
        policy.Feed(0x45, false);
        policy.Reset();                                          // verrouillage
        Assert.Equal(0x5B, policy.Unlock(_ => true));
        Assert.Equal(0, policy.Unlock(_ => true));               // une seule fois
        policy.Feed(0x5B, false);
        policy.Feed(0x45, false);
        Assert.Equal(0, policy.Unlock(_ => true));               // réellement tenue
        policy.Feed(0x5B, true);
        policy.Feed(0x5B, false);
        policy.Feed(0x45, false);
        policy.Reset();
        Assert.Equal(0, policy.Unlock(_ => false));              // le système la voit relâchée
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(0x10, false)]
    [InlineData(0x11, false)]
    [InlineData(0x12, false)]
    public void OnlyPlainWinLAsksForTheLock(int modifier, bool expected)
    {
        var policy = new DockKeyPolicy();
        Func<byte, bool> down = k => k == modifier;
        Assert.False(policy.Feed(0x4C, false, down: down).Lock);    // L sans Win
        policy.Feed(0x5B, false, down: down);
        Assert.Equal(expected, policy.Feed(0x4C, false, down: down).Lock);
        Assert.False(policy.Feed(0x4C, false, down: down).Lock);    // répétition
    }

    [Theory]
    [InlineData(true, 20_000L, true)]     // Win réellement enfoncée : accord conservé
    [InlineData(false, 2_000L, true)]     // silence court : devant une fenêtre élevée l'état se lit à zéro
    [InlineData(false, 20_000L, false)]   // contredite et silencieuse : abandonnée
    public void ForwardedWinFollowsTheRealKeyState(bool down, long gap, bool stillHeld)
    {
        var policy = new DockKeyPolicy();
        policy.Feed(0x5B, false, 1000);
        policy.Feed(0x45, false, 1010);
        policy.Feed(0x41, false, 1010 + gap, _ => down);
        Assert.Equal(stillHeld, policy.Held);
    }

    [Theory]
    [InlineData(0x5B)]
    [InlineData(0x5C)]
    public void ReleaseWithoutAKnownPressIsLeftToWindows(byte win)
    {
        var up = new DockKeyPolicy().Feed(win, true);
        Assert.False(up.Consume);
        Assert.False(up.Reveal);
    }

    [Fact]
    public void ReleaseAfterAStaleChordOpensNothing()
    {
        var policy = new DockKeyPolicy();
        policy.Feed(0x5B, false, 1000);
        policy.Feed(0x25, false, 1100);
        Assert.Equal(0x5B, policy.Feed(0x41, false, 20_000, _ => false).Up);
        var up = policy.Feed(0x5B, true, 20_100);
        Assert.False(up.Consume);
        Assert.False(up.Reveal);
    }

    [Theory]
    [InlineData(0x5B, 0x5C)]
    [InlineData(0x5C, 0x5B)]
    public void BothWinKeysRevealOnceAtTheLastRelease(byte first, byte second)
    {
        foreach (bool reverse in new[] { false, true })
        {
            var policy = new DockKeyPolicy();
            policy.Feed(first, false);
            policy.Feed(second, false);
            Assert.False(policy.Feed(reverse ? second : first, true).Reveal);
            Assert.True(policy.Feed(reverse ? first : second, true).Reveal);
        }
    }

    [Fact]
    public void ChordForwardsTheWinKeyStillHeld()
    {
        var policy = new DockKeyPolicy();
        policy.Feed(0x5B, false);
        policy.Feed(0x5C, false);
        policy.Feed(0x5B, true);
        Assert.Equal(0x5C, policy.Feed(0x45, false).Down);
        Assert.Equal(0x5C, policy.Feed(0x5C, true).Up);
    }

    // Toutes les suites courtes, avec ou sans répétition clavier (touches filtres), relâchements perdus et silences compris.
    // `windows` : ce que Windows croit enfoncé. Sans anomalie (relâchement perdu, remise à zéro, silence ambigu), les règles
    // exactes sont exigées ; toujours, aucune touche Win ne reste enfoncée et le clavier se rétablit.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GeneratedSequencesNeverStickAWinKeyNorRevealWrongly(bool repeats)
    {
        const int Length = 6, Events = 11;
        var steps = new int[Length];
        for (int n = 0; n < Math.Pow(Events, Length); n++)
        {
            for (int i = 0, rest = n; i < Length; i++, rest /= Events)
                steps[i] = rest % Events;
            Run(steps, repeats);
        }

        static void Run(int[] steps, bool repeats)
        {
            // Sans répétition clavier : touches filtres, comme le signale Windows.
            var policy = new DockKeyPolicy { FilterKeys = !repeats };
            var physical = new System.Collections.Generic.HashSet<byte>();
            var known = new System.Collections.Generic.HashSet<byte>();    // appuis vus depuis la dernière remise à zéro
            var windows = new System.Collections.Generic.HashSet<byte>();
            bool chord = false, anomaly = false;
            byte last = 0;                                                 // dernière touche enfoncée : seule répétée
            long now = 1000, seen = 1000;
            void Feed(byte key, bool up)
            {
                bool win = key is 0x5B or 0x5C, was = known.Contains(key);
                now += 10;
                // Silences que rien ne permet de trancher : la politique peut abandonner une Win réellement tenue.
                if (!up && physical.Any(k => k is 0x5B or 0x5C && k != key)
                    && now - seen > (win ? DockKeyPolicy.RepeatStopMs : DockKeyPolicy.ChordStaleMs))
                    anomaly = true;
                seen = now;
                var r = policy.Feed(key, up, now, _ => false);
                if (r.Down != 0)
                {
                    Check(anomaly || physical.Contains(r.Down), "rejeu d'une touche relâchée");
                    windows.Add(r.Down);
                }
                if (r.Up != 0)
                    windows.Remove(r.Up);
                if (!r.Consume && win)
                {
                    if (up) windows.Remove(key);
                    else windows.Add(key);
                }
                if (!win)
                {
                    chord |= !up && known.Count > 0;
                    Check(anomaly || up || !physical.Any(k => k is 0x5B or 0x5C) || windows.Count > 0, "accord cassé");
                }
                else if (!up)
                {
                    if (known.Count == 0) chord = false;
                    known.Add(key);
                }
                else
                {
                    known.Remove(key);
                    Check(was || (!r.Consume && !r.Reveal), "relâchement inconnu avalé ou révélé");
                    Check(anomaly || r.Reveal == (was && known.Count == 0 && !chord), "révélation");
                }
            }
            void Check(bool ok, string what)
            {
                if (!ok)
                    Assert.Fail(what + " (répétition " + repeats + ") : " + string.Join(",", steps));
            }
            void Press(byte key)
            {
                if (physical.Add(key))
                {
                    last = key;
                    Feed(key, false);
                }
            }
            void Release(byte key)
            {
                if (physical.Remove(key))
                    Feed(key, true);
            }
            foreach (int step in steps)
            {
                switch (step)
                {
                    case 0: Press(0x5B); break;
                    case 1: Press(0x5C); break;
                    case 2: Release(0x5B); break;
                    case 3: Release(0x5C); break;
                    case 4: Press(0x45); break;
                    case 5: Release(0x45); break;
                    case 6:
                        policy.Mouse();
                        chord |= known.Count > 0;
                        break;
                    case 7:       // silence, ou répétitions de la dernière touche enfoncée
                        if (repeats && physical.Contains(last))
                            for (int i = 0; i < 2; i++)
                            {
                                now += i == 0 ? 500 : 2000;     // délai de répétition, puis répétitions espacées
                                Feed(last, false);
                            }
                        else
                            now += 4000;
                        break;
                    case 8: anomaly |= physical.Remove(0x5B); break;       // relâchements perdus
                    case 9: anomaly |= physical.Remove(0x5C); break;
                    case 10:
                        byte release = policy.Reset();
                        if (release != 0) windows.Remove(release);
                        known.Clear();
                        anomaly = true;
                        break;
                }
            }
            Release(0x5B);
            Release(0x5C);
            Release(0x45);
            if (!anomaly)
                Check(windows.Count == 0 && !policy.Held, "Win restée enfoncée");
            // Après une anomalie, un appui sur chaque Win suffit à tout libérer, puis un appui seul ouvre de nouveau.
            anomaly = true;
            foreach (byte letter in new byte[] { 0x44, 0x52, 0x4D })
            {
                Press(letter);
                Release(letter);
            }
            Check(windows.Count == 0, "Win restée enfoncée après trois lettres");
            now += 20_000;
            foreach (byte key in new byte[] { 0x5B, 0x5C })
            {
                Press(key);
                Release(key);
            }
            Check(windows.Count == 0, "Win restée enfoncée après rétablissement");
            anomaly = false;
            known.Clear();
            now += 20_000;
            Press(0x5B);
            Release(0x5B);
            Check(!policy.Held && windows.Count == 0, "politique non rétablie");
        }
    }

    [Fact]
    public void BackstopRespectsAPressLeftToWindows() =>
        Assert.False(StartBackstop.ShouldDismiss(true, 200, "StartMenuExperienceHost.exe", passed: true));

    [Theory]
    [InlineData(0L, 100L, false)]
    [InlineData(1000L, 1000L, true)]
    [InlineData(1000L, 5999L, true)]
    [InlineData(1000L, 6000L, false)]
    public void InterfaceIsResponsiveOnlyWithARecentSignOfLife(long seen, long now, bool expected) =>
        Assert.Equal(expected, QtShellBridge.Responsive(seen, now));

    [Fact]
    public void FrozenCounterEndsTheSignOfLife() => BridgeHandlerTests.With(r =>
    {
        r.Bridge.NoteInterface(1, Environment.TickCount64);
        Assert.True(r.Bridge.InterfaceResponsive);
        r.Bridge.InterfaceLost();
        Assert.False(r.Bridge.InterfaceResponsive);
        long old = Environment.TickCount64 - 60_000;
        r.Bridge.NoteInterface(2, old);
        r.Bridge.NoteInterface(2, Environment.TickCount64);   // le thread d'interface n'a rien traité depuis
        Assert.False(r.Bridge.InterfaceResponsive);
    });

    [Fact]
    public void BackstopSkipsChords() =>
        Assert.False(StartBackstop.ShouldDismiss(true, 200, "StartMenuExperienceHost.exe", true));

    [Theory]
    [InlineData(@"C:\Windows\SystemApps\Microsoft.Windows.StartMenuExperienceHost_cw5n1h2txyewy\StartMenuExperienceHost.exe", true)]
    [InlineData(@"C:\Windows\SystemApps\ShellExperienceHost_cw5n1h2txyewy\ShellExperienceHost.exe", false)]
    [InlineData(@"C:\Games\game.exe", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void RecognisesStartProcesses(string? process, bool expected) =>
        Assert.Equal(expected, StartBackstop.IsStartProcess(process));

    [Theory]
    [InlineData(true, 200L, "StartMenuExperienceHost.exe", true)]
    [InlineData(true, 1500L, "StartMenuExperienceHost.exe", true)]
    [InlineData(true, 1501L, "StartMenuExperienceHost.exe", false)]
    [InlineData(true, -1L, "StartMenuExperienceHost.exe", false)]
    [InlineData(false, 200L, "StartMenuExperienceHost.exe", false)]
    [InlineData(true, 200L, "game.exe", false)]
    public void BackstopOnlyDismissesStartShortlyAfterWinInFullscreen(bool fullscreen, long since, string process, bool expected) =>
        Assert.Equal(expected, StartBackstop.ShouldDismiss(fullscreen, since, process));
}
