// C# 12 / MusicHistory.cs / Historique local des morceaux reconnus (music-history.json dans le dossier de données) et secret AudD
// chiffré par DPAPI (portée utilisateur). Aucun son n'est conservé : seulement titre, artiste, pochette et lien.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Winlestia.Shared;

namespace PanneauxGlass.Music;

internal sealed class MusicHistory
{
    internal const int Max = 20;
    internal const string FileName = "music-history.json";
    readonly string path;
    readonly object gate = new();
    List<MusicTrack> items;

    internal MusicHistory(string dataDir)
    {
        path = Path.Combine(dataDir, FileName);
        items = Load(path);
    }

    internal IReadOnlyList<MusicTrack> Items
    {
        get
        {
            lock (gate)
                return items.ToArray();
        }
    }

    static List<MusicTrack> Load(string path)
    {
        try
        {
            if (!File.Exists(path))
                return new();
            return (JsonSerializer.Deserialize<List<MusicTrack>>(File.ReadAllText(path)) ?? new())
                .Where(t => t != null && !string.IsNullOrWhiteSpace(t.Title)).Take(Max).ToList();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Store.Log("Reconnaissance musicale : historique illisible, ignoré (" + ex.GetType().Name + ")");
            return new();
        }
    }

    // Le plus récent en tête ; un même morceau reconnu de nouveau remonte au lieu d'être dupliqué.
    internal void Add(MusicTrack track)
    {
        lock (gate)
        {
            items.RemoveAll(t => string.Equals(t.Title, track.Title, StringComparison.OrdinalIgnoreCase)
                && string.Equals(t.Artist, track.Artist, StringComparison.OrdinalIgnoreCase));
            items.Insert(0, track);
            if (items.Count > Max)
                items.RemoveRange(Max, items.Count - Max);
            Save();
        }
    }

    internal void Clear()
    {
        lock (gate)
        {
            items = new();
            Save();
        }
    }

    void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            AtomicFile.WriteAllText(path, JsonSerializer.Serialize(items));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Store.Log("Reconnaissance musicale : historique non enregistré (" + ex.GetType().Name + ")");
        }
    }
}

// DPAPI, portée utilisateur, sans interface : le texte chiffré n'est lisible que par la même session Windows.
internal static class MusicSecret
{
    const int UiForbidden = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    struct Blob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptProtectData(ref Blob input, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags,
        out Blob output);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags,
        out Blob output);

    [DllImport("kernel32.dll")]
    static extern IntPtr LocalFree(IntPtr memory);

    static byte[]? Run(byte[] data, bool protect)
    {
        var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            var input = new Blob { Size = data.Length, Data = handle.AddrOfPinnedObject() };
            bool ok = protect
                ? CryptProtectData(ref input, "Winlestia", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out var output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output);
            if (!ok)
                return null;
            try
            {
                var result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                return result;
            }
            finally
            {
                LocalFree(output.Data);
            }
        }
        finally
        {
            handle.Free();
        }
    }

    internal static string Protect(string secret)
    {
        if (string.IsNullOrEmpty(secret))
            return "";
        return Run(Encoding.UTF8.GetBytes(secret), true) is { } b ? Convert.ToBase64String(b) : "";
    }

    internal static string Unprotect(string stored)
    {
        if (string.IsNullOrEmpty(stored))
            return "";
        try
        {
            return Run(Convert.FromBase64String(stored), false) is { } b ? Encoding.UTF8.GetString(b) : "";
        }
        catch (FormatException)
        {
            return "";
        }
    }
}
