// language: C# 12, file: LinkNetwork.cs, target: Windows 11 / .NET 8, détecte ce qui empêche le téléphone de joindre le PC (profil réseau
// public, pare-feu)
using System;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
namespace PanneauxGlass.Link;

// publicProfile : une connexion active portant la route par défaut est classée « Public » par Windows.
// firewallRule : une règle entrante « autoriser » activée couvre cet exécutable (ou le port TCP 53317) pour un profil actif ;
//                null quand la stratégie du pare-feu n'a pas pu être lue.
internal readonly record struct LinkNetworkState(bool PublicProfile, bool? FirewallRule)
{
    internal bool Blocked => PublicProfile || FirewallRule == false;
}

// Lecture seule, sans droits d'administrateur : INetworkListManager (catégorie du réseau) et INetFwPolicy2 (règles), tous deux par
// COM tardif. Aucune règle n'est créée, aucun réglage du système n'est modifié.
internal static class LinkNetwork
{
    static readonly Guid NetworkListManager = new("DCB00C01-570F-4A9B-8D69-199FDBA5723B");
    const int NlmEnumConnected = 1, NlmCategoryPublic = 0;
    const int RuleDirectionIn = 1, RuleActionAllow = 1;

    internal static LinkNetworkState Probe(LinkLog? log = null, string? exePath = null, int port = 53317)
    {
        bool publicProfile = false;
        bool? rule = null;
        try
        {
            publicProfile = IsPublicProfile();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException
            or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            log?.Error("network", "network category probe FAILED", ex);
        }
        try
        {
            rule = HasInboundRule(exePath ?? Environment.ProcessPath ?? "", port);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException
            or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            log?.Error("network", "firewall rule probe FAILED", ex);
        }
        var state = new LinkNetworkState(publicProfile, rule);
        log?.Write("network", "publicProfile=" + publicProfile + " firewallRule=" + (rule?.ToString().ToLowerInvariant() ?? "unknown")
            + " exe=" + LinkLog.Clip(exePath ?? Environment.ProcessPath, 120));
        return state;
    }

    static bool IsPublicProfile()
    {
        var type = Type.GetTypeFromCLSID(NetworkListManager) ?? throw new NotSupportedException("INetworkListManager indisponible");
        dynamic manager = Activator.CreateInstance(type)!;
        try
        {
            // Interfaces portant une route par défaut : on ignore les réseaux virtuels (WSL, Hyper-V) sans passerelle.
            var gateways = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                    && n.GetIPProperties().GatewayAddresses.Any(g => !g.Address.Equals(System.Net.IPAddress.Any)
                    && !g.Address.Equals(System.Net.IPAddress.IPv6Any)))
                .Select(n => n.Id.Trim('{', '}').ToLowerInvariant()).ToHashSet();
            foreach (dynamic network in manager.GetNetworks(NlmEnumConnected))
            {
                if ((int)network.GetCategory() != NlmCategoryPublic)
                    continue;
                if (gateways.Count == 0 || OnGatewayAdapter(network, gateways))
                    return true;
            }
            return false;
        }
        finally { Marshal.FinalReleaseComObject((object)manager); }
    }

    // Si l'adaptateur d'une connexion ne peut pas être lu, on garde le réseau (mieux vaut un avertissement de trop qu'un oubli).
    static bool OnGatewayAdapter(dynamic network, System.Collections.Generic.HashSet<string> gateways)
    {
        try
        {
            foreach (dynamic connection in network.GetNetworkConnections())
            {
                string id = Convert.ToString((object)connection.GetAdapterId()) ?? "";
                if (gateways.Contains(id.Trim('{', '}').ToLowerInvariant()))
                    return true;
            }
            return false;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder
            .RuntimeBinderException or ArgumentException)
        {
            return true;
        }
    }

    static bool? HasInboundRule(string exe, int port)
    {
        var type = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
        if (type == null)
            return null;
        dynamic policy = Activator.CreateInstance(type)!;
        try
        {
            int active = (int)policy.CurrentProfileTypes;
            // Pare-feu éteint sur tous les profils actifs : rien ne bloque.
            if (new[] { 1, 2, 4 }.Where(p => (active & p) != 0).All(p => !(bool)policy.FirewallEnabled(p)) && active != 0)
                return true;
            foreach (dynamic rule in policy.Rules)
            {
                if (!(bool)rule.Enabled || (int)rule.Direction != RuleDirectionIn || (int)rule.Action != RuleActionAllow)
                    continue;
                if (((int)rule.Profiles & active) == 0)
                    continue;
                string? app = rule.ApplicationName as string;
                if (!string.IsNullOrEmpty(app))
                {
                    if (exe.Length > 0 && string.Equals(Environment.ExpandEnvironmentVariables(app), exe,
                        StringComparison.OrdinalIgnoreCase))
                        return true;
                    continue;
                }
                if (CoversPort(rule.LocalPorts as string, port) && (int)rule.Protocol is 6 or 256)
                    return true;
            }
            return false;
        }
        finally { Marshal.FinalReleaseComObject((object)policy); }
    }

    internal static bool CoversPort(string? ports, int port)
    {
        if (string.IsNullOrWhiteSpace(ports))
            return false;
        foreach (string token in ports.Split(','))
        {
            string t = token.Trim();
            if (t == "*")
                return true;
            int dash = t.IndexOf('-');
            if (dash > 0 && int.TryParse(t[..dash], out int lo) && int.TryParse(t[(dash + 1)..], out int hi))
            {
                if (port >= lo && port <= hi)
                    return true;
            }
            else if (int.TryParse(t, out int single) && single == port)
                return true;
        }
        return false;
    }
}
