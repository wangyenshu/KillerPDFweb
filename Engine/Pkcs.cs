// CMS signatures, enveloped data and RFC 3161 timestamps for the browser. The System.Security.Cryptography.Pkcs package does not run there,
// so these classes provide the parts that KillerPDF uses, under the same namespace.
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.Cms;
using Org.BouncyCastle.Cms;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Operators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Tsp;
using Org.BouncyCastle.Utilities.Collections;
using BcAttribute = Org.BouncyCastle.Asn1.Cms.Attribute;
using BcCertificate = Org.BouncyCastle.X509.X509Certificate;

namespace System.Security.Cryptography.Xml
{
    public struct X509IssuerSerial { public string IssuerName { get; set; } public string SerialNumber { get; set; } }
}

namespace System.Security.Cryptography.Pkcs
{
    /// <summary>Converts Bouncy Castle exceptions to the exception type that callers expect.</summary>
    internal static class Guard
    {
        internal static T Run<T>(Func<T> work)
        {
            try { return work(); }
            catch (Exception e) when (e is CmsException or CryptoException or TspException or Org.BouncyCastle.Security.GeneralSecurityException or IOException or ArgumentException or InvalidCastException or InvalidOperationException or NullReferenceException or IndexOutOfRangeException)
            { throw new CryptographicException(e.Message, e); }
        }
    }

    public sealed class ContentInfo(byte[] content) { public byte[] Content { get; } = content; }
    public sealed class AlgorithmIdentifier(Oid oid) { public Oid Oid { get; } = oid; }
    public enum SubjectIdentifierType { Unknown, IssuerAndSerialNumber, SubjectKeyIdentifier, NoSignature }
    public sealed class SubjectIdentifier(object? value) { public object? Value { get; } = value; }

    public sealed class AsnEncodedDataList : List<AsnEncodedData>;
    public sealed class CryptographicAttributeObject
    {
        internal CryptographicAttributeObject(BcAttribute from)
        {
            Oid = new Oid(from.AttrType.Id);
            foreach (var value in from.AttrValues) Values.Add(new AsnEncodedData(Oid, value.GetEncoded()));
        }
        public Oid Oid { get; }
        public AsnEncodedDataList Values { get; } = [];
    }
    public sealed class CryptographicAttributeObjectCollection : List<CryptographicAttributeObject>
    {
        internal static CryptographicAttributeObjectCollection From(AttributeTable? table)
        {
            var all = new CryptographicAttributeObjectCollection();
            if (table != null) foreach (var one in table.ToAttributes().GetAttributes()) all.Add(new(one));
            return all;
        }
    }

    public sealed class SignerInfo
    {
        private readonly SignedCms _of;
        private readonly int _index;
        internal SignerInfo(SignedCms of, int index) => (_of, _index) = (of, index);
        internal SignerInformation Inner => _of.Signers[_index];
        public X509Certificate2? Certificate => _of.CertificateOf(Inner) is { } found ? new(found) : null;
        public Oid DigestAlgorithm => new(Inner.DigestAlgorithmID.Algorithm.Id);
        public Oid SignatureAlgorithm => new(Inner.SignatureAlgorithm.Algorithm.Id);
        public CryptographicAttributeObjectCollection SignedAttributes => CryptographicAttributeObjectCollection.From(Inner.SignedAttributes);
        public CryptographicAttributeObjectCollection UnsignedAttributes => CryptographicAttributeObjectCollection.From(Inner.UnsignedAttributes);
        public byte[] GetSignature() => Inner.GetSignature();
        public void AddUnsignedAttribute(AsnEncodedData data)
        {
            var id = new DerObjectIdentifier(data.Oid!.Value!);
            var table = Inner.UnsignedAttributes ?? new AttributeTable(DerSet.Empty);
            _of.Replace(_index, SignerInformation.ReplaceUnsignedAttributes(Inner, table.Add(id, Asn1Object.FromByteArray(data.RawData))));
        }
    }

    public sealed class CmsSigner(X509Certificate2 certificate)
    {
        public CmsSigner(SubjectIdentifierType _, X509Certificate2 certificate, AsymmetricAlgorithm? key) : this(certificate) { }
        public X509Certificate2 Certificate { get; } = certificate;
        public Oid DigestAlgorithm { get; set; } = new("2.16.840.1.101.3.4.2.1");
        public X509IncludeOption IncludeOption { get; set; } = X509IncludeOption.ExcludeRoot;
        public AsnEncodedDataList SignedAttributes { get; } = [];
    }

    public sealed class SignedCms
    {
        private CmsSignedData? _data;
        private readonly byte[]? _content;
        internal List<SignerInformation> Signers { get; private set; } = [];
        public SignedCms() { }
        public SignedCms(ContentInfo content, bool detached) => _content = content.Content;
        internal SignedCms(CmsSignedData data) => Take(data);

        private CmsSignedData Data => _data ?? throw new InvalidOperationException("There is no CMS message here yet.");
        private void Take(CmsSignedData data)
        {
            _data = data;
            Signers = [.. data.GetSignerInfos().GetSigners()];
        }
        public void Decode(ReadOnlySpan<byte> encoded)
        {
            byte[] all = encoded.ToArray();
            // The space reserved for a signature in a PDF is larger than the signature and padded with zeros.
            Take(Guard.Run(() => _content is null ? new CmsSignedData(new Asn1InputStream(all)) : new CmsSignedData(new CmsProcessableByteArray(_content), new MemoryStream(all))));
        }
        public void Decode(byte[] encoded) => Decode(encoded.AsSpan());

        public List<SignerInfo> SignerInfos => [.. Signers.Select((_, i) => new SignerInfo(this, i))];
        public X509Certificate2Collection Certificates
        {
            get
            {
                var all = new X509Certificate2Collection();
                foreach (var one in Data.GetCertificates().EnumerateMatches(null)) all.Add(new(one));
                return all;
            }
        }
        internal BcCertificate? CertificateOf(SignerInformation signer) => Data.GetCertificates().EnumerateMatches(signer.SignerID).FirstOrDefault();

        public void CheckSignature(bool verifySignatureOnly)
        {
            if (Signers.Count == 0) throw new CryptographicException("The CMS message has no signer.");
            foreach (var signer in Signers)
            {
                var certificate = CertificateOf(signer) ?? throw new CryptographicException("The signer's certificate is not in the CMS message.");
                // Verify with the key only. Checking the certificate's validity period is the caller's responsibility.
                if (!Guard.Run(() => signer.Verify(certificate.GetPublicKey()))) throw new CryptographicException("The hash value is not correct.");
            }
        }

        internal void Replace(int index, SignerInformation signer)
        {
            var all = Signers.ToList();
            all[index] = signer;
            Take(CmsSignedData.ReplaceSigners(Data, new SignerInformationStore(all)));
        }
        public byte[] Encode() => Data.ContentInfo.GetEncoded(Asn1Encodable.Der);

        /// <summary>Produces the same signed attributes as .NET: content type, message digest and the caller's attributes.</summary>
        private sealed class Attributes(IEnumerable<AsnEncodedData> added) : CmsAttributeTableGenerator
        {
            public AttributeTable GetAttributes(IDictionary<CmsAttributeTableParameter, object> about)
            {
                var all = new Asn1EncodableVector(
                    new BcAttribute(CmsAttributes.ContentType, new DerSet((DerObjectIdentifier)about[CmsAttributeTableParameter.ContentType])),
                    new BcAttribute(CmsAttributes.MessageDigest, new DerSet(new DerOctetString((byte[])about[CmsAttributeTableParameter.Digest]))));
                foreach (var one in added) all.Add(new BcAttribute(new DerObjectIdentifier(one.Oid!.Value!), new DerSet(Asn1Object.FromByteArray(one.RawData))));
                return new AttributeTable(all);
            }
        }

        public void ComputeSignature(CmsSigner signer, bool silent)
        {
            var key = signer.Certificate.Key ?? throw new CryptographicException("The certificate has no private key.");
            string hash = signer.DigestAlgorithm.Value switch { "2.16.840.1.101.3.4.2.2" => "SHA384", "2.16.840.1.101.3.4.2.3" => "SHA512", _ => "SHA256" };
            string how = key switch
            {
                RsaKeyParameters => hash + "withRSA",
                ECPrivateKeyParameters => hash + "withECDSA",
                Ed25519PrivateKeyParameters => "Ed25519",
                _ => throw new CryptographicException("This kind of key cannot sign here."),
            };
            Take(Guard.Run(() =>
            {
                var maker = new CmsSignedDataGenerator();
                maker.AddSignerInfoGenerator(new SignerInfoGeneratorBuilder().WithSignedAttributeGenerator(new Attributes(signer.SignedAttributes)).Build(new Asn1SignatureFactory(how, key), signer.Certificate.Inner));
                maker.AddCertificates(CollectionUtilities.CreateStore<BcCertificate>([signer.Certificate.Inner, .. signer.Certificate.Companions]));
                return maker.Generate(new CmsProcessableByteArray(_content!), false);
            }));
        }
    }

    public sealed class CmsRecipient(SubjectIdentifierType type, X509Certificate2 certificate) { public SubjectIdentifierType RecipientIdentifierType => type; public X509Certificate2 Certificate => certificate; }

    public sealed class RecipientInfo
    {
        internal RecipientInfo(RecipientInformation inner) => Inner = inner;
        internal RecipientInformation Inner { get; }
        public SubjectIdentifier RecipientIdentifier => new(Inner.RecipientID switch
        {
            { SubjectKeyIdentifier: { } key } => Convert.ToHexString(Asn1OctetString.GetInstance(key).GetOctets()),
            { Issuer: { } issuer, SerialNumber: { } serial } => new X509IssuerSerial { IssuerName = new X500DistinguishedName(issuer).Name, SerialNumber = Convert.ToHexString(serial.ToByteArray()) },
            _ => null,
        });
    }

    public sealed class EnvelopedCms
    {
        private CmsEnvelopedData? _data;
        private readonly AlgorithmIdentifier? _cipher;
        public ContentInfo ContentInfo { get; private set; } = new([]);
        public EnvelopedCms() { }
        public EnvelopedCms(ContentInfo content, AlgorithmIdentifier cipher) => (ContentInfo, _cipher) = (content, cipher);
        public List<RecipientInfo> RecipientInfos => [.. (_data ?? throw new InvalidOperationException()).GetRecipientInfos().GetRecipients().Select(one => new RecipientInfo(one))];

        public void Encrypt(CmsRecipient recipient) => _data = Guard.Run(() =>
        {
            var maker = new CmsEnvelopedDataGenerator();
            maker.AddKeyTransRecipient(recipient.Certificate.Inner);
            return maker.Generate(new CmsProcessableByteArray(ContentInfo.Content), _cipher!.Oid.Value!);
        });
        public byte[] Encode() => _data!.GetEncoded();
        public void Decode(ReadOnlySpan<byte> encoded) { byte[] all = encoded.ToArray(); _data = Guard.Run(() => new CmsEnvelopedData(all)); }
        public void Decrypt(X509Certificate2Collection with)
        {
            foreach (var one in with.Where(c => c.Key != null))
                foreach (var info in _data!.GetRecipientInfos().GetRecipients())
                {
                    if (!info.RecipientID.Match(one.Inner)) continue;
                    ContentInfo = new(Guard.Run(() => info.GetContent(one.Key!)));
                    return;
                }
            throw new CryptographicException("The enveloped-data message does not contain the specified recipient.");
        }
        public void Decrypt(RecipientInfo info, AsymmetricAlgorithm key) => throw new CryptographicException("A key outside its certificate cannot be used here.");
    }

    public sealed class Rfc3161TimestampTokenInfo
    {
        internal Rfc3161TimestampTokenInfo(TimeStampTokenInfo info)
        {
            Timestamp = new DateTimeOffset(DateTime.SpecifyKind(info.GenTime, DateTimeKind.Utc));
            if (info.Accuracy is { } about) AccuracyInMicroseconds = (about.Seconds?.LongValueExact ?? 0) * 1_000_000 + (about.Millis?.LongValueExact ?? 0) * 1000 + (about.Micros?.LongValueExact ?? 0);
        }
        public DateTimeOffset Timestamp { get; }
        public long? AccuracyInMicroseconds { get; }
    }

    public sealed class Rfc3161TimestampToken
    {
        private readonly TimeStampToken _token;
        internal Rfc3161TimestampToken(TimeStampToken token) { _token = token; TokenInfo = new(token.TimeStampInfo); }
        public Rfc3161TimestampTokenInfo TokenInfo { get; }
        public SignedCms AsSignedCms() => new(_token.ToCmsSignedData());

        public static bool TryDecode(ReadOnlyMemory<byte> data, out Rfc3161TimestampToken? token, out int consumed)
        {
            (token, consumed) = (null, 0);
            try
            {
                // Use the encoded length, so that trailing data is detected.
                System.Formats.Asn1.AsnDecoder.ReadEncodedValue(data.Span, System.Formats.Asn1.AsnEncodingRules.BER, out _, out _, out int length);
                token = Guard.Run(() => new Rfc3161TimestampToken(new TimeStampToken(new CmsSignedData(data[..length].ToArray()))));
                consumed = length;
                return true;
            }
            catch (Exception e) when (e is CryptographicException or System.Formats.Asn1.AsnContentException) { return false; }
        }

        public bool VerifySignatureForData(ReadOnlySpan<byte> data, out X509Certificate2? signer, X509Certificate2Collection? extraCandidates = null)
        {
            signer = null;
            HashAlgorithmName hash;
            try { hash = Named(_token.TimeStampInfo.MessageImprintAlgOid); } catch (CryptographicException) { return false; }
            if (!CryptographicOperations.HashData(hash, data).AsSpan().SequenceEqual(_token.TimeStampInfo.GetMessageImprintDigest())) return false;
            var cms = _token.ToCmsSignedData();
            var found = cms.GetCertificates().EnumerateMatches(_token.SignerID).FirstOrDefault() ?? extraCandidates?.FirstOrDefault(c => _token.SignerID.Match(c.Inner))?.Inner;
            if (found is null) return false;
            try { _token.Validate(found); }
            catch (Exception e) when (e is TspException or CryptoException or Org.BouncyCastle.Security.GeneralSecurityException or ArgumentException) { return false; }
            signer = new(found);
            return true;
        }
        public bool VerifySignatureForSignerInfo(SignerInfo info, out X509Certificate2? signer, X509Certificate2Collection? extraCandidates = null) => VerifySignatureForData(info.GetSignature(), out signer, extraCandidates);

        internal static HashAlgorithmName Named(string oid) => oid switch
        {
            "1.3.14.3.2.26" => HashAlgorithmName.SHA1, "2.16.840.1.101.3.4.2.1" => HashAlgorithmName.SHA256, "2.16.840.1.101.3.4.2.2" => HashAlgorithmName.SHA384, "2.16.840.1.101.3.4.2.3" => HashAlgorithmName.SHA512,
            _ => throw new CryptographicException("The timestamp's hash algorithm is not known: " + oid),
        };
    }

    public sealed class Rfc3161TimestampRequest
    {
        private readonly TimeStampRequest _request;
        private Rfc3161TimestampRequest(TimeStampRequest request) => _request = request;
        public static Rfc3161TimestampRequest CreateFromSignerInfo(SignerInfo info, HashAlgorithmName hash, bool requestSignerCertificates = false, ReadOnlyMemory<byte>? nonce = null)
        {
            var maker = new TimeStampRequestGenerator();
            maker.SetCertReq(requestSignerCertificates);
            string oid = hash.Name switch { "SHA384" => "2.16.840.1.101.3.4.2.2", "SHA512" => "2.16.840.1.101.3.4.2.3", _ => "2.16.840.1.101.3.4.2.1" };
            byte[] digest = CryptographicOperations.HashData(hash, info.GetSignature());
            return new(nonce is { } once ? maker.Generate(oid, digest, new Org.BouncyCastle.Math.BigInteger(1, once.ToArray())) : maker.Generate(oid, digest));
        }
        public byte[] Encode() => _request.GetEncoded();
        public Rfc3161TimestampToken ProcessResponse(ReadOnlyMemory<byte> encoded, out int consumed)
        {
            consumed = encoded.Length;
            return Guard.Run(() =>
            {
                var said = new TimeStampResponse(encoded.ToArray());
                said.Validate(_request);
                return new Rfc3161TimestampToken(said.TimeStampToken ?? throw new CryptographicException("The timestamp server refused: " + said.GetStatusString()));
            });
        }
    }
}
