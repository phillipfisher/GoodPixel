using Good.Family.Client;
using Good.Family.Core;
using Good.Frame;
using Good.Frame.Players;

namespace GoodPixel.App.Services;

/// <summary>Connects Good Pixel to the shared players. Each player has a complete data folder: library, progress and settings.</summary>
public sealed class PixelGame : IGoodGame
{
    // "goodpixel" is where versions without players kept everything. It becomes the default player's folder.
    private readonly PlayerFolders _folders = new(
        Path.Combine(FileSystem.Current.AppDataDirectory, "goodpixel-players"),
        Path.Combine(FileSystem.Current.AppDataDirectory, "goodpixel"));

    public Page CreateMainPage(ProfileSummary player) => App.CreateRoot();

    public Task<GameProfileInfo> GetInfoAsync(Guid profileId, CancellationToken cancellationToken) => Task.FromResult(new GameProfileInfo());

    public Task LoadAsync(ProfileSummary profile, CancellationToken cancellationToken)
    {
        // Loading continues in the background; MainPage waits for it and shows storage errors itself.
        _ = ((App)Application.Current!).StartAsync(AppServices.Create(_folders.Open(profile.Id)));
        return Task.CompletedTask;
    }

    public Task SaveAsync(Guid profileId, CancellationToken cancellationToken) => App.SaveOpenWork?.Invoke() ?? Task.CompletedTask;

    public Task SaveAndCloseAsync(Guid profileId, SessionEndReason reason, CancellationToken cancellationToken) => SaveAsync(profileId, cancellationToken);

    public Task<bool> HasPreProfileDataAsync(CancellationToken cancellationToken) => Task.FromResult(_folders.HasPreProfileData());

    public Task<MigrationResult> MigrateAsync(MigrationRequest request, CancellationToken cancellationToken) => Task.FromResult(_folders.Migrate(request));
}
