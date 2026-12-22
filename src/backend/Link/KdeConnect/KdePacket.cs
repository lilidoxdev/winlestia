// language: C# 12, file: KdePacket.cs, target: Windows 11 / .NET 8, paquets JSON ligne à ligne du protocole KDE Connect (v8)
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
namespace PanneauxGlass.Link.KdeConnect;

internal sealed class KdePacket
{
    internal const int MaxLine = 1 << 20;
    internal string Type { get; }
    internal JsonObject Body { get; }
    internal long? PayloadSize { get; set; }
    internal int? PayloadPort { get; set; }

    internal KdePacket(string type, JsonObject? body = null)
    {
        Type = type;
        Body = body ?? new JsonObject();
    }

    internal static KdePacket? TryParse(string line)
    {
        try
        {
            if (JsonNode.Parse(line) is not JsonObject root || root["type"] is not JsonValue t || !t.TryGetValue(out string? type)
                || string.IsNullOrEmpty(type))
                return null;
            var packet = new KdePacket(type, root["body"] as JsonObject ?? new JsonObject());
            if (root["payloadSize"] is JsonValue ps && ps.TryGetValue(out long size))
                packet.PayloadSize = size;
            if (root["payloadTransferInfo"] is JsonObject info && info["port"] is JsonValue pv && pv.TryGetValue(out int port))
                packet.PayloadPort = port;
            return packet;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    internal string ToLine()
    {
        var root = new JsonObject
        {
            ["id"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            ["type"] = Type,
            ["body"] = Body.DeepClone()
        };
        if (PayloadSize != null)
            root["payloadSize"] = PayloadSize;
        if (PayloadPort != null)
            root["payloadTransferInfo"] = new JsonObject { ["port"] = PayloadPort };
        return root.ToJsonString() + "\n";
    }

    internal string? Str(string key) => Body[key] is JsonValue v && v.TryGetValue(out string? s) ? s : null;
    internal bool? Flag(string key) => Body[key] is JsonValue v && v.TryGetValue(out bool b) ? b : null;
    // Un nombre écrit « 1.7e9 » ou « 12.0 » par un client reste un entier utilisable.
    internal long? Num(string key)
    {
        if (Body[key] is not JsonValue v)
            return null;
        if (v.TryGetValue(out long n))
            return n;
        return v.TryGetValue(out double d) && double.IsFinite(d) && Math.Abs(d) < 9e18 ? (long)d : null;
    }
}

internal sealed class KdeIdentity
{
    static readonly Regex IdPattern = new("^[A-Za-z0-9_-]{32,38}$", RegexOptions.Compiled);
    internal const int Version = 8, MinVersion = 7;
    internal static readonly string[] Incoming =
    {
        "kdeconnect.battery", "kdeconnect.ping", "kdeconnect.share.request", "kdeconnect.share.request.update", "kdeconnect.clipboard"
    };
    internal static readonly string[] Outgoing =
    {
        "kdeconnect.ping", "kdeconnect.share.request", "kdeconnect.battery.request", "kdeconnect.clipboard"
    };

    internal string DeviceId = "", Name = "", DeviceType = "phone";
    internal int ProtocolVersion;
    internal int TcpPort;
    internal string? TargetDeviceId;

    internal static bool ValidId(string? id) => id != null && IdPattern.IsMatch(id);

    internal static KdePacket Build(string deviceId, string name, int tcpPort, string? targetId = null)
    {
        var body = new JsonObject
        {
            ["deviceId"] = deviceId,
            ["deviceName"] = name,
            ["deviceType"] = "desktop",
            ["protocolVersion"] = Version,
            ["tcpPort"] = tcpPort,
            ["incomingCapabilities"] = new JsonArray(Incoming.Select(s => (JsonNode)JsonValue.Create(s)!).ToArray()),
            ["outgoingCapabilities"] = new JsonArray(Outgoing.Select(s => (JsonNode)JsonValue.Create(s)!).ToArray())
        };
        if (targetId != null)
        {
            body["targetDeviceId"] = targetId;
            body["targetProtocolVersion"] = Version;
        }
        return new KdePacket("kdeconnect.identity", body);
    }

    internal static KdeIdentity? From(KdePacket? packet)
    {
        if (packet == null || packet.Type != "kdeconnect.identity")
            return null;
        string? id = packet.Str("deviceId");
        long? version = packet.Num("protocolVersion");
        if (!ValidId(id) || version is null or < MinVersion or > Version)
            return null;
        return new KdeIdentity
        {
            DeviceId = id!,
            ProtocolVersion = (int)version.Value,
            Name = KdeNames.Sanitise(packet.Str("deviceName") ?? "", "Appareil"),
            DeviceType = KdeNames.Type(packet.Str("deviceType")),
            TcpPort = (int)(packet.Num("tcpPort") ?? 0),
            TargetDeviceId = packet.Str("targetDeviceId")
        };
    }
}

internal static class KdeNames
{
    internal static string Sanitise(string raw, string fallback) => LinkContext.SafeName(raw, fallback);
    internal static string Type(string? raw) => raw is "phone" or "tablet" or "desktop" or "laptop" or "tv" ? raw : "phone";
}

internal static class KdeCodes
{
    // 8 premiers caractères hexadécimaux de SHA-256(clés publiques triées, concaténées, puis l'horodatage en texte).
    // Ordre « alphabétique » : comparaison octet par octet des clés DER (SubjectPublicKeyInfo).
    // Sans horodatage (téléphone d'un ancien protocole) : seules les deux clés entrent dans le hachage.
    internal static string Verification(byte[] keyA, byte[] keyB, long? timestamp)
    {
        var (first, second) = ((ReadOnlySpan<byte>)keyA).SequenceCompareTo(keyB) <= 0 ? (keyA, keyB) : (keyB, keyA);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(first);
        hash.AppendData(second);
        if (timestamp != null)
            hash.AppendData(Encoding.UTF8.GetBytes(timestamp.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return Convert.ToHexString(hash.GetHashAndReset())[..8].ToLowerInvariant();
    }
}
