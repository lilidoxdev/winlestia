// language: C# 12, file: LinkStore.cs, target: Windows 11 / .NET 8, appareils associés et empreintes épinglées de Winlestia Link
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
namespace PanneauxGlass.Link;

// Associations d'anciennes versions : plus utilisées, gardées pour que l'enregistrement ne les efface pas.
internal sealed class PairedDevice
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Type { get; set; } = "phone";
    // SHA-256 (hex) du certificat DER épinglé à l'association.
    public string CertSha256 { get; set; } = "";
    public string SpkiBase64 { get; set; } = "";
}

internal sealed class LinkData
{
    public string DeviceId { get; set; } = "";
    public List<PairedDevice> Paired { get; set; } = new();
    // Appareils LocalSend déjà acceptés : empreinte -> alias.
    public Dictionary<string, string> LocalSend { get; set; } = new();
    // Ancien « toujours accepter » (empreinte -> alias) : conservé, mais n'évite plus aucune confirmation.
    public Dictionary<string, string> Trusted { get; set; } = new();
}

internal sealed class LinkStore
{
    readonly object gate = new();
    readonly string file;
    readonly LinkLog log;
    LinkData data;
    internal string Dir
    {
        get;
    }

    internal LinkStore(string dir)
    {
        Dir = dir;
        log = new LinkLog(dir);
        file = Path.Combine(dir, "link.json");
        data = Load();
    }

    LinkData Load()
    {
        try
        {
            if (File.Exists(file))
            {
                var d = JsonSerializer.Deserialize<LinkData>(File.ReadAllText(file));
                if (d != null)
                {
                    d.Paired ??= new();
                    d.LocalSend ??= new();
                    d.Trusted ??= new();
                    d.DeviceId ??= "";
                    return d;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Store.Log("Link: link.json illisible : " + ex.GetType().Name);
            log.Write("store", "link.json unreadable, starting empty : " + ex.GetType().Name);
        }
        return new LinkData();
    }

    void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            string tmp = file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(data));
            File.Move(tmp, file, true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Store.Log("Link: enregistrement impossible : " + ex.GetType().Name);
            log.Write("store", "link.json save FAILED : " + ex.GetType().Name);
        }
    }

    internal bool IsKnownLocalSend(string fingerprint)
    {
        lock (gate)
            return data.LocalSend.ContainsKey(fingerprint);
    }
    internal IReadOnlyDictionary<string, string> KnownLocalSend
    {
        get
        {
            lock (gate)
                return new Dictionary<string, string>(data.LocalSend);
        }
    }

    internal void RememberLocalSend(string fingerprint, string alias)
    {
        lock (gate)
        {
            data.LocalSend[fingerprint] = alias;
            Save();
        }
    }

    internal void ForgetLocalSend(string fingerprint)
    {
        lock (gate)
        {
            if (data.LocalSend.Remove(fingerprint))
                Save();
        }
    }

    internal bool IsTrusted(string fingerprint)
    {
        lock (gate)
            return data.Trusted.ContainsKey(fingerprint);
    }
    internal IReadOnlyDictionary<string, string> TrustedDevices
    {
        get
        {
            lock (gate)
                return new Dictionary<string, string>(data.Trusted);
        }
    }

    internal void RememberTrusted(string fingerprint, string alias)
    {
        lock (gate)
        {
            data.Trusted[fingerprint] = alias;
            Save();
        }
    }

    internal bool ForgetTrusted(string fingerprint)
    {
        lock (gate)
        {
            bool removed = data.Trusted.Remove(fingerprint);
            if (removed)
                Save();
            return removed;
        }
    }
}
