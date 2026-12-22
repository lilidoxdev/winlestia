// Outils communs des tests Winlestia Link : dossier de données isolé (jamais %LOCALAPPDATA%), attente bornée, pair en mémoire.
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using PanneauxGlass.Link;
using PanneauxGlass.Link.KdeConnect;
namespace Winlestia.Tests.Link;

internal sealed class LinkSandbox : IDisposable
{
    readonly string? previous = Environment.GetEnvironmentVariable("WINLESTIA_DATA_DIR");
    internal TempDir Dir { get; } = new();

    internal LinkSandbox() => Environment.SetEnvironmentVariable("WINLESTIA_DATA_DIR", Dir.Path);

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("WINLESTIA_DATA_DIR", previous);
        Dir.Dispose();
    }

    internal LinkContext Context(string name, List<string>? notes = null)
    {
        var store = new LinkStore(Dir.Combine("link-" + name));
        return new LinkContext(store, name, Dir.Combine("inbox-" + name), () => { }, (t, b) => notes?.Add(t + "|" + b));
    }

    internal static async Task WaitUntil(Func<bool> condition, int milliseconds = 10000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (!condition())
        {
            if (DateTime.UtcNow > until)
                throw new TimeoutException("condition non atteinte");
            await Task.Delay(20);
        }
    }
}

internal sealed class KdePeer : IDisposable
{
    internal LinkContext Ctx { get; }
    internal KdeConnectService Service { get; }
    internal List<string> Notes { get; } = new();
    internal string Id => Service.DeviceId;

    internal KdePeer(LinkSandbox box, string name, TimeSpan? pairTimeout = null, Action<KdeOptions>? tweak = null)
    {
        Ctx = box.Context(name, Notes);
        var options = new KdeOptions
        {
            Port = 0, Discovery = false, PayloadPortStart = 0, PairTimeout = pairTimeout ?? TimeSpan.FromSeconds(30)
        };
        tweak?.Invoke(options);
        Service = new KdeConnectService(Ctx, options);
        Service.Start();
    }

    internal KdeDevice? View(KdePeer other) => Service.Find(other.Id);
    internal bool Paired(KdePeer other) => View(other)?.Machine.IsPaired == true && Ctx.Store.Find(other.Id) != null;

    public void Dispose() => Service.Dispose();
}
