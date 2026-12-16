using System.Text;
using GoodPixel.Content.Crypto;

namespace GoodPixel.Content.Tests;

/// <summary>Vectors generated with arweave-js 1.15.7 (see Fixtures/reference-scripts/generate-vectors.mjs).</summary>
public sealed class CryptoVectorTests
{
    [Theory]
    [InlineData("", "fbf00cc444f5fea9dc3bedf62a13fba8ae87e7445fc910567a23bec4eb82fadb1143c433069314d8362983dc3c2e4a38")]
    [InlineData("hello", "33ab2407a6c328c0bc1bbe5971f49af5c1908985f83c3d2bd89a9e221dd8b068dc61ce968ba3f9ab12d5361ba3944382")]
    public void DeepHashBlobMatchesArweaveJs(string text, string expected) =>
        Assert.Equal(expected, Convert.ToHexStringLower(ArweaveDeepHash.Hash(DeepHashNode.Utf8(text))));

    [Fact]
    public void DeepHashListsMatchArweaveJs()
    {
        Assert.Equal(
            "a69e7d37fdc7f040a9ec16aae84de24fab4a653dac4de0bd247e36bab9fe45d9289c5a04a893c95285812f5cefc9707a",
            Convert.ToHexStringLower(ArweaveDeepHash.Hash(DeepHashNode.List())));
        var nested = DeepHashNode.List(
            DeepHashNode.Utf8("a"),
            DeepHashNode.List(DeepHashNode.Utf8("b"), DeepHashNode.Utf8("c")),
            DeepHashNode.List(),
            DeepHashNode.Blob(Array.Empty<byte>()));
        Assert.Equal(
            "6e1bd07bbb9af8c1badf103da979afe30ac62e9aef6493e42099950147ddb1a4e7693e56a8a26707d5318371620523e1",
            Convert.ToHexStringLower(ArweaveDeepHash.Hash(nested)));
    }

    [Theory]
    [InlineData(0, "c7d6d46ef2f289196c38ea8294d90a5742c0a2115df8f7d77dbfd7a18a2c7d02")]
    [InlineData(1, "2482b74830e52a38edfc9cc651a8c61150c0612da495c3b3dc1c14c547aaaa5e")]
    [InlineData(32768, "a666587bbf672f2a5429cdf4bf8dffe3ecb82606ad3f709de645032e7e281c24")]
    [InlineData(262143, "95daf735abff248d3f177b4c1de35870aa51fa5bb4d72694d7b733ccd16d18e7")]
    [InlineData(262144, "12fd4b2c1ac60e771f3be74c905f018365c77ac2442f35f43fc8b191b541e9c1")]
    [InlineData(262145, "991abacf22aae86816e5f362d2244949d6e6584c2aae852de90637605244e1b8")]
    [InlineData(294911, "c96e76128495aa9e525e280cd9d6d402cfea602ad6af4f14173af3bd911f46c9")]
    [InlineData(294912, "a755e1c52ec6b5615c63f7de50fc0dea44d76cb25cc418a3c40a592ee0335aac")]
    [InlineData(524288, "7aebfe194d6f5447b381f810c12368c2825c9fa3643d64308c88046f77d0bcc5")]
    [InlineData(524289, "c65dd0d1da5cd8065b2a11392104ec379ede4c4747fcf293892291917b1d41e4")]
    [InlineData(786532, "af49ae7bb56e76615121882a1d63c40a4a918a89ff364e3fccef29d6f5c49a92")]
    [InlineData(3158073, "0684d96a057a95be01dcafa7013df1404911571527acfcfa10bd9efe34c83c22")]
    [InlineData(5242880, "5b8db031435720701b2a8002f3813b964971aab6bbc7b242291528aa85f5c859")]
    public async Task MerkleRootMatchesArweaveJs(int size, string expected)
    {
        var data = Fixtures.Pattern(size);
        Assert.Equal(expected, Convert.ToHexStringLower(ArweaveMerkle.ComputeRootHash(data)));
        var dataRoot = ArweaveMerkle.ComputeDataRoot(data);
        Assert.Equal(size == 0 ? "" : expected, Convert.ToHexStringLower(dataRoot));
        using var stream = new MemoryStream(data);
        Assert.Equal(dataRoot, await ArweaveMerkle.ComputeDataRootAsync(stream, size, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void ChunkRangesFollowArweaveJsRebalancing()
    {
        const int M = ArweaveMerkle.MaxChunkSize;
        Assert.Equal([(0L, 0L)], ArweaveMerkle.ChunkRanges(0));
        Assert.Equal([(0L, (long)M), (M, M)], ArweaveMerkle.ChunkRanges(M));
        Assert.Equal([(0L, 131073L), (131073L, M + 1L)], ArweaveMerkle.ChunkRanges(M + 1));
        Assert.Equal([(0L, 147456L), (147456L, 294911L)], ArweaveMerkle.ChunkRanges(M + (32 * 1024) - 1));
        Assert.Equal([(0L, (long)M), (M, M + 32768L)], ArweaveMerkle.ChunkRanges(M + (32 * 1024)));
        Assert.Equal([(0L, (long)M), (M, 393217L), (393217L, 524289L)], ArweaveMerkle.ChunkRanges((2 * M) + 1));
    }

    [Fact]
    public void NoteIs32ByteBigEndian()
    {
        var note = ArweaveMerkle.Note(0x0102_0304);
        Assert.Equal(32, note.Length);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, note[^4..]);
        Assert.All(note[..28], b => Assert.Equal(0, b));
    }

    [Fact]
    public async Task StreamingRootRejectsShortStream()
    {
        using var stream = new MemoryStream(new byte[10]);
        await Assert.ThrowsAsync<EndOfStreamException>(() => ArweaveMerkle.ComputeDataRootAsync(stream, 11, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("Zg", "f")]
    [InlineData("Zm8", "fo")]
    [InlineData("Zm9v", "foo")]
    [InlineData("-_8", "\u00fb\u00ff")]
    public void Base64UrlRoundTrips(string encoded, string latin1)
    {
        var bytes = Encoding.Latin1.GetBytes(latin1);
        Assert.Equal(encoded, Base64Url.Encode(bytes));
        Assert.True(Base64Url.TryDecode(encoded, out var decoded));
        Assert.Equal(bytes, decoded);
    }

    [Theory]
    [InlineData("Zg==")]
    [InlineData("Zh")]
    [InlineData("Z")]
    [InlineData("Zm9v+")]
    [InlineData("Zm9/")]
    [InlineData("Zm 9v")]
    [InlineData(null)]
    public void Base64UrlRejectsNonCanonical(string? text) => Assert.False(Base64Url.TryDecode(text, out _));
}
