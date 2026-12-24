// C# 12 / AudioNotifications.cs / Récepteurs Core Audio. Appelés sur des threads COM : ils ne font que lever un drapeau,
// jamais d'appel audio ni de désabonnement depuis ces rappels.
using System;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
namespace PanneauxGlass;

// topology : la liste des sessions ou périphériques est à relire ; sinon seules les valeurs ont changé.
internal sealed class AudioSessionWatcher(Action<bool> changed) : IAudioSessionEventsHandler
{
    public void OnVolumeChanged(float volume, bool isMuted) => changed(false);
    public void OnDisplayNameChanged(string displayName)
    {
    }
    public void OnIconPathChanged(string iconPath)
    {
    }
    public void OnChannelVolumeChanged(uint channelCount, IntPtr newVolumes, uint channelIndex)
    {
    }
    public void OnGroupingParamChanged(ref Guid groupingId)
    {
    }
    public void OnStateChanged(AudioSessionState state) => changed(state == AudioSessionState.AudioSessionStateExpired);
    public void OnSessionDisconnected(AudioSessionDisconnectReason disconnectReason) => changed(true);
}

internal sealed class AudioDeviceWatcher(Action<bool> changed) : IMMNotificationClient
{
    public void OnDeviceStateChanged(string deviceId, DeviceState newState) => changed(true);
    public void OnDeviceAdded(string pwstrDeviceId) => changed(true);
    public void OnDeviceRemoved(string deviceId) => changed(true);
    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) => changed(true);
    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key)
    {
        if (AudioDeviceName.IsNameKey(key.formatId, key.propertyId))
            changed(true);
    }
}

// Changements d'état du service « Windows Audio », signalés par le gestionnaire de services (aucun sondage).
internal sealed class AudioServiceWatcher : IDisposable
{
    delegate void Notify(uint state, IntPtr context);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr OpenSCManagerW(string? machine, string? database,
        uint access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr OpenServiceW(IntPtr manager, string name, uint access);
    [DllImport("advapi32.dll")] static extern bool CloseServiceHandle(IntPtr handle);
    [DllImport("sechost.dll")]
    static extern uint SubscribeServiceChangeNotifications(IntPtr service, int eventType, Notify callback,
        IntPtr context, out IntPtr subscription);
    [DllImport("sechost.dll")] static extern void UnsubscribeServiceChangeNotifications(IntPtr subscription);

    IntPtr manager, service, subscription; Notify? callback;
    // SERVICE_NOTIFY_RUNNING.
    internal static bool Restarted(uint state) => (state & 0x8) != 0;

    // Sans abonnement, le mixeur garde son comportement précédent.
    internal static AudioServiceWatcher Start(Action restarted)
    {
        var watcher = new AudioServiceWatcher();
        try
        {
            watcher.manager = OpenSCManagerW(null, null, 0x0001);
            if (watcher.manager != IntPtr.Zero)
                watcher.service = OpenServiceW(watcher.manager, "Audiosrv", 0x0004);
            watcher.callback = (state, _) =>
            {
                if (Restarted(state))
                    restarted();
            };
            // 2 = SC_EVENT_STATUS_CHANGE.
            if (watcher.service == IntPtr.Zero
                || SubscribeServiceChangeNotifications(watcher.service, 2, watcher.callback, IntPtr.Zero, out watcher.subscription) != 0)
                Store.Log("Mixeur audio : service Windows non surveillé.");
        }
        catch (Exception ex) { Store.Log("Mixeur audio : " + ex.Message); }
        return watcher;
    }
    public void Dispose()
    {
        if (subscription != IntPtr.Zero)
            UnsubscribeServiceChangeNotifications(subscription);
        if (service != IntPtr.Zero)
            CloseServiceHandle(service);
        if (manager != IntPtr.Zero)
            CloseServiceHandle(manager);
        subscription = service = manager = IntPtr.Zero;
    }
}
