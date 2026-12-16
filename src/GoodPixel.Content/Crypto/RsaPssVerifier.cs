using System.Numerics;
using System.Security.Cryptography;

namespace GoodPixel.Content.Crypto;

/// <summary>
/// RSA-PSS (SHA-256, MGF1-SHA-256, public exponent 65537) signature verification for Arweave RSA owners.
/// The platform verifier is tried first (salt length 32, used by WebCrypto signers). Because the Node.js
/// arweave-js driver signs with the maximum salt length, an RFC 8017 §9.1.2 EMSA-PSS-VERIFY with automatic
/// salt-length recovery is used as a fallback; only the RSA public operation and SHA-256 come from the platform.
/// </summary>
public static class RsaPssVerifier
{
    /// <summary>Smallest accepted modulus (2048-bit).</summary>
    public const int MinModulusBytes = 256;

    /// <summary>Largest accepted modulus (8192-bit).</summary>
    public const int MaxModulusBytes = 1024;

    private const int HashLength = 32;
    private static readonly BigInteger PublicExponent = 65537;
    private static readonly byte[] PublicExponentBytes = [0x01, 0x00, 0x01];

    /// <summary>
    /// Verifies <paramref name="signature"/> over <paramref name="message"/> (which is hashed with SHA-256 as part of PSS)
    /// for the big-endian public <paramref name="modulus"/>. Any salt length is accepted.
    /// </summary>
    public static bool Verify(ReadOnlySpan<byte> modulus, ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature)
    {
        if (!IsAcceptableKey(modulus, signature))
        {
            return false;
        }

        if (VerifyWithPlatform(modulus, message, signature))
        {
            return true;
        }

        return VerifyEncoded(modulus, message, signature, out _);
    }

    /// <summary>
    /// RFC 8017 RSASSA-PSS-VERIFY with EMSA-PSS-VERIFY and automatic salt-length recovery. Returns the recovered
    /// salt length on success. Rejects s &gt;= n, wrong lengths, a bad 0xBC trailer, non-zero leftmost bits and padding errors.
    /// </summary>
    public static bool VerifyEncoded(ReadOnlySpan<byte> modulus, ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature, out int saltLength)
    {
        saltLength = -1;
        if (!IsAcceptableKey(modulus, signature))
        {
            return false;
        }

        var n = new BigInteger(modulus, isUnsigned: true, isBigEndian: true);
        var s = new BigInteger(signature, isUnsigned: true, isBigEndian: true);
        if (s >= n)
        {
            return false;
        }

        var m = BigInteger.ModPow(s, PublicExponent, n);
        var modBits = (int)n.GetBitLength();
        var emBits = modBits - 1;
        var emLen = (emBits + 7) / 8;
        var mBytes = m.ToByteArray(isUnsigned: true, isBigEndian: true);
        if (mBytes.Length > emLen || emLen < HashLength + 2)
        {
            return false;
        }

        var em = new byte[emLen];
        mBytes.CopyTo(em.AsSpan(emLen - mBytes.Length));
        if (em[^1] != 0xBC)
        {
            return false;
        }

        var dbLen = emLen - HashLength - 1;
        var maskedDb = em.AsSpan(0, dbLen);
        var h = em.AsSpan(dbLen, HashLength);
        var unusedBits = (8 * emLen) - emBits;
        var topMask = (byte)(0xFF >> unusedBits);
        if ((maskedDb[0] & ~topMask) != 0)
        {
            return false;
        }

        var db = Mgf1(h, dbLen);
        for (var i = 0; i < dbLen; i++)
        {
            db[i] ^= maskedDb[i];
        }

        db[0] &= topMask;
        var separator = Array.FindIndex(db, b => b != 0);
        if (separator < 0 || db[separator] != 0x01)
        {
            return false;
        }

        var salt = db.AsSpan(separator + 1);
        Span<byte> mHash = stackalloc byte[HashLength];
        SHA256.HashData(message, mHash);
        var mPrime = new byte[8 + HashLength + salt.Length];
        mHash.CopyTo(mPrime.AsSpan(8));
        salt.CopyTo(mPrime.AsSpan(8 + HashLength));
        Span<byte> hPrime = stackalloc byte[HashLength];
        SHA256.HashData(mPrime, hPrime);
        if (!CryptographicOperations.FixedTimeEquals(hPrime, h))
        {
            return false;
        }

        saltLength = salt.Length;
        return true;
    }

    private static bool IsAcceptableKey(ReadOnlySpan<byte> modulus, ReadOnlySpan<byte> signature) =>
        modulus.Length is >= MinModulusBytes and <= MaxModulusBytes
        && modulus[0] != 0
        && (modulus[^1] & 1) == 1
        && signature.Length == modulus.Length;

    private static bool VerifyWithPlatform(ReadOnlySpan<byte> modulus, ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature)
    {
        try
        {
            using var rsa = RSA.Create();
            rsa.ImportParameters(new RSAParameters { Modulus = modulus.ToArray(), Exponent = PublicExponentBytes });
            return rsa.VerifyData(message, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        }
        catch (CryptographicException)
        {
            return false;
        }
        catch (PlatformNotSupportedException)
        {
            return false;
        }
    }

    internal static byte[] Mgf1(ReadOnlySpan<byte> seed, int length)
    {
        var output = new byte[length];
        var input = new byte[seed.Length + 4];
        seed.CopyTo(input);
        Span<byte> digest = stackalloc byte[HashLength];
        for (int counter = 0, offset = 0; offset < length; counter++, offset += HashLength)
        {
            input[^4] = (byte)(counter >> 24);
            input[^3] = (byte)(counter >> 16);
            input[^2] = (byte)(counter >> 8);
            input[^1] = (byte)counter;
            SHA256.HashData(input, digest);
            digest[..Math.Min(HashLength, length - offset)].CopyTo(output.AsSpan(offset));
        }

        return output;
    }
}
