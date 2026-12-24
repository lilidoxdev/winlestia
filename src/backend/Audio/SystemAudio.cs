// C# 12 / SystemAudio.cs / Windows .NET 8. Même fabrique Core Audio que le mixeur et le spectre.
using System;
using NAudio.CoreAudioApi;
namespace PanneauxGlass;

internal sealed record AudioSnapshot(bool Available, double Volume, bool Muted, string Device, string Error = "");
internal sealed class SystemAudio : IDisposable
{
    // Levé par les notifications (renommage) ; le nom est relu au prochain Read, jamais dans le rappel.
    volatile bool nameStale; readonly AudioDeviceWatcher watcher;
    internal SystemAudio() => watcher = new(_ => nameStale = true);
    MMDeviceEnumerator? devices; MMDevice? endpoint; string endpointId = "", endpointName = "";
    internal AudioSnapshot Read()
    {
        try
        {
            if (devices == null)
            {
                devices = new MMDeviceEnumerator();
                devices.RegisterEndpointNotificationCallback(watcher);
            }
            var current = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (endpoint == null || current.ID != endpointId)
            {
                ReleaseEndpoint();
                endpoint = current;
                endpointId = current.ID;
                nameStale = true;
            }
            else
                current.Dispose();
            if (nameStale)
            {
                nameStale = false;
                endpointName = AudioDeviceName.Of(endpoint);
            }
            var volume = endpoint.AudioEndpointVolume;
            return new(true, Math.Clamp(volume.MasterVolumeLevelScalar * 100, 0, 100), volume.Mute, endpointName);
        }
        catch (Exception ex) { ReleaseEndpoint(); return new(false, 0, false, "Aucune sortie audio", ex.Message); }
    }
    internal void SetVolume(double percent)
    {
        if (endpoint == null)
            Read();
        if (endpoint == null)
            throw new InvalidOperationException("Aucune sortie audio disponible.");
        endpoint.AudioEndpointVolume.MasterVolumeLevelScalar = (float)Math.Clamp(percent / 100, 0, 1);
    }
    internal void SetMute(bool value)
    {
        if (endpoint == null)
            Read();
        if (endpoint == null)
            throw new InvalidOperationException("Aucune sortie audio disponible.");
        endpoint.AudioEndpointVolume.Mute = value;
    }
    void ReleaseEndpoint()
    {
        endpoint?.Dispose();
        endpoint = null;
        endpointId = "";
    }
    public void Dispose()
    {
        ReleaseEndpoint();
        Safe.Try(() => devices?.UnregisterEndpointNotificationCallback(watcher));
        devices?.Dispose();
        devices = null;
    }
}
