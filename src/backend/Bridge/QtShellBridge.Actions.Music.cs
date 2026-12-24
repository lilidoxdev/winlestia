// language: C# 12, file: QtShellBridge.Actions.Music.cs, target: Windows 11 / .NET 8, actions du pont : reconnaissance musicale
using System.Net.Http;
using System.Windows.Threading;
using global::PanneauxGlass.Music;
namespace PanneauxGlass;

internal sealed partial class QtShellBridge
{
    // La clé AudD reste chiffrée (DPAPI) dans les préférences ; elle n'est déchiffrée qu'au moment d'une reconnaissance.
    MusicService NewMusic(string dataDir, IAudioCapture? capture, HttpMessageHandler? handler) => new(dataDir,
        () => new MusicSettings(Store.State.MusicEnabled, Store.State.MusicService ?? "shazam",
            !string.IsNullOrEmpty(Store.State.MusicAuddKey)),
        a => dispatcher.BeginInvoke(DispatcherPriority.Background, a), () => Send("music"), capture, handler,
        auddKey: () => MusicSecret.Unprotect(Store.State.MusicAuddKey ?? ""));

    // Bouton de la carte Média : lance l'écoute, ou l'annule si elle est déjà en cours.
    [BridgeAction("musicRecognize")]
    void OnMusicRecognize(BridgeCall c)
    {
        if (!Store.State.MusicEnabled)
        {
            c.Notice = "Reconnaissance musicale désactivée dans les paramètres";
            return;
        }
        if (music.Busy)
            music.Cancel();
        else
            music.Start();
    }

    [BridgeAction("musicCancel")]
    void OnMusicCancel(BridgeCall c) => music.Cancel();

    [BridgeAction("musicClearHistory")]
    void OnMusicClearHistory(BridgeCall c)
    {
        music.ClearHistory();
        c.Notice = "Historique effacé";
    }

    // Raccourci global : ouvre le tableau de bord sur la carte Média et lance l'écoute.
    internal void MusicShortcut()
    {
        if (!Store.State.MusicEnabled)
            return;
        Send("music-open");
        if (!music.Busy)
            music.Start();
    }
}
