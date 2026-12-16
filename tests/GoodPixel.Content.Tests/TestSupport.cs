using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoodPixel.Content.Crypto;
using GoodPixel.Content.Transactions;

namespace GoodPixel.Content.Tests;

public enum SaltMode
{
    Salt32,
    MaxSalt,
    Zero,
}

internal static class Fixtures
{
    public static string Dir => Path.Combine(AppContext.BaseDirectory, "Fixtures");

    public static byte[] Bytes(string name) => File.ReadAllBytes(Path.Combine(Dir, name));

    public static string Text(string name) => File.ReadAllText(Path.Combine(Dir, name)).Trim();

    public static byte[] Pattern(int n)
    {
        var b = new byte[n];
        for (var i = 0; i < n; i++)
        {
            b[i] = (byte)(((long)i * 31 + 7) % 251);
        }

        return b;
    }

    public static readonly Guid BeginnerId = Guid.Parse("a4dce833-501e-4349-afc9-278ad32200d0");
    public static readonly Guid EasyId = Guid.Parse("745e7de4-4267-40e8-b5d0-12e2b092103e");
    public static readonly Guid MediumId = Guid.Parse("92b995b1-04c1-4c75-a248-2eacd3be8b2a");
}

/// <summary>Test-only signer: produces genuine format-2 transactions with RSA-PSS signatures (any salt length).</summary>
internal sealed class TestWallet
{
    private static readonly Lazy<TestWallet> PrimaryLazy = new(() => new TestWallet());
    private static readonly Lazy<TestWallet> OtherLazy = new(() => new TestWallet());

    private readonly RSAParameters _p;

    private TestWallet()
    {
        using var rsa = RSA.Create(4096);
        _p = rsa.ExportParameters(includePrivateParameters: true);
        Address = ArweaveTransaction.DeriveAddress(_p.Modulus);
    }

    public static TestWallet Primary => PrimaryLazy.Value;

    public static TestWallet Other => OtherLazy.Value;

    public byte[] Modulus => _p.Modulus!;

    public string Address { get; }

    public byte[] Sign(byte[] message, SaltMode mode)
    {
        if (mode == SaltMode.Salt32)
        {
            using var rsa = RSA.Create();
            rsa.ImportParameters(_p);
            return rsa.SignData(message, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        }

        var emLen = Modulus.Length;
        var saltLen = mode == SaltMode.MaxSalt ? emLen - 32 - 2 : 0;
        return RawPrivate(EncodePss(message, saltLen, emLen));
    }

    public static byte[] EncodePss(byte[] message, int saltLen, int emLen, byte trailer = 0xBC)
    {
        var mHash = SHA256.HashData(message);
        var salt = RandomNumberGenerator.GetBytes(saltLen);
        var mPrime = new byte[8 + 32 + saltLen];
        mHash.CopyTo(mPrime, 8);
        salt.CopyTo(mPrime, 40);
        var h = SHA256.HashData(mPrime);
        var db = new byte[emLen - 32 - 1];
        db[db.Length - saltLen - 1] = 0x01;
        salt.CopyTo(db, db.Length - saltLen);
        var mask = RsaPssVerifier.Mgf1(h, db.Length);
        for (var i = 0; i < db.Length; i++)
        {
            db[i] ^= mask[i];
        }

        db[0] &= 0x7F; // modBits = 4096 => emBits = 4095 => one unused leftmost bit
        var em = new byte[emLen];
        db.CopyTo(em, 0);
        h.CopyTo(em, db.Length);
        em[^1] = trailer;
        return em;
    }

    public byte[] RawPrivate(byte[] em)
    {
        var n = new BigInteger(_p.Modulus, isUnsigned: true, isBigEndian: true);
        var d = new BigInteger(_p.D, isUnsigned: true, isBigEndian: true);
        var m = new BigInteger(em, isUnsigned: true, isBigEndian: true);
        var s = BigInteger.ModPow(m, d, n).ToByteArray(isUnsigned: true, isBigEndian: true);
        var k = new byte[Modulus.Length];
        s.CopyTo(k, k.Length - s.Length);
        return k;
    }
}

internal sealed record BuiltTx(ArweaveTransaction Tx, byte[] Json, byte[] Data);

internal static class TxBuilder
{
    public static readonly byte[] Anchor = Enumerable.Repeat((byte)7, 48).ToArray();

    public static List<(string, string)> PuzzleTags(Guid id, string? sha = null)
    {
        var tags = new List<(string, string)>
        {
            ("App-Name", "GoodPixel"), ("GoodPixel-Protocol", "1"), ("GoodPixel-Type", "Puzzle"),
            ("Content-Type", "application/zip"), ("GoodPixel-Puzzle-Id", id.ToString()),
        };
        if (sha is not null)
        {
            tags.Add(("GoodPixel-Package-Sha256", sha));
        }

        return tags;
    }

    public static List<(string, string)> NoticeTags(Guid id, string type) =>
    [
        ("App-Name", "GoodPixel"), ("GoodPixel-Protocol", "1"), ("GoodPixel-Type", type),
        ("Content-Type", "application/json"), ("GoodPixel-Puzzle-Id", id.ToString()),
    ];

    public static byte[] NoticeJson(Guid id, string action, long sequence, string? extra = null) =>
        Encoding.UTF8.GetBytes($"{{\"version\":\"1.0\",\"puzzleId\":\"{id}\",\"action\":\"{action}\",\"sequence\":{sequence}{extra}}}");

    public static BuiltTx Notice(Guid id, string action, long sequence, TestWallet? wallet = null) =>
        Build(NoticeJson(id, action, sequence), NoticeTags(id, action == "reinstate" ? "Reinstate" : "Withdraw"), wallet);

    public static BuiltTx Build(byte[] data, IReadOnlyList<(string Name, string Value)> tags, TestWallet? wallet = null, SaltMode salt = SaltMode.Salt32, byte[]? signedDataRoot = null, long? signedSize = null)
    {
        wallet ??= TestWallet.Primary;
        var tagList = tags.Select(t => new ArweaveTag(t.Name, t.Value)).ToList();
        var root = signedDataRoot ?? ArweaveMerkle.ComputeDataRoot(data);
        var size = signedSize ?? data.Length;
        var unsigned = new ArweaveTransaction(2, new string('A', 43), Anchor, wallet.Modulus, tagList, Array.Empty<byte>(), "0", "123456", root, size, new byte[wallet.Modulus.Length]);
        var signature = wallet.Sign(unsigned.GetSignatureData(), salt);
        var id = Base64Url.Encode(SHA256.HashData(signature));
        var tx = new ArweaveTransaction(2, id, Anchor, wallet.Modulus, tagList, Array.Empty<byte>(), "0", "123456", root, size, signature);
        return new BuiltTx(tx, ToJson(tx), data);
    }

    public static byte[] ToJson(ArweaveTransaction tx, Action<Utf8JsonWriter>? extra = null)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteNumber("format", tx.Format);
            w.WriteString("id", tx.Id);
            w.WriteString("last_tx", Base64Url.Encode(tx.LastTx.Span));
            w.WriteString("owner", Base64Url.Encode(tx.Owner.Span));
            w.WriteStartArray("tags");
            foreach (var t in tx.Tags)
            {
                w.WriteStartObject();
                w.WriteString("name", Base64Url.Encode(t.Name.Span));
                w.WriteString("value", Base64Url.Encode(t.Value.Span));
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteString("target", Base64Url.Encode(tx.Target.Span));
            w.WriteString("quantity", tx.Quantity);
            w.WriteString("data", "");
            w.WriteString("data_size", tx.DataSize.ToString(System.Globalization.CultureInfo.InvariantCulture));
            w.WriteString("data_root", Base64Url.Encode(tx.DataRoot.Span));
            w.WriteString("reward", tx.Reward);
            w.WriteString("signature", Base64Url.Encode(tx.Signature.Span));
            extra?.Invoke(w);
            w.WriteEndObject();
        }

        return ms.ToArray();
    }

    /// <summary>Rewrites one top-level string property of transaction JSON.</summary>
    public static byte[] WithField(byte[] json, string name, string value)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
        node[name] = value;
        return Encoding.UTF8.GetBytes(node.ToJsonString());
    }
}
