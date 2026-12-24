// Décisions autour d'un plantage : ordre de démarrage, propriété des icônes masquées, préférences verrouillées, raccourci de secours,
// service audio. Aucun effet sur le bureau.
using System.IO;
using PanneauxGlass;
using Xunit;

namespace Winlestia.Tests;

public sealed class CrashRecoveryTests
{
    sealed class Guard : RecoveryGuard.IProcess
    {
        internal bool Stopped;
        public bool Exited => Stopped;
        public void Watch(System.Action exited) { }
        public void Stop() => Stopped = true;
    }

    [Fact]
    public void La_barre_rendue_libere_son_gardien_et_la_relance_en_garde_un()
    {
        var started = new System.Collections.Generic.List<Guard>();
        var guard = new RecoveryGuard(() => { started.Add(new Guard()); return started[^1]; });
        guard.Acquire("shell");
        guard.Acquire("taskbar");
        Assert.Single(started);
        guard.Release("taskbar");
        Assert.True(started[0].Stopped);
        Assert.False(started[1].Stopped);
        guard.Release("shell");
        Assert.True(started[1].Stopped);
        Assert.Equal(2, started.Count);
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void Windows_reste_intact_jusqu_a_la_reponse_de_l_interface(bool preview, bool qt, bool waits)
        => Assert.Equal(waits, Coordinator.WaitsForInterface(preview, qt));

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    public void Des_icones_cachees_par_l_utilisateur_ne_sont_pas_revendiquees(bool hidden, bool marker, bool owned)
        => Assert.Equal(owned, DesktopIconsRules.OwnsHiding(hidden, marker));

    [Fact]
    public void Un_fichier_verrouille_n_est_pas_ecrasable_tant_qu_il_n_a_pas_ete_relu()
    {
        using var dir = new TempDir();
        string file = dir.Combine("preferences-glass.json");
        File.WriteAllText(file, "{\"PreviousTheme\":\"garde\"}");
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal("", Store.Read<Preferences>(file).PreviousTheme);
            Assert.False(Store.MayOverwrite(file));
        }
        Assert.Equal("garde", Store.Read<Preferences>(file).PreviousTheme);
        Assert.True(Store.MayOverwrite(file));
    }

    [Theory]
    [InlineData(0x8u, true)]
    [InlineData(0x1u, false)]
    [InlineData(0x4u, false)]
    public void Le_mixeur_repart_quand_le_service_audio_tourne_de_nouveau(uint state, bool restart)
        => Assert.Equal(restart, AudioServiceWatcher.Restarted(state));

    [Theory]
    [InlineData(false, false, false, false)] // cachées par l'utilisateur, aucun témoin
    [InlineData(true, false, false, true)]
    [InlineData(false, false, true, true)]
    [InlineData(false, true, true, false)]
    public void Seules_les_icones_cachees_par_Winlestia_sont_reaffichees(bool owned, bool preview, bool marker, bool restored)
        => Assert.Equal(restored, DesktopIconsRules.Restores(owned, preview, marker));

    [Fact]
    public void Une_barre_suspendue_n_est_plus_differee()
    {
        var coordinator = (Coordinator)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Coordinator));
        var deferred = typeof(Coordinator).GetField("taskbarDeferred",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        deferred.SetValue(coordinator, true);
        coordinator.SuspendTaskbar();
        Assert.False((bool)deferred.GetValue(coordinator)!);
    }

    // Une requête par seconde, compteur d'interface figé à `count`, de `from` à `to` inclus.
    static System.Collections.Generic.List<(long At, UiVerdict Verdict)> Frozen(UiSilenceMonitor monitor, long count, long from, long to,
        bool paused = false)
    {
        var seen = new System.Collections.Generic.List<(long, UiVerdict)>();
        for (long now = from; now <= to; now += 1000)
            if (monitor.Observe(count, now, paused) is var verdict && verdict != UiVerdict.None)
                seen.Add((now, verdict));
        return seen;
    }

    static UiSilenceMonitor Running()
    {
        var monitor = new UiSilenceMonitor();
        monitor.Observe(0, 1000, false);
        monitor.Observe(1, 2000, false);
        return monitor;
    }

    [Fact]
    public void Une_interface_figee_est_secourue_a_20_s_puis_relancee()
        => Assert.Equal(new[] { (22000L, UiVerdict.Restore), (32000L, UiVerdict.Relaunch) }, Frozen(Running(), 1, 3000, 40000));

    [Fact]
    public void Une_interface_qui_repond_avant_la_relance_l_annule()
    {
        var monitor = Running();
        Frozen(monitor, 1, 3000, 25000);
        Assert.Equal(UiVerdict.Recovered, monitor.Observe(2, 26000, false));
        Assert.Empty(Frozen(monitor, 2, 27000, 40000));
    }

    [Fact]
    public void Veille_moteur_suspendu_et_verrouillage_ne_comptent_pas()
    {
        var monitor = Running();
        Assert.Empty(Frozen(monitor, 1, 3000, 12000));
        Assert.Empty(Frozen(monitor, 1, 3_600_000, 3_605_000));
        Assert.Empty(Frozen(monitor, 1, 3_606_000, 3_700_000, paused: true));
        Assert.Empty(Frozen(monitor, 1, 3_701_000, 3_719_000));
    }

    [Fact]
    public void Au_demarrage_l_interface_a_une_minute()
    {
        var monitor = new UiSilenceMonitor();
        Assert.Empty(Frozen(monitor, 0, 1000, 60000));
        Assert.Equal(UiVerdict.Restore, monitor.Observe(0, 61000, false));
    }

    [Fact]
    public void Les_relances_d_une_interface_figee_sont_limitees()
    {
        var monitor = new UiSilenceMonitor();
        int relaunches = 0;
        for (long i = 0, now = 1000; i < 6; i++)
        {
            monitor.Reset();
            monitor.Observe(0, now += 1000, false);
            monitor.Observe(1, now += 1000, false);
            relaunches += Frozen(monitor, 1, now + 1000, now += 40000).FindAll(v => v.Verdict == UiVerdict.Relaunch).Count;
        }
        Assert.Equal(UiSilenceMonitor.MaxRelaunches, relaunches);
        // Gel suivant : arrêt de l'interface figée, sans relance.
        monitor.Reset();
        monitor.Observe(0, 1_000_000, false);
        monitor.Observe(1, 1_001_000, false);
        Assert.Equal(new[] { UiVerdict.Restore, UiVerdict.Stop },
            Frozen(monitor, 1, 1_002_000, 1_040_000).ConvertAll(v => v.Verdict));
    }

    [Fact]
    public void Un_tube_coupe_n_oublie_pas_ce_qui_a_ete_retabli()
    {
        var monitor = Running();
        Frozen(monitor, 1, 3000, 25000);
        monitor.Disconnected();
        Assert.Equal(UiVerdict.Recovered, monitor.Observe(2, 26000, false));
    }

    [Fact]
    public void Les_observations_en_retard_ne_comptent_pas()
    {
        var monitor = Running();
        for (long now = 3000; now < 200_000; now += 2000)
            Assert.Equal(UiVerdict.None, monitor.Observe(1, now, false));
    }

    [Fact]
    public async System.Threading.Tasks.Task L_attente_d_une_requete_se_signale_sans_relancer_la_lecture()
    {
        var read = new System.Threading.Tasks.TaskCompletionSource<string?>();
        int idle = 0;
        var wait = QtShellBridge.ReadWatched(read.Task, () =>
        {
            if (++idle == 2)
                read.SetResult("ligne");
        }, 10, default);
        Assert.Equal("ligne", await wait);
        Assert.Equal(2, idle);
    }

    [Fact]
    public void Le_reaffichage_attend_le_masquage_en_cours_et_l_emporte()
    {
        using var dir = new TempDir();
        string marker = dir.Combine("icones-masquees");
        File.WriteAllText(marker, "");
        bool hidden = false;
        using var hiding = new System.Threading.ManualResetEventSlim();
        using var finish = new System.Threading.ManualResetEventSlim();
        var service = new DesktopIconsService(false, hide =>
        {
            if (hide)
            {
                hiding.Set();
                finish.Wait(5000);
            }
            hidden = hide;
        }, marker);
        var reassert = new System.Threading.Thread(service.Reassert);
        reassert.Start();
        Assert.True(hiding.Wait(5000));
        var restore = new System.Threading.Thread(service.Restore);
        restore.Start();
        Assert.False(restore.Join(200));
        finish.Set();
        Assert.True(restore.Join(5000) && reassert.Join(5000));
        Assert.False(hidden);
        Assert.False(File.Exists(marker));
        service.Reassert();   // après Restore : plus aucun masquage
        Assert.False(hidden);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public void Le_secours_reste_si_la_session_ferme_ou_si_les_icones_sont_encore_cachees(bool ending, bool hidden, bool keeps)
        => Assert.Equal(keeps, Coordinator.KeepsRescue(ending, hidden));

    [Fact]
    public void En_fin_de_session_le_gardien_n_est_ni_libere_ni_remplace()
    {
        var started = new System.Collections.Generic.List<Guard>();
        var guard = new RecoveryGuard(() => { started.Add(new Guard()); return started[^1]; });
        guard.Acquire("shell");
        guard.Acquire("taskbar");
        guard.Seal();
        guard.Release("taskbar");
        guard.Release("shell");
        Assert.Single(started);
        Assert.False(started[0].Stopped);
    }

    [Fact]
    public void L_import_est_refuse_tant_que_les_preferences_n_ont_pas_ete_lues()
    {
        using var dir = new TempDir();
        string file = dir.Combine("preferences-glass.json");
        File.WriteAllText(file, "{}");
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Store.Read<Preferences>(file);
            Assert.False(PersonalizeWindow.CanImport(dir.Path));
        }
        Store.Read<Preferences>(file);
        Assert.True(PersonalizeWindow.CanImport(dir.Path));
    }

    [Fact]
    public void Une_cle_retiree_pendant_la_session_est_retiree_du_fichier()
    {
        static System.Text.Json.Nodes.JsonObject Json(string text) =>
            (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(text)!;
        var file = Json("{\"Map\":{\"x\":true,\"y\":true}}");
        Assert.True(Store.MergeSession(file, Json("{\"Map\":{\"x\":false}}"), Json("{\"Map\":{}}")));
        Assert.Equal("{\"Map\":{\"y\":true}}", file.ToJsonString());
    }

    [Fact]
    public void Les_changements_de_session_completent_le_fichier_sans_y_ecrire_les_defauts()
    {
        static System.Text.Json.Nodes.JsonObject Json(string text) =>
            (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(text)!;
        var file = Json("{\"A\":1,\"B\":2,\"Map\":{\"x\":true,\"y\":true},\"List\":[\"mien\"]}");
        var before = Json("{\"A\":0,\"B\":0,\"Map\":{\"x\":false},\"List\":[]}");
        Assert.True(Store.MergeSession(file, before, Json("{\"A\":0,\"B\":5,\"Map\":{\"x\":false,\"z\":true},\"List\":[]}")));
        Assert.Equal("{\"A\":1,\"B\":5,\"Map\":{\"x\":true,\"y\":true,\"z\":true},\"List\":[\"mien\"]}", file.ToJsonString());
        Assert.False(Store.MergeSession(file, before, Json("{\"A\":0,\"B\":0,\"Map\":{\"x\":false},\"List\":[\"neuf\"]}")));
        Assert.Contains("mien", file.ToJsonString());
    }
}
