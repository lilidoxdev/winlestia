// SocialService : fenêtres supplémentaires d'un réseau (même profil WebView2, donc même session ouverte).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;

namespace PanneauxGlass;

internal sealed partial class SocialService
{
    // Une fenêtre en plus : ni compteur, ni notifications, ni détection de connexion (la vue principale s'en charge).
    sealed class Extra
    {
        public System.Windows.Window? Win; public CoreWebView2Controller? Ctl; public CoreWebView2? Wv; public bool Disposed;
    }

    internal async Task NewWindow(string id)
    {
        var n = Find(id);
        if (n == null || disposed || !Enabled(n))
            return;
        try
        {
            // La vue principale (cachée si besoin) existe d'abord : elle seule alimente le compteur.
            if (n.Ctl == null)
                await CreateAsync(n, reason: "NewWindow");
            var env = await GetEnvironment();
            if (disposed || !Enabled(n))
                return;
            var x = new Extra();
            var w = new System.Windows.Window
            {
                Title = "Winlestia — " + n.Name,
                Width = 1100,
                Height = 800,
                WindowStartupLocation = System.Windows.WindowStartupLocation.CenterScreen,
                Background = System.Windows.Media.Brushes.Black
            };
            w.Closed += (_, _) => { x.Win = null; DisposeExtra(n, x); };
            w.SizeChanged += (_, _) => SyncExtraBounds(x);
            w.DpiChanged += (_, _) => SyncExtraBounds(x);
            x.Win = w;
            n.Extras.Add(x);
            var handle = new WindowInteropHelper(w).EnsureHandle();
            var options = env.CreateCoreWebView2ControllerOptions();
            options.ProfileName = n.Id;
            var ctl = await env.CreateCoreWebView2ControllerAsync(handle, options);
            if (x.Disposed || disposed)
            {
                ctl.Close();
                DisposeExtra(n, x);
                return;
            }
            x.Ctl = ctl;
            x.Wv = ctl.CoreWebView2;
            x.Wv.Settings.IsStatusBarEnabled = false;
            x.Wv.Settings.IsPasswordAutosaveEnabled = false;
            x.Wv.Settings.IsGeneralAutofillEnabled = false;
            x.Wv.NewWindowRequested += OnExtraNewWindow;
            x.Wv.NavigationStarting += OnExtraNavigationStarting;
            x.Wv.PermissionRequested += OnExtraPermission;
            if (x.Disposed || disposed)
                return;
            w.Show();
            FitToWorkArea(w);
            SyncExtraBounds(x);
            w.Activate();
            x.Wv.Navigate(n.Url);
            try
            {
                ctl.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
            }
            catch (Exception ex)
            {
                Store.Log("SocialService.NewWindow : " + ex.GetType().Name + ": " + ex.Message);
            }
            Changed();
        }
        catch (Exception ex) { Store.Log("Social nouvelle fenêtre " + id + ": " + ex.Message); }
    }

    // Ferme (et libère) toutes les fenêtres supplémentaires. La vue principale est conservée mais cachée : c'est son titre qui nourrit
    // le compteur de non lus (UnreadCounter), la fermer ferait tomber le badge.
    internal void CloseWindows(string id)
    {
        var n = Find(id);
        if (n == null || disposed)
            return;
        CloseExtras(n);
        HideWindow(n);
        Changed();
    }

    void CloseExtras(Net n)
    {
        foreach (var x in n.Extras.ToArray())
            DisposeExtra(n, x);
    }

    void DisposeExtra(Net n, Extra x)
    {
        if (x.Disposed)
            return;
        x.Disposed = true;
        n.Extras.Remove(x);
        var wv = x.Wv;
        var ctl = x.Ctl;
        var win = x.Win;
        x.Wv = null;
        x.Ctl = null;
        x.Win = null;
        Safe.Try(() =>
        {
            if (wv != null)
            {
                wv.NewWindowRequested -= OnExtraNewWindow;
                wv.NavigationStarting -= OnExtraNavigationStarting;
                wv.PermissionRequested -= OnExtraPermission;
            }
        });
        Safe.Try(() => ctl?.Close());
        if (win != null)
            Safe.Try(() => win.Close());
    }

    static void SyncExtraBounds(Extra x)
    {
        if (x.Ctl == null || x.Win == null || !x.Win.IsVisible)
            return;
        try
        {
            var h = new WindowInteropHelper(x.Win).Handle;
            if (h == IntPtr.Zero || !GetClientRect(h, out var r))
                return;
            x.Ctl.Bounds = new System.Drawing.Rectangle(0, 0, Math.Max(1, r.Right - r.Left), Math.Max(1, r.Bottom - r.Top));
        }
        catch (Exception)
        {
            // Redimensionnement très fréquent : un contrôle en cours de fermeture est ignoré.
        }
    }

    Net? ExtraOwner(object? sender) => sender is CoreWebView2 wv ? nets.FirstOrDefault(n => n.Extras.Any(x => ReferenceEquals(x.Wv, wv)))
        : null;

    // Même règle que la vue principale : seuls les hôtes du réseau restent dans la fenêtre, le reste part dans le navigateur.
    void OnExtraNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        var n = ExtraOwner(sender);
        if (n != null && Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp
            || uri.Scheme == Uri.UriSchemeHttps) && !IsAllowed(n, uri))
        {
            e.Cancel = true;
            OpenExternal(uri);
        }
    }

    void OnExtraNewWindow(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        var n = ExtraOwner(sender);
        if (n == null)
            return;
        e.Handled = true;
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri))
            return;
        if (IsAllowed(n, uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            ((CoreWebView2)sender!).Navigate(uri.AbsoluteUri);
        else
            OpenExternal(uri);
    }

    // Les notifications restent l'affaire de la vue principale : refus ici, pas de doublon ni d'invite.
    void OnExtraPermission(object? sender, CoreWebView2PermissionRequestedEventArgs e)
    {
        if (e.PermissionKind != CoreWebView2PermissionKind.Notifications)
            return;
        e.State = CoreWebView2PermissionState.Deny;
        e.Handled = true;
    }
}
