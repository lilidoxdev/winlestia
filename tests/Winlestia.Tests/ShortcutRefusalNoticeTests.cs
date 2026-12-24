// C#12 / Raccourci refusé par Windows : un avis au premier état envoyé, jamais répété pour le même refus.
using System;
using PanneauxGlass;
namespace Winlestia.Tests;
public class ShortcutRefusalNoticeTests
{
    sealed class Refusing : IShortcutEditor
    {
        internal (string, string, string)[] Items = Array.Empty<(string, string, string)>();
        public object[] List() => Array.Empty<object>();
        public object Status() => new { nonce = 0 };
        public ShortcutResult Reset(string id) => new(true, "", "");
        public ShortcutResult Apply(string id, string? combo) => new(true, "", "");
        public (string Id, string Label, string Combo)[] Refused() => Items;
    }

    [Fact]
    public void TheSameRefusalIsAnnouncedOnce() => BridgeHandlerTests.With(r =>
    {
        r.Owner.Shortcuts = new Refusing { Items = new[] { ("palette", "Palette", "Ctrl+F1") } };
        r.Bridge.AnnounceRefusedShortcuts();
        Assert.StartsWith("Windows a refusé le raccourci « %1 » (%2).", r.Bridge.LateNotice);
        Assert.EndsWith("\u001fPalette\u001fCtrl+F1", r.Bridge.LateNotice);
        Assert.Equal(new[] { "palette:Ctrl+F1" }, r.Prefs.WarnedShortcuts);
    });

    [Fact]
    public void AKnownRefusalStaysSilentOnTheNextStart() => BridgeHandlerTests.With(r =>
    {
        r.Prefs.WarnedShortcuts.Add("palette:Ctrl+F1");
        r.Owner.Shortcuts = new Refusing { Items = new[] { ("palette", "Palette", "Ctrl+F1") } };
        r.Bridge.AnnounceRefusedShortcuts();
        Assert.Null(r.Bridge.LateNotice);
    });
}
