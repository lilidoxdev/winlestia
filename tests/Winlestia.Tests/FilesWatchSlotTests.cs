using System.Collections.Generic;
using WinlestiaFiles;
namespace Winlestia.Tests;
public class FilesWatchSlotTests
{
    readonly HashSet<uint> live = new();
    uint next;

    WatchSlot Slot() => new(id => live.Remove(id));
    uint Register() { live.Add(++next); return next; }

    void Watch(WatchSlot slot, string path)
    {
        if (slot.Begin(path, out int ticket))
            slot.Complete(ticket, path, Register);
    }

    [Fact]
    public void ChangingFolderKeepsOneRegistration()
    {
        var slot = Slot();
        Watch(slot, @"C:\a");
        Watch(slot, @"c:\A");
        Watch(slot, @"C:\b");
        Assert.Single(live);
        Assert.Equal(2u, next);
    }

    [Fact]
    public void LateResolutionAfterStopRegistersNothing()
    {
        var slot = Slot();
        Assert.True(slot.Begin(@"\\serveur\partage", out int ticket));
        slot.Stop();   // onglet fermé pendant le chargement
        slot.Complete(ticket, @"\\serveur\partage", Register);
        Assert.Empty(live);
    }

    [Fact]
    public void SameFolderInTwoPanesIsIndependent()
    {
        WatchSlot left = Slot(), right = Slot();
        Watch(left, @"C:\a");
        Watch(right, @"C:\a");
        left.Stop();
        Assert.Equal(new[] { right.Id }, live);
    }
}
