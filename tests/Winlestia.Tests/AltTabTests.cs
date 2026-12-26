// Alt+Tab de Winlestia : machine à états du clavier, filtre et ordre de la liste, sélection. Aucun hook ni touche réelle.
using System.Collections.Generic;
using System.Linq;
using PanneauxGlass;
namespace Winlestia.Tests;
public class AltTabTests
{
    const byte Tab = 0x09, Esc = 0x1B, Del = 0x2E, Enter = 0x0D, LShift = 0xA0, LCtrl = 0xA2, LAlt = 0xA4, RAlt = 0xA5, LWin = 0x5B;

    // Clavier simulé : comme dans le hook, l'état d'une touche change après le traitement de son évènement.
    sealed class Keys
    {
        internal readonly AltTabPolicy Policy = new();
        internal readonly HashSet<byte> Held = new();
        internal bool Allowed = true;
        internal int Asked;
        internal AltTabDecision Down(byte key, bool winHeld = false)
        {
            var result = Policy.Feed(key, false, Held.Contains, () => { Asked++; return Allowed; }, winHeld);
            Held.Add(key);
            return result;
        }
        internal AltTabDecision Up(byte key)
        {
            var result = Policy.Feed(key, true, Held.Contains, () => Allowed);
            Held.Remove(key);
            return result;
        }
    }

    [Fact]
    public void TapStartsThenCommitsOnAltRelease()
    {
        var k = new Keys();
        Assert.False(k.Down(LAlt).Consume);
        var start = k.Down(Tab);
        Assert.Equal((true, AltTabAction.Start, true, false), (start.Consume, start.Action, start.Dummy, start.Sticky));
        Assert.True(k.Up(Tab).Consume);
        var release = k.Up(LAlt);
        Assert.False(release.Consume);
        Assert.Equal(AltTabAction.Commit, release.Action);
        Assert.False(k.Policy.Active);
    }

    [Fact]
    public void HeldTabCyclesShiftReversesArrowsMove()
    {
        var k = new Keys();
        k.Down(LAlt);
        k.Down(Tab);
        Assert.Equal(AltTabAction.Next, k.Down(Tab).Action);   // répétition
        k.Up(Tab);
        Assert.False(k.Down(LShift).Consume);
        Assert.Equal(AltTabAction.Previous, k.Down(Tab).Action);
        k.Up(Tab);
        Assert.False(k.Up(LShift).Consume);
        foreach (var (key, action) in new (byte, AltTabAction)[] { (0x25, AltTabAction.Left), (0x26, AltTabAction.Up),
                     (0x27, AltTabAction.Right), (0x28, AltTabAction.Down), (Del, AltTabAction.Close) })
        {
            Assert.Equal(action, k.Down(key).Action);
            Assert.True(k.Up(key).Consume);
        }
    }

    [Fact]
    public void ShiftAtStartGoesBackwards()
    {
        var k = new Keys();
        k.Down(LShift);
        k.Down(LAlt);
        Assert.True(k.Down(Tab).Reverse);
    }

    [Fact]
    public void StickyStaysAfterReleaseAndCommitsOnEnter()
    {
        var k = new Keys();
        k.Down(LCtrl);
        k.Down(LAlt);
        Assert.True(k.Down(Tab).Sticky);
        k.Up(Tab);
        Assert.Equal(AltTabAction.None, k.Up(LAlt).Action);
        Assert.False(k.Up(LCtrl).Consume);
        Assert.True(k.Policy.Sticky);
        Assert.Equal(AltTabAction.Next, k.Down(Tab).Action);
        Assert.True(k.Up(Tab).Consume);
        var letter = k.Down(0x41);
        Assert.Equal((true, AltTabAction.None), (letter.Consume, letter.Action));
        k.Up(0x41);
        Assert.Equal(AltTabAction.Commit, k.Down(Enter).Action);
        Assert.True(k.Up(Enter).Consume);
        Assert.False(k.Down(0x41).Consume);
    }

    [Fact]
    public void EscapeCancelsAndItsReleaseStaysEaten()
    {
        var k = new Keys();
        k.Down(LAlt);
        k.Down(Tab);
        k.Up(Tab);
        Assert.Equal(AltTabAction.Cancel, k.Down(Esc).Action);
        Assert.True(k.Up(Esc).Consume);
        Assert.Equal(AltTabAction.None, k.Up(LAlt).Action);
    }

    [Fact]
    public void RefusalHoldsUntilAltIsReleased()
    {
        var k = new Keys { Allowed = false };
        k.Down(LAlt);
        Assert.False(k.Down(Tab).Consume);
        k.Allowed = true;
        Assert.False(k.Up(Tab).Consume);
        Assert.False(k.Down(Tab).Consume);
        Assert.False(k.Down(Esc).Consume);
        Assert.Equal(1, k.Asked);
        Assert.Equal(AltTabAction.None, k.Up(LAlt).Action);
        k.Held.Clear();
        k.Down(LAlt);
        Assert.Equal(AltTabAction.Start, k.Down(Tab).Action);
    }

    [Fact]
    public void RefusalEndsEvenWhenTheAltReleaseWasLost()
    {
        var k = new Keys { Allowed = false };
        k.Down(LAlt);
        k.Down(Tab);
        k.Held.Clear();
        k.Allowed = true;
        Assert.False(k.Down(Tab).Consume);
        k.Held.Clear();
        k.Down(LAlt);
        Assert.Equal(AltTabAction.Start, k.Down(Tab).Action);
    }

    [Fact]
    public void WinHeldAndAltGrAreLeftToWindows()
    {
        var k = new Keys();
        k.Down(LAlt);
        Assert.False(k.Down(Tab, winHeld: true).Consume);
        k = new Keys();
        k.Down(LWin);
        k.Down(LAlt);
        Assert.False(k.Down(Tab).Consume);
        k = new Keys();
        k.Down(LCtrl);
        k.Down(RAlt);
        Assert.False(k.Down(Tab).Consume);
        Assert.Equal(0, k.Asked);
        // Alt droit seul (clavier US) reste un Alt.
        k = new Keys();
        k.Down(RAlt);
        Assert.Equal(AltTabAction.Start, k.Down(Tab).Action);
    }

    [Fact]
    public void OneOfTwoAltsReleasedKeepsTheSession()
    {
        var k = new Keys();
        k.Down(LAlt);
        k.Down(Tab);
        k.Down(RAlt);
        Assert.Equal(AltTabAction.None, k.Up(LAlt).Action);
        Assert.Equal(AltTabAction.Commit, k.Up(RAlt).Action);
    }

    [Fact]
    public void LostAltReleaseCancelsOnTheNextKey()
    {
        var k = new Keys();
        k.Down(LAlt);
        k.Down(Tab);
        k.Up(Tab);
        k.Held.Remove(LAlt);
        var next = k.Down(0x41);
        Assert.Equal((false, AltTabAction.Cancel), (next.Consume, next.Action));
        Assert.False(k.Policy.Active);
    }

    [Fact]
    public void ResetMidSessionReturnsEveryKeyToWindows()
    {
        var k = new Keys();
        k.Down(LAlt);
        k.Down(Tab);
        k.Policy.Reset();   // verrouillage, changement de bureau
        Assert.False(k.Up(Tab).Consume);
        Assert.Equal(AltTabAction.None, k.Up(LAlt).Action);
    }

    [Fact]
    public void EndedByClickStillEatsTheReleaseOfAnEatenKey()
    {
        var k = new Keys();
        k.Down(LAlt);
        k.Down(Tab);
        k.Policy.End();
        Assert.True(k.Up(Tab).Consume);
        Assert.Equal(AltTabAction.None, k.Up(LAlt).Action);
    }

    [Fact]
    public void WinPressedDuringASessionCancelsAndPasses()
    {
        var k = new Keys();
        k.Down(LAlt);
        k.Down(Tab);
        var win = k.Down(LWin);
        Assert.Equal((false, AltTabAction.Cancel), (win.Consume, win.Action));
    }

    static AltTabRaw Win(long hwnd, long ex = 0, bool visible = true, bool cloaked = false, long? representative = null,
        string title = "Doc", string cls = "App", uint pid = 10, bool min = false) =>
        new(hwnd, title, cls, pid, ex, visible, cloaked, representative ?? hwnd, min);

    static long[] Order(long foreground, long[] recent, params AltTabRaw[] raw) =>
        AltTabList.Order(raw, new HashSet<uint> { 99 }, recent, foreground).Select(w => w.Hwnd).ToArray();

    [Fact]
    public void ListFollowsTheWindowsFilter()
    {
        var kept = Order(0, new long[0], Win(1), Win(2, ex: 0x80), Win(3, ex: 0x80 | 0x40000), Win(4, ex: 0x08000000),
            Win(5, cloaked: true), Win(6, visible: false), Win(7, representative: 8), Win(9, title: " "), Win(10, pid: 99),
           
            Win(11, cls: "Progman"), Win(13, min: true),
            Win(14, cls: "ApplicationFrameWindow"));
        Assert.Equal(new long[] { 1, 3, 13, 14 }, kept);
    }

    [Fact]
    public void ForegroundThenRecencyThenZOrder()
    {
        // 1 : toujours au-dessus, en tête de l'ordre Z sans être récente.
        var order = Order(3, new long[] { 3, 4, 2 }, Win(1), Win(2), Win(3), Win(4), Win(5));
        Assert.Equal(new long[] { 3, 4, 2, 1, 5 }, order);
        Assert.Equal(60, Order(0, new long[0], Enumerable.Range(1, 80).Select(i => Win(i)).ToArray()).Length);
    }

    [Theory]
    [InlineData(3, true, false, 1)]
    [InlineData(3, false, false, 0)]
    [InlineData(1, true, false, 0)]
    [InlineData(3, true, true, 2)]
    public void StartingSelection(int count, bool listed, bool reverse, int index) =>
        Assert.Equal(index, new AltTabSelection(Enumerable.Range(1, count).Select(i => (long)i), listed, reverse).Index);

    [Fact]
    public void SelectionWrapsAndSurvivesRemoval()
    {
        var s = new AltTabSelection(new long[] { 1, 2, 3, 4, 5 }, true, false);
        s.Step(-2);
        Assert.Equal(5, s.Current);
        s.Step(1);
        Assert.Equal(1, s.Current);
        Assert.True(s.Select(5));
        s.Remove(1);
        Assert.Equal(5, s.Current);
        s.Remove(5);
        Assert.Equal(4, s.Current);
        foreach (long window in new long[] { 2, 3, 4 })
            s.Remove(window);
        Assert.Equal((0, 0L), (s.Count, s.Current));
    }

    [Fact]
    public void AKeyWhoseReleaseWasLostIsNotStuckLater()
    {
        var k = new Keys();
        k.Down(LAlt);
        k.Down(Tab);
        k.Held.Remove(Tab);   // relâchement jamais vu
        k.Up(LAlt);
        Assert.False(k.Down(Tab).Consume);
        Assert.False(k.Up(Tab).Consume);
    }

    [Fact]
    public void OurOwnProcessesOnlyListRealAppWindowsAndTitlesDoNotMatter()
    {
        var kept = Order(0, new long[0], Win(1, pid: 99), Win(2, pid: 99, ex: 0x40000), Win(3, pid: 99, ex: 0x80),
            Win(4, title: "Caelestia - navigateur"), Win(5, title: "Winlestia · Fichiers"));
        Assert.Equal(new long[] { 2, 4, 5 }, kept);
    }

    [Theory]
    [InlineData(true, 3)]    // popup d'application visible : c'est lui
    [InlineData(false, 1)]   // palette outil : l'application reste, par son propriétaire
    public void AToolPopupDoesNotDropTheApplication(bool appLike, long expected) =>
        Assert.Equal(expected, AltTabList.Representative(1, h => h == 1 ? 3 : h, h => true, h => h != 3 || appLike));

    [Fact]
    public void ARecentCloseKeepsTheStickySessionWhenTheForegroundMoves()
    {
        Assert.True(AltTabHook.Dismisses(0, 10_000));
        Assert.False(AltTabHook.Dismisses(10_000, 10_100));
        Assert.True(AltTabHook.Dismisses(10_000, 12_000));
    }

    [Fact]
    public void AFailingStartGivesTheKeyboardBack() => BridgeHandlerTests.With(r =>
    {
        r.Owner.RecentWindowsFails = true;
        r.Bridge.OnAltTab(new AltTabCommand(AltTabAction.Start));
        Assert.Contains("EndAltTab", r.Owner.Calls);
    });
}
