// A web page cannot access the computer's certificate store, so this store is empty. Signing and opening certificate-protected files
// require a .pfx file.
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace KillerPDF.Services.Signing;

internal static class WindowsCertificateStore
{
    public static IReadOnlyList<X509Certificate2> ListSigningCertificates() => [];
    public static IReadOnlyList<X509Certificate2> ListEncryptionCertificates() => [];
    public static IReadOnlyList<X509Certificate2> ListDecryptionCertificates() => [];
}

internal sealed class StoreCertificateProvider(X509Certificate2 cert) : ICertificateProvider
{
    public string DisplayName => cert.GetNameInfo(X509NameType.SimpleName, forIssuer: false) is { Length: > 0 } name ? name : cert.Subject;
    public X509Certificate2 GetCertificate() => cert;
}

internal static class StoreKeys
{
    internal static RSA? ForDecryption(X509Certificate2 cert) => null;
    internal static AsymmetricAlgorithm? For(X509Certificate2 cert) => null;
}

internal static class Nss { internal static IReadOnlyList<X509Certificate2> TrustedAuthorities() => []; }
