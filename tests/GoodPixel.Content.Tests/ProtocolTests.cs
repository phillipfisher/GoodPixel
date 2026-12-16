using System.Text;
using GoodPixel.Content.Protocol;
using GoodPixel.Content.Sync;
using GoodPixel.Content.Transactions;

namespace GoodPixel.Content.Tests;

public sealed class ProtocolTests
{
    private static readonly Guid P = Fixtures.BeginnerId;

    [Fact]
    public void NoticeParsesStrictly()
    {
        Assert.True(ContentNotice.TryParse(TxBuilder.NoticeJson(P, "revoke", 7), out var n));
        Assert.Equal(NoticeAction.Revoke, n.Action);
        Assert.Equal(7, n.Sequence);
        Assert.Equal(ContentKind.Withdraw, n.RequiredKind);
        Assert.True(ContentNotice.TryParse(TxBuilder.NoticeJson(P, "reinstate", 2, ",\"packageSha256\":\"" + new string('a', 64) + "\""), out var r));
        Assert.Equal(ContentKind.Reinstate, r.RequiredKind);
        Assert.Equal(new string('a', 64), r.PackageSha256);
    }

    [Theory]
    [InlineData("{\"version\":\"1.0\",\"puzzleId\":\"a4dce833-501e-4349-afc9-278ad32200d0\",\"action\":\"delete\",\"sequence\":1}")]
    [InlineData("{\"version\":\"2.0\",\"puzzleId\":\"a4dce833-501e-4349-afc9-278ad32200d0\",\"action\":\"retire\",\"sequence\":1}")]
    [InlineData("{\"version\":\"1.0\",\"puzzleId\":\"a4dce833-501e-4349-afc9-278ad32200d0\",\"action\":\"retire\",\"sequence\":0}")]
    [InlineData("{\"version\":\"1.0\",\"puzzleId\":\"a4dce833-501e-4349-afc9-278ad32200d0\",\"action\":\"retire\",\"sequence\":1.5}")]
    [InlineData("{\"version\":\"1.0\",\"puzzleId\":\"a4dce833-501e-4349-afc9-278ad32200d0\",\"action\":\"retire\",\"sequence\":9007199254740992}")]
    [InlineData("{\"version\":\"1.0\",\"puzzleId\":\"not-a-guid\",\"action\":\"retire\",\"sequence\":1}")]
    [InlineData("{\"version\":\"1.0\",\"puzzleId\":\"a4dce833-501e-4349-afc9-278ad32200d0\",\"action\":\"retire\",\"sequence\":1,\"sequence\":2}")]
    [InlineData("{\"version\":\"1.0\",\"puzzleId\":\"a4dce833-501e-4349-afc9-278ad32200d0\",\"action\":\"retire\"}")]
    [InlineData("[1]")]
    [InlineData("{\"version\":\"1.0\",\"puzzleId\":\"a4dce833-501e-4349-afc9-278ad32200d0\",\"action\":\"retire\",\"sequence\":1,\"packageSha256\":\"ABC\"}")]
    public void NoticeRejectsInvalid(string json) => Assert.False(ContentNotice.TryParse(Encoding.UTF8.GetBytes(json), out _));

    [Fact]
    public void ProtocolTagsRequireExactlyOneOfEach()
    {
        var ok = TxBuilder.Build([1], TxBuilder.PuzzleTags(P)).Tx;
        Assert.True(ProtocolTagNames.TryRead(ok, out var tags));
        Assert.Equal(new ProtocolTags(ContentKind.Puzzle, P, "application/zip", null), tags);

        var dup = TxBuilder.PuzzleTags(P);
        dup.Add(("GoodPixel-Puzzle-Id", Fixtures.EasyId.ToString()));
        Assert.False(ProtocolTagNames.TryRead(TxBuilder.Build([1], dup).Tx, out _));

        var wrongApp = TxBuilder.PuzzleTags(P);
        wrongApp[0] = ("App-Name", "Other");
        Assert.False(ProtocolTagNames.TryRead(TxBuilder.Build([1], wrongApp).Tx, out _));

        var wrongType = TxBuilder.NoticeTags(P, "Withdraw");
        wrongType[3] = ("Content-Type", "application/zip");
        Assert.False(ProtocolTagNames.TryRead(TxBuilder.Build([1], wrongType).Tx, out _));
    }

    [Fact]
    public void ContentVerifierChecksSizeRootAndTagConsistency()
    {
        var pkg = Fixtures.Bytes("beginner.goodpixel");
        var good = TxBuilder.Build(pkg, TxBuilder.PuzzleTags(P, ContentVerifier.Sha256Hex(pkg)));
        Assert.True(ContentVerifier.VerifyPayload(good.Tx, pkg).IsValid);

        var tampered = (byte[])pkg.Clone();
        tampered[10] ^= 1;
        Assert.Equal(ContentFailureReason.DataRootMismatch, ContentVerifier.VerifyPayload(good.Tx, tampered).Reason);
        Assert.Equal(ContentFailureReason.DataSizeMismatch, ContentVerifier.VerifyPayload(good.Tx, pkg.AsMemory(0, pkg.Length - 1)).Reason);

        var wrongId = TxBuilder.Build(pkg, TxBuilder.PuzzleTags(Fixtures.EasyId));
        Assert.Equal(ContentFailureReason.TagContentMismatch, ContentVerifier.VerifyPayload(wrongId.Tx, pkg).Reason);

        var wrongSha = TxBuilder.Build(pkg, TxBuilder.PuzzleTags(P, new string('0', 64)));
        Assert.Equal(ContentFailureReason.TagContentMismatch, ContentVerifier.VerifyPayload(wrongSha.Tx, pkg).Reason);

        var garbage = Encoding.UTF8.GetBytes("not a zip");
        var notZip = TxBuilder.Build(garbage, TxBuilder.PuzzleTags(P));
        Assert.Equal(ContentFailureReason.InvalidPackage, ContentVerifier.VerifyPayload(notZip.Tx, garbage).Reason);

        var noticeWrongPuzzle = TxBuilder.Build(TxBuilder.NoticeJson(P, "retire", 1), TxBuilder.NoticeTags(Fixtures.EasyId, "Withdraw"));
        Assert.Equal(ContentFailureReason.TagContentMismatch, ContentVerifier.VerifyPayload(noticeWrongPuzzle.Tx, noticeWrongPuzzle.Data).Reason);

        var reinstateAsWithdraw = TxBuilder.Build(TxBuilder.NoticeJson(P, "reinstate", 1), TxBuilder.NoticeTags(P, "Withdraw"));
        Assert.Equal(ContentFailureReason.TagContentMismatch, ContentVerifier.VerifyPayload(reinstateAsWithdraw.Tx, reinstateAsWithdraw.Data).Reason);
    }

    private static VerifiedNotice V(Guid id, string action, long seq, string tx, long height = 900)
    {
        Assert.True(ContentNotice.TryParse(TxBuilder.NoticeJson(id, action, seq), out var n));
        return new VerifiedNotice(n, tx, height, default, default);
    }

    private static readonly Dictionary<Guid, PuzzleNoticeState> NoStates = [];

    [Fact]
    public void ReconcilerAppliesHighestSequenceRegardlessOfOrder()
    {
        var local = new Dictionary<Guid, LocalPuzzleInfo> { [P] = new(P, LocalPuzzleSource.Official, true, true, null, null) };
        var plan = NoticeReconciler.Reconcile(NoStates, local, [V(P, "reinstate", 5, "c"), V(P, "retire", 2, "a"), V(P, "retire", 9, "b")]);
        Assert.Equal(NoticeAction.Retire, plan.FinalStates[P].Action);
        Assert.Equal(9, plan.FinalStates[P].Sequence);
        Assert.Equal([new ContentAction(ContentActionKind.Retire, P)], plan.Actions);
        Assert.Single(plan.StateChanges);
    }

    [Fact]
    public void ReconcilerIgnoresStaleAndDuplicate()
    {
        var states = new Dictionary<Guid, PuzzleNoticeState> { [P] = new(P, 4, NoticeAction.Retire, "x", 800) };
        var plan = NoticeReconciler.Reconcile(states, new Dictionary<Guid, LocalPuzzleInfo>(), [V(P, "reinstate", 3, "old"), V(P, "retire", 4, "x")]);
        Assert.Equal([NoticeOutcome.Stale, NoticeOutcome.Duplicate], plan.Decisions.Select(d => d.Outcome));
        Assert.Empty(plan.Actions);
        Assert.Empty(plan.StateChanges);
    }

    [Fact]
    public void ReconcilerEqualSequenceConflictMostRestrictiveWins()
    {
        var local = new Dictionary<Guid, LocalPuzzleInfo> { [P] = new(P, LocalPuzzleSource.Official, true, false, null, null) };
        var plan = NoticeReconciler.Reconcile(NoStates, local, [V(P, "retire", 3, "r"), V(P, "revoke", 3, "v"), V(P, "reinstate", 3, "i")]);
        Assert.Equal(NoticeAction.Revoke, plan.FinalStates[P].Action);
        Assert.Equal([new ContentAction(ContentActionKind.Revoke, P)], plan.Actions);
        Assert.Contains(plan.Decisions, d => d.Outcome == NoticeOutcome.ConflictLost);
    }

    [Fact]
    public void ReconcilerReinstatesAndSelfHealsRevoke()
    {
        var revoked = new Dictionary<Guid, PuzzleNoticeState> { [P] = new(P, 1, NoticeAction.Revoke, "v", 800) };
        var plan = NoticeReconciler.Reconcile(revoked, new Dictionary<Guid, LocalPuzzleInfo>(), [V(P, "reinstate", 2, "i")]);
        Assert.Equal([new ContentAction(ContentActionKind.Reinstate, P)], plan.Actions);

        var leftover = new Dictionary<Guid, LocalPuzzleInfo> { [P] = new(P, LocalPuzzleSource.Official, false, true, null, null) };
        var heal = NoticeReconciler.Reconcile(revoked, leftover, []);
        Assert.Equal([new ContentAction(ContentActionKind.Revoke, P)], heal.Actions);
    }

    [Fact]
    public void ReconcilerNeverActsOnPersonalPuzzles()
    {
        var local = new Dictionary<Guid, LocalPuzzleInfo> { [P] = new(P, LocalPuzzleSource.Personal, true, true, null, null) };
        var plan = NoticeReconciler.Reconcile(NoStates, local, [V(P, "revoke", 1, "v")]);
        Assert.Empty(plan.Actions);
    }

    [Fact]
    public void ReconcilerTargetMismatchSkipsRetireButNotRevoke()
    {
        var local = new Dictionary<Guid, LocalPuzzleInfo> { [P] = new(P, LocalPuzzleSource.Official, true, false, new string('b', 64), null) };
        Assert.True(ContentNotice.TryParse(TxBuilder.NoticeJson(P, "retire", 1, ",\"packageSha256\":\"" + new string('a', 64) + "\""), out var retire));
        Assert.True(ContentNotice.TryParse(TxBuilder.NoticeJson(P, "revoke", 2, ",\"packageSha256\":\"" + new string('a', 64) + "\""), out var revoke));
        var plan = NoticeReconciler.Reconcile(NoStates, local, [new VerifiedNotice(retire, "r", 1, default, default)]);
        Assert.Equal(NoticeOutcome.TargetMismatch, plan.Decisions[0].Outcome);
        Assert.Empty(plan.Actions);
        var plan2 = NoticeReconciler.Reconcile(NoStates, local, [new VerifiedNotice(revoke, "v", 1, default, default)]);
        Assert.Equal([new ContentAction(ContentActionKind.Revoke, P)], plan2.Actions);
    }

    [Fact]
    public void PublisherConfigValidatesAddressAndGateways()
    {
        Assert.False(PublisherConfig.Disabled.IsConfigured);
        Assert.False(new PublisherConfig("").IsConfigured);
        Assert.False(OfficialPublisher.Config.IsConfigured);
        Assert.Equal(10, PublisherConfig.DefaultMinimumConfirmations);
        var c = new PublisherConfig(TestWallet.Primary.Address, [new Uri("https://example.org/gw")]);
        Assert.True(c.IsConfigured);
        Assert.Equal("https://example.org/gw/", c.Gateways[0].ToString());
        Assert.Throws<ArgumentException>(() => new PublisherConfig("short"));
        Assert.Throws<ArgumentException>(() => new PublisherConfig(TestWallet.Primary.Address, [new Uri("http://example.org/")]));
    }

    [Fact]
    public void BackoffGrowsAndCaps()
    {
        Assert.Equal(ContentCheckBackoff.BaseDelay, ContentCheckBackoff.NextDelay(1, 0.5));
        Assert.True(ContentCheckBackoff.NextDelay(3, 0) > ContentCheckBackoff.NextDelay(1, 0));
        Assert.True(ContentCheckBackoff.NextDelay(100, 1) <= ContentCheckBackoff.MaxDelay);
    }

    [Fact]
    public void TransactionIdValidation()
    {
        Assert.True(Network.ArweaveGatewayClient.IsValidTransactionId("iXgUk1FxUhiVKAB2A8g0kajwfUUZVrK5voDVCf7Y_mo"));
        Assert.False(Network.ArweaveGatewayClient.IsValidTransactionId("../../info"));
        Assert.False(Network.ArweaveGatewayClient.IsValidTransactionId("iXgUk1FxUhiVKAB2A8g0kajwfUUZVrK5voDVCf7Y_m/"));
    }
}
