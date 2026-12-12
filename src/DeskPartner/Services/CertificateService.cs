using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace DeskPartner.Services;

public static class CertificateService
{
    private static X509Certificate2? _cert;
    private static readonly object Sync = new();

    public static X509Certificate2 GetOrCreate()
    {
        lock (Sync)
        {
            if (_cert != null) return _cert;
            AppPaths.Ensure();

            if (File.Exists(AppPaths.CertFile))
            {
                try
                {
                    var protectedBytes = File.ReadAllBytes(AppPaths.CertFile);
                    var pfx = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
                    _cert = new X509Certificate2(pfx, (string?)null,
                        X509KeyStorageFlags.Exportable | X509KeyStorageFlags.UserKeySet);
                    if (_cert.HasPrivateKey)
                    {
                        AppState.I.S.TlsThumbprint = _cert.Thumbprint;
                        return _cert;
                    }
                }
                catch { /* regenerate below */ }
            }

            using var rsa = RSA.Create(2048);
            var req = new CertificateRequest(
                "CN=DeskPartner Device " + Environment.MachineName,
                rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

            req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
            req.CertificateExtensions.Add(new X509KeyUsageExtension(
                X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, false));
            req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
                new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false)); // serverAuth
            req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));

            var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
            var export = cert.Export(X509ContentType.Pfx);
            var prot = ProtectedData.Protect(export, null, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(AppPaths.CertFile, prot);

            _cert = new X509Certificate2(export, (string?)null,
                X509KeyStorageFlags.Exportable | X509KeyStorageFlags.UserKeySet);

            AppState.I.S.TlsThumbprint = _cert.Thumbprint;
            AppState.I.Save();
            return _cert;
        }
    }

    public static string Thumbprint => GetOrCreate().Thumbprint;

    public static bool MatchesPin(X509Certificate2? cert, string? expectedThumbprint)
    {
        if (cert == null) return false;
        if (string.IsNullOrEmpty(expectedThumbprint)) return true;
        return string.Equals(Normalize(cert.Thumbprint), Normalize(expectedThumbprint), StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalize(string s) => s.Replace(" ", "").Trim();
}
