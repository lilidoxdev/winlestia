// language: C# 12, file: LinkCertificates.cs, target: Windows 11 / .NET 8, certificats auto-signés de Winlestia Link
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
namespace PanneauxGlass.Link;

internal static class LinkCertificates
{
    // SChannel n'utilise pas une clé purement éphémère : on ré-importe le PFX (clé temporaire, supprimée avec l'objet, non exportable).
    const X509KeyStorageFlags Flags = X509KeyStorageFlags.UserKeySet;
    static readonly byte[] Magic = { (byte)'W', (byte)'L', (byte)'P', (byte)'1' };

    internal static X509Certificate2 Create(string subject) => Create(subject, out _);

    internal static X509Certificate2 Create(string subject, out byte[] pfx)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection
        {
            new Oid("1.3.6.1.5.5.7.3.1"), new Oid("1.3.6.1.5.5.7.3.2")
        }, false));
        var now = DateTimeOffset.UtcNow;
        using var temporary = request.CreateSelfSigned(now.AddDays(-1), now.AddYears(10));
        pfx = temporary.Export(X509ContentType.Pfx);
        return Reload(pfx);
    }

    static X509Certificate2 Reload(byte[] pfx) => new X509Certificate2(pfx, (string?)null, Flags);

    // Fichier = « WLP1 » + blob DPAPI (portée utilisateur). Un ancien PFX en clair est lu puis réécrit protégé.
    internal static bool IsProtected(byte[] file) => file.Length > Magic.Length && file.AsSpan(0, Magic.Length).SequenceEqual(Magic);

    // Charge le PFX persistant ou en crée un ; `accept` rejette un certificat qui ne correspond plus (autre deviceId, expiré).
    internal static X509Certificate2 LoadOrCreate(string path, string subject, Func<X509Certificate2, bool> accept)
    {
        try
        {
            if (File.Exists(path))
            {
                byte[] file = File.ReadAllBytes(path);
                bool legacy = !IsProtected(file);
                byte[]? pfx = legacy ? file : Unprotect(file.AsSpan(Magic.Length).ToArray());
                if (pfx == null)
                    Note(path, "Link: certificat non déchiffrable, régénéré");
                else
                {
                    var loaded = Reload(pfx);
                    if (loaded.HasPrivateKey && loaded.NotAfter > DateTime.Now.AddDays(30) && accept(loaded))
                    {
                        if (legacy)
                            Save(path, pfx);
                        return loaded;
                    }
                    loaded.Dispose();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or CryptographicException or UnauthorizedAccessException)
        {
            Note(path, "Link: certificat illisible, régénéré : " + ex.GetType().Name);
        }
        var cert = Create(subject, out byte[] fresh);
        Save(path, fresh);
        return cert;
    }

    // Même message dans glass.log et link.log (jamais de matériel de certificat).
    static void Note(string path, string message)
    {
        Store.Log(message);
        new LinkLog(Path.GetDirectoryName(path) ?? "").Write("cert", message);
    }

    static void Save(string path, byte[] pfx)
    {
        try
        {
            byte[]? blob = Protect(pfx);
            if (blob == null)
            {
                Note(path, "Link: certificat non enregistré (protection indisponible)");
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string tmp = path + ".tmp";
            File.WriteAllBytes(tmp, Magic.Concat(blob).ToArray());
            File.Move(tmp, path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Note(path, "Link: certificat non enregistré : " + ex.GetType().Name);
        }
    }

    // ---- DPAPI (crypt32), portée utilisateur, sans interface ----

    [StructLayout(LayoutKind.Sequential)]
    struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    const int UiForbidden = 0x1;

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptProtectData(ref DataBlob input, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob output);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptUnprotectData(ref DataBlob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob output);

    [DllImport("kernel32.dll")]
    static extern IntPtr LocalFree(IntPtr handle);

    internal static byte[]? Protect(byte[] data) => Transform(data, true);
    internal static byte[]? Unprotect(byte[] data) => Transform(data, false);

    static byte[]? Transform(byte[] data, bool protect)
    {
        var input = new DataBlob { Size = data.Length, Data = Marshal.AllocHGlobal(Math.Max(1, data.Length)) };
        try
        {
            Marshal.Copy(data, 0, input.Data, data.Length);
            DataBlob output;
            bool ok = protect
                ? CryptProtectData(ref input, "Winlestia Link", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output);
            if (!ok)
                return null;
            try
            {
                var result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                return result;
            }
            finally { LocalFree(output.Data); }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
        finally { Marshal.FreeHGlobal(input.Data); }
    }

    internal static string Sha256Hex(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    internal static string Fingerprint(X509Certificate cert) => Sha256Hex(cert.GetRawCertData());
    internal static byte[] PublicKey(X509Certificate2 cert) => cert.PublicKey.ExportSubjectPublicKeyInfo();
}
