using Good.Family.Client.Views;

namespace GoodPixel.App.Services;

/// <summary>
/// Good Family's Prevent In-Game Deletes. Await this before every action that destroys progress and before its own
/// confirmation. It answers at once for unprotected players and asks for the Family PIN otherwise.
/// </summary>
public static class DeleteProtection
{
    /// <param name="page">The page that shows the action.</param>
    /// <param name="action">What will happen, for example "Restart “Sunflower”". Shown to the parent.</param>
    public static Task<bool> AllowAsync(Page page, string action) =>
        IPlatformApplication.Current!.Services.GetRequiredService<FamilyDeleteGuard>().AllowAsync(page, action);
}
