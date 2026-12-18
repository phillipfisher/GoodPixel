using GoodPixel.Core;
using GoodPixel.Formats;
using GoodPixel.Formats.Backup;
using GoodPixel.Formats.Packages;
using GoodPixel.Storage.Backup;
using GoodPixel.Storage.Content;
using GoodPixel.Storage.Library;
using GoodPixel.Storage.Settings;

namespace GoodPixel.Storage.Tests;

public sealed class BackupTests : IDisposable
{
    private const string SourcePath = "puzzles/animals/medium--92b995b1-0000-0000-0000-000000000000.goodpixel";
    private static readonly string Blob = new('c', 40);
    private readonly TempRoot _a = new();
    private readonly TempRoot _b = new();
    private readonly ManualClock _clock = new();

    public void Dispose()
    {
        _a.Dispose();
        _b.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(LibraryService Lib, SettingsStore Settings)> DeviceAsync(TempRoot root)
    {
        var lib = new LibraryService(root.Paths, new FixtureBundle("beginner", "easy"), _clock);
        await lib.InitializeAsync(Ct);
        return (lib, new SettingsStore(root.Paths));
    }

    private static async Task<MemoryStream> ExportAsync(LibraryService lib, SettingsStore settings, IProvenanceVerifier? verifier = null)
    {
        var ms = new MemoryStream();
        await new BackupService(lib, settings, "1.0.0", verifier).ExportAsync(ms, Ct);
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public async Task RoundTripRestoresPersonalPuzzlesProgressAndSettings()
    {
        var (a, aSettings) = await DeviceAsync(_a);
        using var _ = a;
        var beginner = Fixtures.Package("beginner");
        await a.SaveProgressAsync(beginner, Fixtures.State(beginner, _clock.UtcNow), Fixtures.Painted(beginner.Image, 12), 12, Ct);
        await a.ImportPackageAsync(Fixtures.Bytes("medium"), Ct);
        var medium = await a.LoadPackageAsync(Fixtures.Medium, Ct);
        await a.SaveProgressAsync(medium, Fixtures.State(medium, _clock.UtcNow), Fixtures.Painted(medium.Image, 40), 40, Ct);
        aSettings.Update(s => s with { Theme = AppTheme.Dark, SoundEnabled = false });

        using var backup = await ExportAsync(a, aSettings);

        var (b, bSettings) = await DeviceAsync(_b);
        using var __ = b;
        var service = new BackupService(b, bSettings, "1.0.0");
        var plan = await service.PreviewAsync(backup, Ct);
        Assert.Equal(2, plan.Count(RestoreDecision.Add) + plan.Count(RestoreDecision.UseIncomingProgress));
        Assert.NotNull(plan.Settings);
        Assert.Empty(b.ArtworkItems());

        var summary = await service.ApplyAsync(plan, applySettings: true, Ct);
        Assert.Equal(1, summary.Added);
        Assert.True(summary.SettingsApplied);
        Assert.Equal(AppTheme.Dark, bSettings.Current.Theme);
        Assert.Equal(12, b.Find(Fixtures.Beginner)!.CorrectCount);
        Assert.Equal(40, (await b.OpenAsync(Fixtures.Medium, Ct)).Board.CorrectCount);
        Assert.Single(b.CreationItems());
    }

    [Fact]
    public async Task SettingsAreOnlyAppliedWhenRequested()
    {
        var (a, aSettings) = await DeviceAsync(_a);
        using var _ = a;
        aSettings.Update(s => s with { Theme = AppTheme.Dark });
        using var backup = await ExportAsync(a, aSettings);

        var (b, bSettings) = await DeviceAsync(_b);
        using var __ = b;
        var service = new BackupService(b, bSettings, "1.0.0");
        var summary = await service.ApplyAsync(await service.PreviewAsync(backup, Ct), applySettings: false, Ct);
        Assert.False(summary.SettingsApplied);
        Assert.Equal(AppTheme.System, bSettings.Current.Theme);
    }

    [Fact]
    public async Task MergeKeepsTheMoreCompleteProgress()
    {
        var beginner = Fixtures.Package("beginner");
        var easy = Fixtures.Package("easy");
        var (a, aSettings) = await DeviceAsync(_a);
        using var _ = a;
        await a.SaveProgressAsync(beginner, Fixtures.State(beginner, _clock.UtcNow), Fixtures.Painted(beginner.Image, 20), 20, Ct);
        await a.SaveProgressAsync(easy, Fixtures.State(easy, _clock.UtcNow), Fixtures.Painted(easy.Image, 5), 5, Ct);
        using var backup = await ExportAsync(a, aSettings);

        var (b, bSettings) = await DeviceAsync(_b);
        using var __ = b;
        await b.SaveProgressAsync(beginner, Fixtures.State(beginner, _clock.UtcNow), Fixtures.Painted(beginner.Image, 8), 8, Ct);
        await b.SaveProgressAsync(easy, Fixtures.State(easy, _clock.UtcNow), Fixtures.Painted(easy.Image, 50), 50, Ct);

        var service = new BackupService(b, bSettings, "1.0.0");
        var plan = await service.PreviewAsync(backup, Ct);
        Assert.Equal(RestoreDecision.UseIncomingProgress, plan.Items.Single(i => i.PuzzleId == Fixtures.Beginner).Decision);
        Assert.Equal(RestoreDecision.KeepLocal, plan.Items.Single(i => i.PuzzleId == Fixtures.Easy).Decision);

        await service.ApplyAsync(plan, false, Ct);
        Assert.Equal(20, (await b.OpenAsync(Fixtures.Beginner, Ct)).Board.CorrectCount);
        Assert.Equal(50, (await b.OpenAsync(Fixtures.Easy, Ct)).Board.CorrectCount);
    }

    [Fact]
    public async Task TieUsesNewerLastPlayedAndExactTieKeepsLocal()
    {
        var beginner = Fixtures.Package("beginner");
        var easy = Fixtures.Package("easy");
        var t0 = _clock.UtcNow;
        var (a, aSettings) = await DeviceAsync(_a);
        using var _ = a;
        await a.SaveProgressAsync(beginner, Fixtures.State(beginner, t0.AddHours(1)), Fixtures.Painted(beginner.Image, 6), 6, Ct);
        await a.SaveProgressAsync(easy, Fixtures.State(easy, t0), Fixtures.Painted(easy.Image, 6), 6, Ct);
        using var backup = await ExportAsync(a, aSettings);

        var (b, bSettings) = await DeviceAsync(_b);
        using var __ = b;
        await b.SaveProgressAsync(beginner, Fixtures.State(beginner, t0), Fixtures.Painted(beginner.Image, 6), 6, Ct);
        await b.SaveProgressAsync(easy, Fixtures.State(easy, t0), Fixtures.Painted(easy.Image, 6), 6, Ct);

        var plan = await new BackupService(b, bSettings, "1.0.0").PreviewAsync(backup, Ct);
        Assert.Equal(RestoreDecision.UseIncomingProgress, plan.Items.Single(i => i.PuzzleId == Fixtures.Beginner).Decision);
        Assert.Equal(RestoreDecision.KeepLocal, plan.Items.Single(i => i.PuzzleId == Fixtures.Easy).Decision);
    }

    [Fact]
    public async Task DifferentHashIsReportedAsConflictAndLocalIsUntouched()
    {
        var (a, aSettings) = await DeviceAsync(_a);
        using var _ = a;
        await a.ImportPackageAsync(Fixtures.Bytes("medium"), Ct);
        using var backup = await ExportAsync(a, aSettings);

        var (b, bSettings) = await DeviceAsync(_b);
        using var __ = b;
        var variant = Fixtures.Variant("medium");
        await b.AddPersonalAsync(variant, Ct);

        var service = new BackupService(b, bSettings, "1.0.0");
        var summary = await service.ApplyAsync(await service.PreviewAsync(backup, Ct), false, Ct);
        Assert.Equal(1, summary.Conflicts);
        Assert.Equal(variant.Sha256, b.Find(Fixtures.Medium)!.PackageHash);
    }

    [Fact]
    public async Task OfficialDownloadsRestoreOnlyWhenListedInTheContentRepository()
    {
        var medium = Fixtures.Package("medium");
        var (a, aSettings) = await DeviceAsync(_a);
        using var _ = a;
        await a.AddDownloadedAsync(medium, SourcePath, Blob, Ct);
        using var backup = await ExportAsync(a, aSettings);
        Assert.DoesNotContain(BackupReader.Open(backup).Manifest.Files, f => !f.Path.StartsWith("puzzles/", StringComparison.Ordinal) && f.Path != BackupPaths.Settings);
        backup.Position = 0;

        var (b, bSettings) = await DeviceAsync(_b);
        using var __ = b;
        var service = new BackupService(b, bSettings, "1.0.0", new OfficialCatalogVerifier(b));
        var unverified = await service.PreviewAsync(backup, Ct);
        Assert.Equal(RestoreSkipReason.UnverifiedOfficial, unverified.Items.Single(i => i.PuzzleId == Fixtures.Medium).Reason);

        // A different blob being known is not enough.
        await b.UpdateOfficialAsync(s => s with { KnownBlobs = new HashSet<string>(StringComparer.Ordinal) { new string('0', 40) } }, Ct);
        backup.Position = 0;
        Assert.Equal(RestoreSkipReason.UnverifiedOfficial, (await service.PreviewAsync(backup, Ct)).Items.Single(i => i.PuzzleId == Fixtures.Medium).Reason);

        await b.UpdateOfficialAsync(s => s with { KnownBlobs = new HashSet<string>(StringComparer.Ordinal) { GoodPixel.Content.GitBlob.Sha1(medium.Bytes.Span) } }, Ct);
        backup.Position = 0;
        var summary = await service.ApplyAsync(await service.PreviewAsync(backup, Ct), false, Ct);
        Assert.Equal(1, summary.Added);
        Assert.Contains(b.DiscoverItems(), i => i.PuzzleId == Fixtures.Medium);
        Assert.Equal(PuzzleStorageSource.Downloaded, b.Find(Fixtures.Medium)!.Source);
    }

    [Fact]
    public async Task RevokedPuzzlesAreNeitherExportedNorRestored()
    {
        var medium = Fixtures.Package("medium");
        var (a, aSettings) = await DeviceAsync(_a);
        using var _ = a;
        await a.AddDownloadedAsync(medium, SourcePath, Blob, Ct);
        using var backup = await ExportAsync(a, aSettings);

        var (b, bSettings) = await DeviceAsync(_b);
        using var __ = b;
        await b.RevokeAsync(Fixtures.Medium, 1, Ct);
        var plan = await new BackupService(b, bSettings, "1.0.0", new FakeVerifier(true)).PreviewAsync(backup, Ct);
        Assert.Equal(RestoreSkipReason.Revoked, plan.Items.Single(i => i.PuzzleId == Fixtures.Medium).Reason);

        await a.RevokeAsync(Fixtures.Medium, 1, Ct);
        using var after = await ExportAsync(a, aSettings);
        Assert.DoesNotContain(BackupReader.Open(after).Manifest.Puzzles, p => p.PuzzleId == Fixtures.Medium);
    }

    [Fact]
    public async Task TamperedEntryIsNotRestored()
    {
        var (a, aSettings) = await DeviceAsync(_a);
        using var _ = a;
        await a.ImportPackageAsync(Fixtures.Bytes("medium"), Ct);
        using var backup = await ExportAsync(a, aSettings);

        // Corrupt the compressed payload just after the package entry's local header name.
        var bytes = backup.ToArray();
        var at = IndexOf(bytes, System.Text.Encoding.ASCII.GetBytes(BackupPaths.Package(Fixtures.Medium)));
        Assert.True(at > 0);
        bytes[at + 120] ^= 0xFF;

        var (b, bSettings) = await DeviceAsync(_b);
        using var __ = b;
        var service = new BackupService(b, bSettings, "1.0.0");
        try
        {
            var plan = await service.PreviewAsync(new MemoryStream(bytes), Ct);
            Assert.Equal(RestoreDecision.Skipped, plan.Items.Single(i => i.PuzzleId == Fixtures.Medium).Decision);
            await service.ApplyAsync(plan, false, Ct);
        }
        catch (FormatValidationException)
        {
        }

        Assert.Null(b.Find(Fixtures.Medium));
    }

    [Fact]
    public async Task IncompleteBackupWithoutManifestIsRejected()
    {
        var ms = new MemoryStream();
        using (var w = new BackupWriter(ms))
        {
            w.Add(BackupPaths.Settings, "{}"u8);
        }

        ms.Position = 0;
        var (b, bSettings) = await DeviceAsync(_b);
        using var _ = b;
        await Assert.ThrowsAsync<FormatValidationException>(() => new BackupService(b, bSettings, "1.0.0").PreviewAsync(ms, Ct));
    }

    private static int IndexOf(byte[] haystack, ReadOnlySpan<byte> needle) => haystack.AsSpan().IndexOf(needle);

    private sealed class FakeVerifier(bool result) : IProvenanceVerifier
    {
        public bool Verify(PuzzlePackage package) => result;
    }
}
