using GoodPixel.Content.Sync;
using GoodPixel.Storage;
using GoodPixel.Storage.Backup;
using GoodPixel.Storage.Content;
using GoodPixel.Storage.Library;
using GoodPixel.Storage.Settings;

namespace GoodPixel.App.Services;

/// <summary>Composition root: one instance per app process. Everything is local; no accounts or remote user data.</summary>
public sealed class AppServices
{
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SemaphoreSlim _syncGate = new(1, 1);

    private AppServices(StoragePaths paths)
    {
        Paths = paths;
        paths.EnsureCreated();
        Settings = new SettingsStore(paths);
        Library = new LibraryService(paths, new BundledContent());
        Backup = new BackupService(Library, Settings, AppInfo.Current.VersionString, new OfficialCatalogVerifier(Library));
        Feedback = new FeedbackService(Settings, PlatformFeedback.CreateAudio(), PlatformFeedback.CreateHaptics());
        Thumbnails = new ThumbnailCache();
        // Platform-native handler; GitHub requires a User-Agent. No credentials are ever sent.
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("GoodPixel/" + AppInfo.Current.VersionString);
        Sync = new ContentSyncService(OfficialContent.Repository, new LibraryContentStore(Library, Settings), new MauiNetworkPolicy(Settings), http);
    }

    public static AppServices Current { get; private set; } = null!;

    public StoragePaths Paths { get; }

    public SettingsStore Settings { get; }

    public LibraryService Library { get; }

    public BackupService Backup { get; }

    public FeedbackService Feedback { get; }

    public ThumbnailCache Thumbnails { get; }

    public ContentSyncService Sync { get; }

    public Task Ready => _ready.Task;

    public SyncState SyncStatus { get; private set; } = new(SyncPhase.Idle, null, null);

    public event EventHandler? SyncStatusChanged;

    /// <summary>Files handed to the app by the OS (open-with / share) waiting for the UI.</summary>
    public IncomingFiles Incoming { get; } = new();

    public static AppServices Create()
    {
        Current = new AppServices(new StoragePaths(Path.Combine(FileSystem.Current.AppDataDirectory, "goodpixel")));
        return Current;
    }

    public async Task InitializeAsync()
    {
        try
        {
            await Library.InitializeAsync().ConfigureAwait(false);
            _ready.TrySetResult();
        }
        catch (Exception ex)
        {
            _ready.TrySetException(ex);
            throw;
        }
    }

    /// <summary>Runs one content check unless another is running. Never throws for network conditions.</summary>
    public async Task<SyncReport?> CheckForContentAsync(SyncTrigger trigger, CancellationToken ct = default)
    {
        if (!Sync.IsConfigured)
        {
            SetSync(new SyncState(SyncPhase.NotConfigured, null, null));
            return null;
        }

        if (!await _syncGate.WaitAsync(0, ct).ConfigureAwait(false))
        {
            return null;
        }

        try
        {
            SetSync(new SyncState(SyncPhase.Running, null, null));
            var report = await Sync.SyncAsync(trigger, ct).ConfigureAwait(false);
            SetSync(new SyncState(SyncPhase.Idle, report, null));
            return report;
        }
        catch (OperationCanceledException)
        {
            SetSync(new SyncState(SyncPhase.Idle, null, null));
            return null;
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or UnauthorizedAccessException)
        {
            SetSync(new SyncState(SyncPhase.Error, null, ex.GetType().Name));
            return null;
        }
        finally
        {
            _syncGate.Release();
        }
    }

    private void SetSync(SyncState s)
    {
        SyncStatus = s;
        SyncStatusChanged?.Invoke(this, EventArgs.Empty);
    }
}

public enum SyncPhase
{
    Idle,
    Running,
    Error,
    NotConfigured,
}

public sealed record SyncState(SyncPhase Phase, SyncReport? LastReport, string? Error);

/// <summary>Bundled starter puzzles shipped as MAUI raw assets.</summary>
public sealed class BundledContent : IBundledContent
{
    public IReadOnlyList<string> AssetNames { get; } = ["beginner", "easy", "medium", "hard", "expert"];

    public async Task<byte[]> ReadAsync(string assetName, CancellationToken ct = default)
    {
        await using var s = await FileSystem.Current.OpenAppPackageFileAsync($"puzzles/{assetName}.goodpixel").ConfigureAwait(false);
        using var ms = new MemoryStream();
        await s.CopyToAsync(ms, ct).ConfigureAwait(false);
        return ms.ToArray();
    }
}

/// <summary>Current connectivity plus the user's download settings.</summary>
public sealed class MauiNetworkPolicy(SettingsStore settings) : INetworkPolicy
{
    public bool IsOnline => Connectivity.Current.NetworkAccess == NetworkAccess.Internet;

    public bool IsCellular
    {
        get
        {
            var profiles = Connectivity.Current.ConnectionProfiles.ToList();
            return profiles.Contains(ConnectionProfile.Cellular) && !profiles.Contains(ConnectionProfile.WiFi) && !profiles.Contains(ConnectionProfile.Ethernet);
        }
    }

    public bool CellularDownloadsAllowed => settings.Current.CellularDownloads;

    public bool AutomaticDownloadsEnabled => settings.Current.AutomaticDownloads;
}

/// <summary>Queue of OS-provided files (opened with Good Pixel or shared to it).</summary>
public sealed class IncomingFiles
{
    private readonly Queue<IncomingFile> _queue = new();

    public event EventHandler? Arrived;

    public void Enqueue(IncomingFile file)
    {
        lock (_queue)
        {
            _queue.Enqueue(file);
        }

        Arrived?.Invoke(this, EventArgs.Empty);
    }

    public bool TryDequeue(out IncomingFile file)
    {
        lock (_queue)
        {
            return _queue.TryDequeue(out file!);
        }
    }
}

/// <summary>A file received from the OS, already copied (size-bounded) into app temp storage.</summary>
public sealed record IncomingFile(string FileName, string TempPath);
