using System;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace ClaudeSessions.Adapters.Bridge;

/// <summary>
/// The certificates of the bridge, made on this computer the first time and kept in one folder: an authority
/// of the user's own, which signs the others; the bridge's certificate; the certificate of the device, which
/// the device presents. Each side accepts only a certificate the authority signed, so no outside party is
/// involved and no other device can connect. The authority's private key never leaves the folder.
/// </summary>
public sealed class BridgeCertificates : IDisposable
{
    /// <summary>The authority, with its private key; it stays on this computer.</summary>
    public const string AuthorityKeyFile = "authority.pfx";

    /// <summary>The authority without its key, copied to the device so that it recognizes the bridge.</summary>
    public const string AuthorityFile = "authority.cer";

    /// <summary>The bridge's certificate and key.</summary>
    public const string ServerFile = "bridge.pfx";

    /// <summary>The device's certificate and key, copied to the device.</summary>
    public const string DeviceFile = "device.pfx";

    private const string ServerAuthentication = "1.3.6.1.5.5.7.3.1";
    private const string ClientAuthentication = "1.3.6.1.5.5.7.3.2";

    private BridgeCertificates(X509Certificate2 authority, X509Certificate2 server)
    {
        Authority = authority;
        Server = server;
    }

    /// <summary>Gets the authority.</summary>
    public X509Certificate2 Authority { get; }

    /// <summary>Gets the bridge's certificate, with its key.</summary>
    public X509Certificate2 Server { get; }

    /// <summary>Loads the certificates of a folder, making the missing ones.</summary>
    /// <param name="folder">The folder; created when missing.</param>
    /// <returns>The authority and the bridge's certificate; the device's certificate is left in the folder.</returns>
    public static BridgeCertificates LoadOrCreate(string folder)
    {
        Directory.CreateDirectory(folder);
        string authorityKey = Path.Combine(folder, AuthorityKeyFile);
        if (!File.Exists(authorityKey))
        {
            using X509Certificate2 created = CreateAuthority();
            File.WriteAllBytes(authorityKey, created.Export(X509ContentType.Pfx));
            File.WriteAllBytes(Path.Combine(folder, AuthorityFile), created.Export(X509ContentType.Cert));
            File.Delete(Path.Combine(folder, ServerFile));
            File.Delete(Path.Combine(folder, DeviceFile));
        }
        X509Certificate2 authority = X509CertificateLoader.LoadPkcs12FromFile(authorityKey, null);
        try
        {
            WriteIssued(authority, Path.Combine(folder, ServerFile), "ClaudeSessions bridge", ServerAuthentication);
            WriteIssued(authority, Path.Combine(folder, DeviceFile), "ClaudeSessions device", ClientAuthentication);
            return new BridgeCertificates(authority, X509CertificateLoader.LoadPkcs12FromFile(Path.Combine(folder, ServerFile), null));
        }
        catch
        {
            authority.Dispose();
            throw;
        }
    }

    /// <summary>Tells whether a certificate presented by the other side was signed by the authority.</summary>
    /// <param name="certificate">The certificate presented; null when none was.</param>
    /// <param name="authority">The authority.</param>
    /// <returns>True when the certificate chains to the authority alone and is valid now.</returns>
    public static bool IsIssuedBy(X509Certificate? certificate, X509Certificate2 authority)
    {
        if (certificate is null)
        {
            return false;
        }
        if (certificate is X509Certificate2 presented)
        {
            return ChainsTo(presented, authority);
        }
        using X509Certificate2 loaded = X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());
        return ChainsTo(loaded, authority);
    }

    /// <summary>Releases the certificates.</summary>
    public void Dispose()
    {
        Authority.Dispose();
        Server.Dispose();
    }

    private static bool ChainsTo(X509Certificate2 presented, X509Certificate2 authority)
    {
        using X509Chain chain = new();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(authority);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        return chain.Build(presented)
            && chain.ChainElements.Count == 2
            && chain.ChainElements[1].Certificate.RawDataMemory.Span.SequenceEqual(authority.RawDataMemory.Span);
    }

    private static X509Certificate2 CreateAuthority()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        CertificateRequest request = new("CN=ClaudeSessions bridge authority", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return request.CreateSelfSigned(now.AddDays(-1), now.AddYears(30));
    }

    // Writes a certificate signed by the authority, unless the file already holds one.
    private static void WriteIssued(X509Certificate2 authority, string path, string name, string usage)
    {
        if (File.Exists(path))
        {
            return;
        }
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        CertificateRequest request = new("CN=" + name, key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(usage)], false));
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(authority, true, false));
        DateTimeOffset now = DateTimeOffset.UtcNow;
        using X509Certificate2 signed = request.Create(authority, now.AddDays(-1), now.AddYears(20), RandomNumberGenerator.GetBytes(16));
        using X509Certificate2 withKey = signed.CopyWithPrivateKey(key);
        File.WriteAllBytes(path, withKey.Export(X509ContentType.Pfx));
    }
}
