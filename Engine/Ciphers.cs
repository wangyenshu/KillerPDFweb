// MD5 and AES, which encrypted PDFs require. In the browser, .NET does not support MD5 and supports AES only in CBC mode, at low speed.
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Parameters;

namespace KillerPdf.Web.Crypto;

public static class MD5
{
    public static byte[] HashData(ReadOnlySpan<byte> data)
    {
        var digest = new MD5Digest();
        digest.BlockUpdate(data);
        byte[] hash = new byte[16];
        digest.DoFinal(hash);
        return hash;
    }
    public static byte[] HashData(byte[] data) => HashData(data.AsSpan());
}

public sealed class Aes : IDisposable
{
    private Aes() { }
    public static Aes Create() => new();
    public int KeySize { get; set; } = 256;
    public int BlockSize { get; set; } = 128;
    public CipherMode Mode { get; set; } = CipherMode.CBC;
    public PaddingMode Padding { get; set; } = PaddingMode.PKCS7;
    public byte[] Key { get; set; } = [];
    public byte[] IV { get; set; } = new byte[16];
    public void Dispose() => CryptographicOperations.ZeroMemory(Key.Length > 0 && _own ? Key : []);
    private readonly bool _own = false;   // the key array belongs to the caller

    public byte[] EncryptCbc(ReadOnlySpan<byte> clear, ReadOnlySpan<byte> iv, PaddingMode padding = PaddingMode.PKCS7) => Encrypt(Cbc(true, iv), clear, padding);
    public byte[] DecryptCbc(ReadOnlySpan<byte> secret, ReadOnlySpan<byte> iv, PaddingMode padding = PaddingMode.PKCS7) => Decrypt(Cbc(false, iv), secret, padding);
    public byte[] EncryptEcb(ReadOnlySpan<byte> clear, PaddingMode padding) => Encrypt(Ecb(true), clear, padding);
    public byte[] DecryptEcb(ReadOnlySpan<byte> secret, PaddingMode padding) => Decrypt(Ecb(false), secret, padding);

    private IBlockCipherMode Cbc(bool encrypt, ReadOnlySpan<byte> iv)
    {
        var cipher = new CbcBlockCipher(AesUtilities());
        cipher.Init(encrypt, new ParametersWithIV(new KeyParameter(Key), iv));
        return cipher;
    }
    private IBlockCipherMode Ecb(bool encrypt)
    {
        var cipher = new EcbBlockCipher(AesUtilities());
        cipher.Init(encrypt, new KeyParameter(Key));
        return cipher;
    }
    private static IBlockCipher AesUtilities() => Org.BouncyCastle.Crypto.AesUtilities.CreateEngine();

    private static byte[] Encrypt(IBlockCipherMode cipher, ReadOnlySpan<byte> clear, PaddingMode padding)
    {
        int pad = padding == PaddingMode.PKCS7 ? 16 - clear.Length % 16 : 0;
        if (padding == PaddingMode.None && clear.Length % 16 != 0) throw new CryptographicException("The input data is not a complete block.");
        byte[] whole = new byte[clear.Length + pad];
        clear.CopyTo(whole);
        whole.AsSpan(clear.Length).Fill((byte)pad);
        byte[] secret = new byte[whole.Length];
        for (int at = 0; at < whole.Length; at += 16) cipher.ProcessBlock(whole.AsSpan(at, 16), secret.AsSpan(at, 16));
        return secret;
    }

    private static byte[] Decrypt(IBlockCipherMode cipher, ReadOnlySpan<byte> secret, PaddingMode padding)
    {
        if (secret.Length % 16 != 0) throw new CryptographicException("The input data is not a complete block.");
        byte[] clear = new byte[secret.Length];
        for (int at = 0; at < clear.Length; at += 16) cipher.ProcessBlock(secret.Slice(at, 16), clear.AsSpan(at, 16));
        if (padding != PaddingMode.PKCS7 || clear.Length == 0) return clear;
        int pad = clear[^1];
        if (pad is < 1 or > 16 || clear.AsSpan(clear.Length - pad).ContainsAnyExcept((byte)pad)) throw new CryptographicException("Padding is invalid and cannot be removed.");
        return clear[..^pad];
    }
}

public sealed class AesGcm(byte[] key, int tagSizeInBytes) : IDisposable
{
    public void Encrypt(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> clear, Span<byte> secret, Span<byte> tag)
    {
        byte[] both = Run(true, nonce, clear);
        both.AsSpan(0, clear.Length).CopyTo(secret);
        both.AsSpan(clear.Length).CopyTo(tag);
    }
    public void Decrypt(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> secret, ReadOnlySpan<byte> tag, Span<byte> clear)
    {
        byte[] both = [.. secret, .. tag];
        try { Run(false, nonce, both).CopyTo(clear); }
        catch (InvalidCipherTextException e) { throw new CryptographicException("The computed authentication tag did not match the input authentication tag.", e); }
    }
    private byte[] Run(bool encrypt, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> data)
    {
        var cipher = new GcmBlockCipher(Org.BouncyCastle.Crypto.AesUtilities.CreateEngine());
        cipher.Init(encrypt, new AeadParameters(new KeyParameter(key), tagSizeInBytes * 8, nonce.ToArray()));
        byte[] made = new byte[cipher.GetOutputSize(data.Length)];
        int done = cipher.ProcessBytes(data, made);
        cipher.DoFinal(made.AsSpan(done));
        return made;
    }
    public void Dispose() { }
}
