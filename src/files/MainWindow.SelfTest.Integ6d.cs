// Banc d'intégration, lot 6 : pages Accueil et Réseau (accès rapide et réseau simulés).
#if WINLESTIA_SELFTEST
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace WinlestiaFiles;

public partial class MainWindow
{
    sealed class FakeHome : IHomePort
    {
        internal string Dir = "";
        internal readonly List<HomeFolder> All = new();
        internal readonly Dictionary<string, string> Links = new();
        public string? RecentDir() => Dir;
        public LinkTarget? ReadLink(string file) => Links.TryGetValue(Path.GetFileName(file), out var to) ? new LinkTarget(to, false)
            : null;
        public bool IsNetwork(string path) => false;
        public bool Exists(string path) => File.Exists(path) || Directory.Exists(path);
        public IReadOnlyList<HomeFolder> Folders() => All.ToList();
        public void SetPinned(string path, bool pinned)
        {
            All.RemoveAll(f => f.Path == path);
            All.Add(new HomeFolder(path, Path.GetFileName(path), pinned));
        }
    }

    sealed class FakeNetwork : INetworkPort
    {
        public IReadOnlyList<NetworkPlace> Servers() => new[] { new NetworkPlace(@"\\BANC", "BANC", "Serveur du banc") };
        public IReadOnlyList<NetworkPlace> Shares(string server) =>
            new[] { new NetworkPlace(@"\\BANC\Commun", "Commun"), new NetworkPlace(@"\\BANC\Photos", "Photos") };
    }

    async Task Integ6D()
    {
        string dir = await OpenFixture("lot6d", "note.txt", "projets\\", "photos\\", "liens\\");
        string At(string n) => Path.Combine(dir, n);
        var (home, net) = (HomeItems.Port, NetworkPlaces.Port);
        var fake = new FakeHome { Dir = At("liens") };
        File.WriteAllText(At("liens\\note.lnk"), "");
        fake.Links["note.lnk"] = At("note.txt");
        fake.All.Add(new HomeFolder(At("projets"), "projets", true));
        fake.All.Add(new HomeFolder(At("photos"), "photos", false));
        (HomeItems.Port, NetworkPlaces.Port) = (fake, new FakeNetwork());
        try
        {
            var pane = ActivePane;
            Active.Go(Places.Home);
            Check("(6d) Accueil : épinglés, fréquents, récents", await Until(() => pane.PageItems.Contains(At("projets"))
                && pane.PageItems.Contains(At("photos"))
                && pane.PageItems.Contains(At("note.txt")), 6000), string.Join(",", pane.PageItems));
            Check("(6d) Accueil : titre et fil d'Ariane", Active.Title == Places.HomeLabel
                && CrumbLabels().SequenceEqual(new[] { Places.HomeLabel }));
            Check("(6d) Accueil : aucune opération de fichier", !RealFolder && !CanSend);
            await Until(() => Tree<PageButton>(pane).Count() == pane.PageItems.Count);   // la page se dessine après sa liste
            var cards = Tree<PageButton>(pane).ToList();
            Check("(6d) cartes au clavier, nommées", cards.Count == pane.PageItems.Count && cards.All(c => c.Focusable && c.IsTabStop
                && System.Windows.Automation.AutomationProperties.GetName(c).Length > 0));
            await WithMenu(() => ShowPlaceMenu(At("photos"), false), _ => PgWindows);
            Check("(6d) épingler à l'accès rapide de Windows",
                await Until(() => fake.All.Any(f => f.Path == At("photos") && f.Pinned), 4000));
            await Until(() => pane.PageItems.Contains(At("note.txt")), 4000);
            var menu = await WithMenu(() => ShowPlaceMenu(At("photos"), false), _ => PgOpen);
            Check("(6d) le menu propose alors de détacher", menu.Any(i => i.Id == PgWindows
                && i.Text.StartsWith("Détacher")), string.Join(",", menu.Select(i => i.Text)));
            Check("(6d) ouvrir une carte", await Until(() => Active.Location == At("photos"), 3000), Active.Location);
            Active.Back();
            await WaitLoaded();
            int before = tabs.Count;
            await WithMenu(() => ShowPlaceMenu(At("note.txt"), true), _ => PgShow);
            Check("(6d) emplacement d'un fichier récent", await Until(() => Active.Location == dir
                && Selection().Any(i => i.Name == "note.txt"), 5000), tabs.Count + "/" + before + " " + Active.Location);

            Active.Go(Places.Network);
            Check("(6d) Réseau : ordinateurs", await Until(() => pane.PageItems.SequenceEqual(new[] { @"\\BANC" }), 5000),
                string.Join(",", pane.PageItems));
            Active.Go(@"\\BANC");
            Check("(6d) Réseau : partages", await Until(() =>
                pane.PageItems.SequenceEqual(new[] { @"\\BANC\Commun", @"\\BANC\Photos" }), 5000), string.Join(",", pane.PageItems));
            Check("(6d) un ordinateur n'est pas un dossier", !RealFolder && Active.Parent == Places.Network
                && Active.Title == "BANC", Active.Parent + " " + Active.Title);
            Check("(6d) parent d'un partage", Places.ParentOf(@"\\BANC\Commun") == @"\\BANC"
                && Places.ParentOf(@"\\BANC\Commun\x") == null);
            var page = await WithMenu(ShowPageMenu, _ => 0);
            Check("(6d) le fond propose de connecter un lecteur", page.Any(i => i.Id == PgConnect));
            Check("(6d) adresse : Accueil, Réseau", ResolveAddress(Places.HomeLabel).Value == Places.Home
                && ResolveAddress(Places.NetworkLabel).Value == Places.Network);
            Active.Go(dir);
            await WaitLoaded();
            Check("(6d) retour à la liste", ReferenceEquals(ActivePane.Host.Child, ActivePane.ListHost) && Active.Items.Count > 0);
        }
        finally { (HomeItems.Port, NetworkPlaces.Port) = (home, net); }
    }
}
#endif
