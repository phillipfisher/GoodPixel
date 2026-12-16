using System.Text;
using GoodPixel.Content.Crypto;
using GoodPixel.Content.Protocol;
using GoodPixel.Content.Transactions;

namespace GoodPixel.Content.Tests;

public sealed class TransactionVerificationTests
{
    private const string MainnetOwner = "wvzPvbiqAE1Bh80qTcQMuW552nAovnBGqNtiKXNMzCE";
    private const string ArjsOwner = "sKQZkjr29r2_vYczbiCwhX3qadMeSZpCQDjlNfeEAjk";

    private static ArweaveTransaction Parse(byte[] json)
    {
        Assert.True(ArweaveTransactionParser.TryParse(json, out var tx, out var reason), reason.ToString());
        return tx;
    }

    [Theory]
    [InlineData("iXgUk1FxUhiVKAB2A8g0kajwfUUZVrK5voDVCf7Y_mo", "a3c39c02ed535ed90f376b6d560d7d8223c659de373d444e41379685c008891cdbaece0de7bf499b2f64cbfc16dae51d", "c55499bd51a38dd541b2b4d8cef3050cd4903ec52c62a9c0521c88bb94ea8c3f")]
    [InlineData("YNgx13QMMUX2tvZfZzJXneQ7vbTtyJIj02wGV-rggVw", "545eab35e2c731a7bb3225acfede05226e87d5dfdafa866d3853a99b9245969abc91247e7a987520b7a7b2eb595f1160", "1695b24551ce662d078722a01644366dd7a3616a65588a78d6524ff5741bee8d")]
    public void RealMainnetTransactionVerifies(string id, string signatureData, string dataRoot)
    {
        var tx = Parse(Fixtures.Bytes(id + ".tx.json"));
        var data = Fixtures.Bytes(id + ".data");
        Assert.Equal(id, tx.Id);
        Assert.Equal(MainnetOwner, tx.OwnerAddress);
        Assert.Equal(signatureData, Convert.ToHexStringLower(tx.GetSignatureData()));
        Assert.Equal(dataRoot, Convert.ToHexStringLower(ArweaveMerkle.ComputeDataRoot(data)));
        Assert.Equal(dataRoot, Convert.ToHexStringLower(tx.DataRoot.Span));
        Assert.Equal(data.Length, tx.DataSize);
        Assert.True(ArweaveTransactionVerifier.Verify(tx, MainnetOwner).IsValid);
    }

    [Fact]
    public void RealTransactionRejectedForOtherOwner() =>
        Assert.Equal(
            ContentFailureReason.OwnerNotWhitelisted,
            ArweaveTransactionVerifier.Verify(Parse(Fixtures.Bytes("iXgUk1FxUhiVKAB2A8g0kajwfUUZVrK5voDVCf7Y_mo.tx.json")), ArjsOwner).Reason);

    [Fact]
    public void TamperedTagIsRejected()
    {
        var tx = Parse(Fixtures.Bytes("iXgUk1FxUhiVKAB2A8g0kajwfUUZVrK5voDVCf7Y_mo.tx.json"));
        var tags = tx.Tags.ToList();
        var value = tags[0].Value.ToArray();
        value[0] ^= 1;
        tags[0] = new ArweaveTag(tags[0].Name, value);
        var tampered = new ArweaveTransaction(tx.Format, tx.Id, tx.LastTx, tx.Owner, tags, tx.Target, tx.Quantity, tx.Reward, tx.DataRoot, tx.DataSize, tx.Signature);
        Assert.Equal(ContentFailureReason.InvalidSignature, ArweaveTransactionVerifier.Verify(Parse(TxBuilder.ToJson(tampered)), MainnetOwner).Reason);
    }

    [Fact]
    public void TamperedSignatureChangesIdAndFailsSignature()
    {
        var tx = Parse(Fixtures.Bytes("iXgUk1FxUhiVKAB2A8g0kajwfUUZVrK5voDVCf7Y_mo.tx.json"));
        var sig = tx.Signature.ToArray();
        sig[100] ^= 0x40;
        var sameId = new ArweaveTransaction(2, tx.Id, tx.LastTx, tx.Owner, tx.Tags, tx.Target, tx.Quantity, tx.Reward, tx.DataRoot, tx.DataSize, sig);
        Assert.Equal(ContentFailureReason.IdMismatch, ArweaveTransactionVerifier.Verify(sameId, MainnetOwner).Reason);
        var newId = Base64Url.Encode(System.Security.Cryptography.SHA256.HashData(sig));
        var consistent = new ArweaveTransaction(2, newId, tx.LastTx, tx.Owner, tx.Tags, tx.Target, tx.Quantity, tx.Reward, tx.DataRoot, tx.DataSize, sig);
        Assert.Equal(ContentFailureReason.InvalidSignature, ArweaveTransactionVerifier.Verify(consistent, MainnetOwner).Reason);
    }

    [Fact]
    public void SwappedOwnerIsRejected()
    {
        var tx = Parse(Fixtures.Bytes("iXgUk1FxUhiVKAB2A8g0kajwfUUZVrK5voDVCf7Y_mo.tx.json"));
        var other = TestWallet.Other;
        var swapped = new ArweaveTransaction(2, tx.Id, tx.LastTx, other.Modulus, tx.Tags, tx.Target, tx.Quantity, tx.Reward, tx.DataRoot, tx.DataSize, tx.Signature);
        Assert.Equal(ContentFailureReason.InvalidSignature, ArweaveTransactionVerifier.Verify(swapped, other.Address).Reason);
        Assert.Equal(ContentFailureReason.OwnerNotWhitelisted, ArweaveTransactionVerifier.Verify(swapped, MainnetOwner).Reason);
    }

    [Fact]
    public void TamperedDataFailsDataRoot()
    {
        var tx = Parse(Fixtures.Bytes("YNgx13QMMUX2tvZfZzJXneQ7vbTtyJIj02wGV-rggVw.tx.json"));
        var data = Fixtures.Bytes("YNgx13QMMUX2tvZfZzJXneQ7vbTtyJIj02wGV-rggVw.data");
        data[^1] ^= 1;
        Assert.NotEqual(tx.DataRoot.ToArray(), ArweaveMerkle.ComputeDataRoot(data));
    }

    [Fact]
    public void ArweaveJsSignedProtocolFixturesVerifyWithMaxSalt()
    {
        Assert.Equal(ArjsOwner, Fixtures.Text("arjs-owner.txt"));
        var puzzle = Parse(Fixtures.Bytes("arjs-puzzle.tx.json"));
        Assert.Equal("yyf5yYSLzCXylNztKZBxRhV3h6L86kWhXFU9l2vZjH4", puzzle.Id);
        Assert.True(ArweaveTransactionVerifier.Verify(puzzle, ArjsOwner).IsValid);
        Assert.True(RsaPssVerifier.VerifyEncoded(puzzle.Owner.Span, puzzle.GetSignatureData(), puzzle.Signature.Span, out var salt));
        Assert.Equal(512 - 32 - 2, salt);

        var payload = ContentVerifier.VerifyPayload(puzzle, Fixtures.Bytes("beginner.goodpixel"));
        Assert.True(payload.IsValid, payload.Reason.ToString());
        Assert.Equal(Fixtures.BeginnerId, payload.Package!.PuzzleId);
        Assert.Equal(ContentKind.Puzzle, payload.Tags!.Kind);

        var notice = Parse(Fixtures.Bytes("arjs-notice.tx.json"));
        Assert.True(ArweaveTransactionVerifier.Verify(notice, ArjsOwner).IsValid);
        var noticePayload = ContentVerifier.VerifyPayload(notice, Fixtures.Bytes("arjs-notice.data"));
        Assert.True(noticePayload.IsValid, noticePayload.Reason.ToString());
        Assert.Equal(NoticeAction.Retire, noticePayload.Notice!.Action);
        Assert.Equal(1, noticePayload.Notice.Sequence);
    }

    [Theory]
    [InlineData(SaltMode.Salt32, 32)]
    [InlineData(SaltMode.MaxSalt, 478)]
    [InlineData(SaltMode.Zero, 0)]
    public void SelfSignedTransactionsVerifyForAnySaltLength(SaltMode mode, int expectedSalt)
    {
        var built = TxBuilder.Build(Fixtures.Bytes("beginner.goodpixel"), TxBuilder.PuzzleTags(Fixtures.BeginnerId), salt: mode);
        var tx = Parse(built.Json);
        Assert.True(ArweaveTransactionVerifier.Verify(tx, TestWallet.Primary.Address).IsValid);
        Assert.True(RsaPssVerifier.VerifyEncoded(tx.Owner.Span, tx.GetSignatureData(), tx.Signature.Span, out var salt));
        Assert.Equal(expectedSalt, salt);
        Assert.Equal(ContentFailureReason.OwnerNotWhitelisted, ArweaveTransactionVerifier.Verify(tx, TestWallet.Other.Address).Reason);
    }

    [Fact]
    public void RsaPssRejectsMalformedEncodings()
    {
        var w = TestWallet.Primary;
        var message = Encoding.UTF8.GetBytes("message");
        Assert.False(RsaPssVerifier.Verify(w.Modulus, message, w.RawPrivate(TxBuilder_BadTrailer(message))));
        Assert.False(RsaPssVerifier.Verify(w.Modulus, Encoding.UTF8.GetBytes("other"), w.Sign(message, SaltMode.MaxSalt)));
        Assert.False(RsaPssVerifier.Verify(w.Modulus, message, w.Modulus));
        Assert.False(RsaPssVerifier.Verify(w.Modulus, message, new byte[w.Modulus.Length - 1]));
        Assert.False(RsaPssVerifier.Verify(w.Modulus.AsSpan(0, 128), message, new byte[128]));
        var em = TestWallet.EncodePss(message, 32, w.Modulus.Length);
        em[0] |= 0x80;
        Assert.False(RsaPssVerifier.Verify(w.Modulus, message, w.RawPrivate(em)));
        Assert.True(RsaPssVerifier.Verify(w.Modulus, message, w.Sign(message, SaltMode.MaxSalt)));
    }

    private static byte[] TxBuilder_BadTrailer(byte[] message) =>
        TestWallet.EncodePss(message, 32, TestWallet.Primary.Modulus.Length, trailer: 0xBB);

    [Fact]
    public void UnsupportedFormatRejected()
    {
        var built = TxBuilder.Build([1, 2, 3], TxBuilder.PuzzleTags(Fixtures.BeginnerId));
        var tx = built.Tx;
        var f1 = new ArweaveTransaction(1, tx.Id, tx.LastTx, tx.Owner, tx.Tags, tx.Target, tx.Quantity, tx.Reward, tx.DataRoot, tx.DataSize, tx.Signature);
        Assert.Equal(ContentFailureReason.UnsupportedFormat, ArweaveTransactionVerifier.Verify(f1, TestWallet.Primary.Address).Reason);
    }

    [Theory]
    [InlineData("data_size", "01")]
    [InlineData("data_size", "-1")]
    [InlineData("quantity", "1.5")]
    [InlineData("owner", "AAAA")]
    [InlineData("data_root", "AAAA")]
    [InlineData("last_tx", "AAAA")]
    [InlineData("target", "Zg==")]
    [InlineData("signature", "AAAA")]
    public void ParserRejectsMalformedFields(string field, string value)
    {
        var built = TxBuilder.Build([1, 2, 3], TxBuilder.PuzzleTags(Fixtures.BeginnerId));
        Assert.False(ArweaveTransactionParser.TryParse(TxBuilder.WithField(built.Json, field, value), out _, out var reason));
        Assert.Equal(ContentFailureReason.MalformedTransaction, reason);
    }

    [Fact]
    public void ParserRejectsOversizedAndNonJson()
    {
        Assert.False(ArweaveTransactionParser.TryParse(new byte[ArweaveTransactionParser.MaxJsonBytes + 1], out _, out _));
        Assert.False(ArweaveTransactionParser.TryParse("not json"u8.ToArray(), out _, out _));
        Assert.False(ArweaveTransactionParser.TryParse("{\"format\":2}"u8.ToArray(), out _, out _));
    }
}
