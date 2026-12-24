// C# 12 / AudioDemand.cs / Ce que les surfaces visibles demandent au mixeur.
namespace PanneauxGlass;

// Media : sessions du lecteur seulement (PID pour le spectre, volume). Full : applications et périphériques en plus.
internal enum AudioDemand
{
    Off, Media, Full
}

internal static class AudioDemandPolicy
{
    internal static AudioDemand For(bool active, int page, bool mixerVisible, bool pill) =>
        active && (page == 7 || mixerVisible) ? AudioDemand.Full
        : pill || (active && page == 1) ? AudioDemand.Media
        : AudioDemand.Off;
}
