// language: C# 12, file: QtShellBridge.Actions.Link.cs, target: Windows 11 / .NET 8, actions du pont : Winlestia Link (téléphone)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Threading;
using global::PanneauxGlass.Link;
namespace PanneauxGlass;

internal sealed partial class QtShellBridge
{
    // `dispatch` : les rappels réseau reviennent sur le fil de l'interface avant de toucher la file d'événements ou le ballon.
    LinkService NewLink(string dataDir) => new(new LinkOptions
    {
        LocalSend = { HoldApproval = () => Quiet },
        DataDir = dataDir,
        DeviceName = () => Store.State.LinkDeviceName is { Length: > 0 } n ? n : Environment.MachineName,
        Inbox = () => Store.State.LinkInbox is { Length: > 0 } i ? Environment.ExpandEnvironmentVariables(i) : LinkOptions.DefaultInbox()
    }, a => dispatcher.BeginInvoke(DispatcherPriority.Background, a), () => Send("link"),
        (title, body) => { if (!Quiet) (owner as Coordinator)?.Notify(title, body); });

    [BridgeAction("linkStatus")]
    void OnLinkStatus(BridgeCall c)
    {
        // L'état `link` accompagne chaque réponse (State) : rien d'autre à faire.
    }

    [BridgeAction("linkSetEnabled")]
    void OnLinkSetEnabled(BridgeCall c)
    {
        bool on = Flag(c.Args, "enabled");
        Store.State.LinkEnabled = on;
        Store.Save();
        link.SetEnabled(on);
    }

    [BridgeAction("linkPairAccept")]
    void OnLinkPairAccept(BridgeCall c) => link.PairDecision(Text(c.Args, "requestId"), true);

    [BridgeAction("linkPairReject")]
    void OnLinkPairReject(BridgeCall c) => link.PairDecision(Text(c.Args, "requestId"), false);

    [BridgeAction("linkPairRequest")]
    void OnLinkPairRequest(BridgeCall c) => link.PairRequest(Text(c.Args, "deviceId"));

    [BridgeAction("linkUnpair")]
    void OnLinkUnpair(BridgeCall c) => link.Unpair(Text(c.Args, "deviceId"));

    [BridgeAction("linkSendFiles")]
    void OnLinkSendFiles(BridgeCall c)
    {
        var paths = (StringList(c.Args, "paths") ?? new List<string>()).Where(Path.IsPathFullyQualified).ToList();
        if (paths.Count > 0)
            link.SendFiles(Text(c.Args, "deviceId"), paths);
    }

    // Carte de réception : annuler la réception en cours / fermer la carte terminée ou en erreur.
    [BridgeAction("linkTransferCancel")]
    void OnLinkTransferCancel(BridgeCall c) => link.CancelIncoming();

    [BridgeAction("linkTransferDismiss")]
    void OnLinkTransferDismiss(BridgeCall c) => link.DismissIncoming();

    [BridgeAction("linkOpenInbox")]
    void OnLinkOpenInbox(BridgeCall c) => link.OpenInbox();
}
