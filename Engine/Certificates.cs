// X.509 certificates, .pfx files and certificate chains for the browser, based on Bouncy Castle. Implements the parts of the .NET API that
// KillerPDF uses, with matching behavior.
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Pkcs;
using Org.BouncyCastle.X509;
using BcCertificate = Org.BouncyCastle.X509.X509Certificate;

namespace KillerPdf.Web.Crypto;

/// <summary>A distinguished name, formatted as in .NET, with the most specific component first.</summary>
public sealed class X500DistinguishedName
{
    private static readonly Dictionary<string, string> Short = new()
    {
        ["2.5.4.3"] = "CN", ["2.5.4.4"] = "SN", ["2.5.4.5"] = "SERIALNUMBER", ["2.5.4.6"] = "C", ["2.5.4.7"] = "L", ["2.5.4.8"] = "S", ["2.5.4.9"] = "STREET", ["2.5.4.10"] = "O", ["2.5.4.11"] = "OU",
        ["2.5.4.12"] = "T", ["2.5.4.17"] = "PostalCode", ["2.5.4.42"] = "G", ["0.9.2342.19200300.100.1.25"] = "DC", ["1.2.840.113549.1.9.1"] = "E", ["2.5.4.43"] = "I", ["2.5.4.46"] = "dnQualifier",
    };
    internal List<(string Oid, string Value)> Parts { get; } = [];
    public string Name { get; }
    public byte[] RawData { get; }
    internal X500DistinguishedName(X509Name name)
    {
        RawData = name.GetDerEncoded();
        var ids = name.GetOidList();
        var values = name.GetValueList();
        for (int i = 0; i < ids.Count; i++) Parts.Add((ids[i].Id, values[i].Replace(@"\,", ",").Replace(@"\+", "+").Replace(@"\""", "\"").Replace(@"\#", "#").Replace(@"\=", "=")));
        Name = string.Join(", ", Parts.AsEnumerable().Reverse().Select(p => (Short.TryGetValue(p.Oid, out string? s) ? s : "OID." + p.Oid) + "=" + Quoted(p.Value)));
    }
    private static string Quoted(string text) => text.Length == 0 || text.AsSpan().ContainsAny(",+=\"\n<>#;") || text[0] == ' ' || text[^1] == ' ' ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
    internal string? First(params string[] oids) => oids.Select(oid => Parts.LastOrDefault(p => p.Oid == oid).Value).FirstOrDefault(v => !string.IsNullOrEmpty(v));
}

public class X509Extension(string oid, byte[] raw, bool critical)
{
    public Oid Oid { get; } = new(oid);
    public byte[] RawData { get; } = raw;
    public bool Critical { get; } = critical;
}
public sealed class X509KeyUsageExtension(byte[] raw, bool critical) : X509Extension("2.5.29.15", raw, critical)
{
    public X509KeyUsageFlags KeyUsages { get; } = Read(raw);
    private static X509KeyUsageFlags Read(byte[] raw)
    {
        // Bit 0 (digitalSignature) maps to 0x80 in .NET, and bit 8 (decipherOnly) maps to 0x8000.
        byte[] bits = DerBitString.GetInstance(raw).GetBytes();
        return (X509KeyUsageFlags)((bits.Length > 0 ? bits[0] : 0) | (bits.Length > 1 ? bits[1] << 8 : 0));
    }
}
public sealed class X509SubjectKeyIdentifierExtension(byte[] raw, bool critical) : X509Extension("2.5.29.14", raw, critical)
{ public string? SubjectKeyIdentifier { get; } = Convert.ToHexString(Asn1OctetString.GetInstance(raw).GetOctets()); }
public sealed class X509EnhancedKeyUsageExtension(byte[] raw, bool critical) : X509Extension("2.5.29.37", raw, critical)
{
    public OidCollection EnhancedKeyUsages { get; } = Read(raw);
    private static OidCollection Read(byte[] raw)
    {
        var all = new OidCollection();
        foreach (var use in ExtendedKeyUsage.GetInstance(Asn1Object.FromByteArray(raw)).GetAllUsages()) all.Add(new Oid(use.Id));
        return all;
    }
}
public sealed class X509BasicConstraintsExtension(byte[] raw, bool critical) : X509Extension("2.5.29.19", raw, critical)
{ public bool CertificateAuthority { get; } = BasicConstraints.GetInstance(Asn1Object.FromByteArray(raw)).IsCA(); }

public sealed class X509ExtensionList : List<X509Extension> { public X509Extension? this[string oid] => Find(e => e.Oid.Value == oid); }

public sealed class X509Certificate2 : IDisposable
{
    internal BcCertificate Inner { get; }
    internal AsymmetricKeyParameter? Key { get; }
    /// <summary>The other certificates in the source file, which are embedded in signatures.</summary>
    internal IReadOnlyList<BcCertificate> Companions { get; } = [];
    internal X509Certificate2(BcCertificate inner, AsymmetricKeyParameter? key = null, IReadOnlyList<BcCertificate>? companions = null)
    {
        (Inner, Key, Companions) = (inner, key, companions ?? []);
        RawData = inner.GetEncoded();
        SubjectName = new(inner.SubjectDN);
        IssuerName = new(inner.IssuerDN);
        Extensions = ReadExtensions(inner);
    }

    /// <summary>Authenticode information, which the shared code uses only on Windows.</summary>
    public X509Certificate2(System.Security.Cryptography.X509Certificates.X509Certificate _) => throw new PlatformNotSupportedException();

    public byte[] RawData { get; }
    public ReadOnlyMemory<byte> RawDataMemory => RawData;
    public X500DistinguishedName SubjectName { get; }
    public X500DistinguishedName IssuerName { get; }
    public string Subject => SubjectName.Name;
    public string Issuer => IssuerName.Name;
    public string SerialNumber => Convert.ToHexString(Inner.SerialNumber.ToByteArray());
    public string Thumbprint => Convert.ToHexString(SHA1.HashData(RawData));
    public DateTime NotBefore => Inner.NotBefore.ToLocalTime();
    public DateTime NotAfter => Inner.NotAfter.ToLocalTime();
    public int Version => Inner.Version;
    public bool HasPrivateKey => Key != null;
    public X509ExtensionList Extensions { get; }
    public string GetCertHashString(HashAlgorithmName hash) => Convert.ToHexString(CryptographicOperations.HashData(hash, RawData));

    public string GetNameInfo(X509NameType type, bool forIssuer)
    {
        var name = forIssuer ? IssuerName : SubjectName;
        return type switch
        {
            X509NameType.SimpleName => name.First("2.5.4.3", "2.5.4.11", "2.5.4.10", "1.2.840.113549.1.9.1") ?? name.Parts.LastOrDefault().Value ?? "",
            X509NameType.EmailName => name.First("1.2.840.113549.1.9.1") ?? "",
            _ => name.First("2.5.4.3") ?? "",
        };
    }

    /// <summary>The RSA key, or null if the certificate has another type of key.</summary>
    public RSA? GetRSAPublicKey() => Inner.GetPublicKey() is RsaKeyParameters rsa ? new PublicRsa(rsa) : null;
    private sealed class PublicRsa : RSA
    {
        private readonly RsaKeyParameters _key;
        internal PublicRsa(RsaKeyParameters key) { _key = key; KeySizeValue = key.Modulus.BitLength; }
        public override RSAParameters ExportParameters(bool includePrivateParameters) => includePrivateParameters ? throw new CryptographicException("There is only a public key.")
            : new() { Modulus = _key.Modulus.ToByteArrayUnsigned(), Exponent = _key.Exponent.ToByteArrayUnsigned() };
        public override void ImportParameters(RSAParameters parameters) => throw new NotSupportedException();
    }

    private static X509ExtensionList ReadExtensions(BcCertificate from)
    {
        var all = new X509ExtensionList();
        if (from.CertificateStructure.TbsCertificate.Extensions is not { } extensions) return all;
        foreach (DerObjectIdentifier id in extensions.GetExtensionOids())
        {
            var one = extensions.GetExtension(id);
            byte[] raw = one.Value.GetOctets();
            try
            {
                all.Add(id.Id switch
                {
                    "2.5.29.15" => new X509KeyUsageExtension(raw, one.IsCritical),
                    "2.5.29.14" => new X509SubjectKeyIdentifierExtension(raw, one.IsCritical),
                    "2.5.29.37" => new X509EnhancedKeyUsageExtension(raw, one.IsCritical),
                    "2.5.29.19" => new X509BasicConstraintsExtension(raw, one.IsCritical),
                    _ => new X509Extension(id.Id, raw, one.IsCritical),
                });
            }
            catch (Exception e) when (e is ArgumentException or IOException or InvalidCastException) { throw new CryptographicException("A certificate extension is malformed.", e); }
        }
        return all;
    }

    public static X509Certificate2 CreateFromPem(ReadOnlySpan<char> text)
    {
        const string From = "-----BEGIN CERTIFICATE-----", To = "-----END CERTIFICATE-----";
        int start = text.IndexOf(From), end = text.IndexOf(To);
        if (start < 0 || end < start) throw new CryptographicException("The PEM text holds no certificate.");
        try { return X509CertificateLoader.LoadCertificate(Convert.FromBase64String(text[(start + From.Length)..end].ToString())); }
        catch (FormatException e) { throw new CryptographicException("The PEM text holds no certificate.", e); }
    }

    public static X509ContentType GetCertContentType(byte[] data)
    {
        try { using (X509CertificateLoader.LoadCertificate(data)) return X509ContentType.Cert; } catch (CryptographicException) { }
        try
        {
            var all = Asn1Sequence.GetInstance(Asn1Object.FromByteArray(data));
            if (all.Count > 0 && all[0] is DerInteger) return X509ContentType.Pfx;
            if (all.Count > 0 && all[0] is DerObjectIdentifier) return X509ContentType.Pkcs7;
        }
        catch (Exception e) when (e is IOException or ArgumentException or InvalidCastException) { throw new CryptographicException("The data is not a certificate.", e); }
        throw new CryptographicException("The data is not a certificate.");
    }

    public void Dispose() { }
    public override bool Equals(object? other) => other is X509Certificate2 one && one.Inner.Equals(Inner);
    public override int GetHashCode() => Inner.GetHashCode();
    public override string ToString() => Subject;
}

public sealed class X509Certificate2Collection : List<X509Certificate2>
{
    public X509Certificate2Collection() { }
    public X509Certificate2Collection(X509Certificate2 one) => Add(one);
}

public static class X509CertificateLoader
{
    public static X509Certificate2 LoadCertificate(byte[] data) => LoadCertificate(data.AsSpan());
    public static X509Certificate2 LoadCertificate(ReadOnlySpan<byte> data)
    {
        try
        {
            if (data.Length > 0 && data[0] == '-') return X509Certificate2.CreateFromPem(System.Text.Encoding.ASCII.GetString(data));
            return new(new BcCertificate(X509CertificateStructure.GetInstance(Asn1Object.FromByteArray(data.ToArray()))));
        }
        catch (Exception e) when (e is IOException or ArgumentException or InvalidCastException or Org.BouncyCastle.Security.GeneralSecurityException or InvalidOperationException or NullReferenceException)
        { throw new CryptographicException("The data is not a certificate.", e); }
    }
    public static X509Certificate2 LoadCertificateFromFile(string path) => LoadCertificate(File.ReadAllBytes(path));

    public static X509Certificate2 LoadPkcs12FromFile(string path, string? password, X509KeyStorageFlags flags = default) => LoadPkcs12(File.ReadAllBytes(path), password, flags);
    public static X509Certificate2 LoadPkcs12(byte[] data, string? password, X509KeyStorageFlags flags = default)
    {
        try
        {
            var store = new Pkcs12StoreBuilder().Build();
            store.Load(new MemoryStream(data), (password ?? "").ToCharArray());
            // Use the certificate that has a private key as the file's main certificate.
            string? named = store.Aliases.FirstOrDefault(store.IsKeyEntry);
            if (named != null && store.GetCertificateChain(named) is { Length: > 0 } chain)
            {
                var others = store.Aliases.Where(store.IsCertificateEntry).Select(alias => store.GetCertificate(alias).Certificate).Concat(chain.Skip(1).Select(link => link.Certificate)).Distinct();
                return new(chain[0].Certificate, store.GetKey(named).Key, [.. others.Where(other => !other.Equals(chain[0].Certificate))]);
            }
            if (store.Aliases.FirstOrDefault(store.IsCertificateEntry) is { } only) return new(store.GetCertificate(only).Certificate);
        }
        catch (Exception e) when (e is IOException or ArgumentException or InvalidCastException or CryptoException or Org.BouncyCastle.Security.GeneralSecurityException or InvalidOperationException)
        { throw new CryptographicException("The specified password is not correct, or the file is damaged.", e); }
        throw new CryptographicException("The file holds no certificate.");
    }
}

/// <summary>Empty certificate store. Browsers do not give pages access to the computer's certificates.</summary>
public sealed class X509Store(StoreName name, StoreLocation location) : IDisposable
{
    public void Open(OpenFlags flags) => throw new CryptographicException($"The {location} {name} store is not available in a browser.");
    public X509Certificate2Collection Certificates { get; } = [];
    public void Dispose() { }
}

public sealed class X509ChainElement
{
    internal X509ChainElement(X509Certificate2 certificate) => Certificate = certificate;
    public X509Certificate2 Certificate { get; }
    internal List<X509ChainStatus> Problems { get; } = [];
    public X509ChainStatus[] ChainElementStatus => [.. Problems];
}
public sealed class X509ChainSettings
{
    public X509RevocationMode RevocationMode { get; set; } = X509RevocationMode.Online;
    public X509RevocationFlag RevocationFlag { get; set; }
    public DateTime VerificationTime { get; set; } = DateTime.Now;
    public X509VerificationFlags VerificationFlags { get; set; }
    public TimeSpan UrlRetrievalTimeout { get; set; }
    public bool DisableCertificateDownloads { get; set; }
    public OidCollection ApplicationPolicy { get; } = [];
    public X509Certificate2Collection ExtraStore { get; } = [];
    public X509ChainTrustMode TrustMode { get; set; }
    public X509Certificate2Collection CustomTrustStore { get; } = [];
}

/// <summary>Builds a chain from the supplied certificates. The system's trusted roots are not accessible, so a chain is trusted only if it
/// ends in a root from the app's certificate catalog. Revocation cannot be checked and is reported as unknown.</summary>
public sealed class X509Chain : IDisposable
{
    public X509ChainSettings ChainPolicy { get; } = new();
    public List<X509ChainElement> ChainElements { get; } = [];
    public X509ChainStatus[] ChainStatus { get; private set; } = [];

    public bool Build(X509Certificate2 certificate)
    {
        ChainElements.Clear();
        var pool = ChainPolicy.ExtraStore.Concat(ChainPolicy.CustomTrustStore).Concat(certificate.Companions.Select(other => new X509Certificate2(other))).ToList();
        for (var at = certificate; ;)
        {
            var element = new X509ChainElement(at);
            ChainElements.Add(element);
            if (IsRoot(at))
            {
                if (!SignedBy(at, at)) Problem(element, X509ChainStatusFlags.NotSignatureValid, "The signature of the certificate cannot be verified.");
                if (ChainPolicy.TrustMode != X509ChainTrustMode.CustomRootTrust || !ChainPolicy.CustomTrustStore.Contains(at))
                    Problem(element, X509ChainStatusFlags.UntrustedRoot, "A certificate chain processed, but terminated in a root certificate which is not trusted by the trust provider.");
                break;
            }
            var issuer = pool.FirstOrDefault(other => other.SubjectName.RawData.AsSpan().SequenceEqual(at.IssuerName.RawData) && SignedBy(at, other) && !ChainElements.Any(known => known.Certificate.Equals(other)));
            if (issuer is null || ChainElements.Count > 12)
            {
                Problem(element, X509ChainStatusFlags.PartialChain, "A certificate chain could not be built to a trusted root authority.");
                break;
            }
            // Issuers must be marked as certificate authorities. Roots older than X.509 version 3 have no extensions and are exempt.
            bool old = issuer.Version < 3 && IsRoot(issuer);
            if (!old && issuer.Extensions.OfType<X509BasicConstraintsExtension>().FirstOrDefault() is not { CertificateAuthority: true }
                || issuer.Extensions.OfType<X509KeyUsageExtension>().FirstOrDefault() is { } use && (use.KeyUsages & X509KeyUsageFlags.KeyCertSign) == 0)
                Problem(element, X509ChainStatusFlags.InvalidBasicConstraints, "A certificate's basic constraint extension has not been observed.");
            at = issuer;
        }
        DateTime time = ChainPolicy.VerificationTime.ToUniversalTime();
        foreach (var element in ChainElements)
            if (time < element.Certificate.NotBefore.ToUniversalTime() || time > element.Certificate.NotAfter.ToUniversalTime())
                Problem(element, X509ChainStatusFlags.NotTimeValid, "A required certificate is not within its validity period when verifying against the current system clock or the timestamp in the signed file.");
        if (ChainPolicy.RevocationMode != X509RevocationMode.NoCheck)
            foreach (var element in ChainElements.Where(e => !IsRoot(e.Certificate)))
                Problem(element, X509ChainStatusFlags.RevocationStatusUnknown | X509ChainStatusFlags.OfflineRevocation, "The revocation function was unable to check revocation for the certificate.");
        foreach (var wanted in ChainPolicy.ApplicationPolicy)
            if (certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().FirstOrDefault() is { } use && !use.EnhancedKeyUsages.Cast<Oid>().Any(oid => oid.Value == wanted.Value || oid.Value == "2.5.29.37.0"))
                Problem(ChainElements[0], X509ChainStatusFlags.NotValidForUsage, "The certificate is not valid for the requested usage.");
        ChainStatus = [.. ChainElements.SelectMany(e => e.Problems).DistinctBy(p => p.Status)];
        return ChainStatus.Length == 0;
    }
    private static void Problem(X509ChainElement element, X509ChainStatusFlags flag, string text) => element.Problems.Add(new() { Status = flag, StatusInformation = text });
    private static bool IsRoot(X509Certificate2 one) => one.SubjectName.RawData.AsSpan().SequenceEqual(one.IssuerName.RawData);
    private static bool SignedBy(X509Certificate2 one, X509Certificate2 issuer)
    {
        try { one.Inner.Verify(issuer.Inner.GetPublicKey()); return true; }
        catch (Exception e) when (e is Org.BouncyCastle.Security.GeneralSecurityException or ArgumentException or InvalidOperationException or IOException) { return false; }
    }
    public void Dispose() { }
}
