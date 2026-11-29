using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace MyWatchlist;

/// <summary>
/// Creates (and re-creates when needed) a self-signed HTTPS certificate valid for localhost, the machine's
/// host name and all of its current IPv4 LAN addresses, so phones on the same network can connect via https.
/// </summary>
public static class SelfSignedCertificate
{
    private const string FriendlyName = "MyWatchlist self-signed";

    public static X509Certificate2 LoadOrCreate(string pfxPath, IEnumerable<string> extraHostNames, ILogger logger)
    {
        var dnsNames = new SortedSet<string>(StringComparer.OrdinalIgnoreCase) { "localhost" };
        var host = Dns.GetHostName();
        dnsNames.Add(host);
        dnsNames.Add(host + ".local");
        foreach (var n in extraHostNames.Where(n => !string.IsNullOrWhiteSpace(n))) dnsNames.Add(n.Trim());

        var ips = new SortedSet<string> { IPAddress.Loopback.ToString() };
        foreach (var ip in GetLanAddresses()) ips.Add(ip.ToString());

        if (File.Exists(pfxPath))
        {
            try
            {
                var existing = X509CertificateLoader.LoadPkcs12FromFile(pfxPath, null, X509KeyStorageFlags.Exportable);
                if (Covers(existing, dnsNames, ips) && existing.NotAfter > DateTime.Now.AddDays(30))
                    return existing;
                logger.LogInformation("HTTPS certificate outdated (names/IPs changed or expiring) – creating a new one");
                existing.Dispose();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not load {Path}, creating a new certificate", pfxPath);
            }
        }

        using var key = RSA.Create(2048);
        var req = new CertificateRequest($"CN={host}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        foreach (var d in dnsNames) san.AddDnsName(d);
        foreach (var ip in ips) san.AddIpAddress(IPAddress.Parse(ip));
        req.CertificateExtensions.Add(san.Build());
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false)); // server auth
        req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));

        // Max ~825 days, otherwise Apple devices reject the certificate.
        using var created = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(800));
        if (OperatingSystem.IsWindows()) created.FriendlyName = FriendlyName;

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(pfxPath))!);
        File.WriteAllBytes(pfxPath, created.Export(X509ContentType.Pfx));
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(pfxPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        logger.LogInformation("Created self-signed HTTPS certificate for {Names} / {Ips} at {Path}",
            string.Join(", ", dnsNames), string.Join(", ", ips), pfxPath);

        // Re-load from PFX so the private key is usable by the TLS stack on every platform.
        return X509CertificateLoader.LoadPkcs12FromFile(pfxPath, null, X509KeyStorageFlags.Exportable);
    }

    private static bool Covers(X509Certificate2 cert, IEnumerable<string> dnsNames, IEnumerable<string> ips)
    {
        var ext = cert.Extensions.OfType<X509SubjectAlternativeNameExtension>().FirstOrDefault();
        if (ext is null) return false;
        var certDns = ext.EnumerateDnsNames().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var certIps = ext.EnumerateIPAddresses().Select(i => i.ToString()).ToHashSet();
        return dnsNames.All(certDns.Contains) && ips.All(certIps.Contains);
    }

    private static IEnumerable<IPAddress> GetLanAddresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a)
                        && !a.ToString().StartsWith("169.254.", StringComparison.Ordinal));
}
