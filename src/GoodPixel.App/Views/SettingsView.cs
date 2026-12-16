using GoodPixel.App.Controls;
using GoodPixel.App.Infrastructure;
using GoodPixel.App.Pages;
using GoodPixel.App.Resources.Strings;
using GoodPixel.App.Services;
using GoodPixel.Storage.Settings;

namespace GoodPixel.App.Views;

/// <summary>Settings tab: quick switches plus entries to every settings section. Switches persist immediately.</summary>
public sealed class SettingsView : TabView
{
    private readonly Label _themeSubtitle;
    private readonly Switch _sound;
    private readonly Switch _haptics;
    private readonly Switch _smartFill;

    public SettingsView()
    {
        var settings = AppServices.Current.Settings;
        var s = settings.Current;
        var appearance = Ui.Row(Icons.Brush, AppResources.Appearance, ThemeName(s.Theme), onTap: () => Nav.PushAsync(new AppearancePage()));
        _themeSubtitle = (Label)((VerticalStackLayout)appearance.Children[1])[1];
        var sound = SettingsRows.Switch(Icons.Sound, AppResources.Sound, null, s.SoundEnabled, (x, v) => x with { SoundEnabled = v }, out _sound);
        var haptics = SettingsRows.Switch(Icons.Haptics, AppResources.Haptics, null, s.HapticsEnabled, (x, v) => x with { HapticsEnabled = v }, out _haptics);
        var smart = SettingsRows.Switch(Icons.Sparkles, AppResources.SmartFill, AppResources.SmartFillSubtitle, s.SmartFill, (x, v) => x with { SmartFill = v }, out _smartFill);

        var column = new VerticalStackLayout
        {
            Spacing = 14,
            Padding = new Thickness(Theme.PagePadding, 4, Theme.PagePadding, 16),
            MaximumWidthRequest = Theme.MaxContentWidth,
            Children =
            {
                Ui.RowsCard(appearance, sound, haptics, smart),
                Ui.RowsCard(
                    Ui.Row(Icons.CloudDownload, AppResources.DownloadsContent, AppResources.DownloadsContentSubtitle, onTap: () => Nav.PushAsync(new DownloadsPage())),
                    Ui.Row(Icons.Database, AppResources.ManageStorage, AppResources.ManageStorageSubtitle, onTap: () => Nav.PushAsync(new StoragePage())),
                    Ui.Row(Icons.Archive, AppResources.BackupRestore, AppResources.BackupRestoreSubtitle, onTap: () => Nav.PushAsync(new BackupPage())),
                    Ui.Row(Icons.Image, AppResources.MyCreations, AppResources.MyCreationsSubtitle, onTap: () => Nav.PushAsync(new CreationsPage()))),
                Ui.RowsCard(
                    Ui.Row(Icons.Gamepad, AppResources.Gameplay, AppResources.GameplaySubtitle, onTap: () => Nav.PushAsync(new GameplayPage())),
                    Ui.Row(Icons.Accessibility, AppResources.Accessibility, AppResources.AccessibilitySubtitle, onTap: () => Nav.PushAsync(new AccessibilityPage()))),
                Ui.RowsCard(
                    Ui.Row(Icons.Info, AppResources.AboutGoodPixel, Labels.Format(AppResources.AboutSubtitleFormat, AppInfo.Current.VersionString), onTap: () => Nav.PushAsync(new AboutPage())),
                    Ui.Row(Icons.Shield, AppResources.Privacy, AppResources.PrivacySubtitle, onTap: () => Nav.PushAsync(InfoPages.Privacy()))),
            },
        };
        var root = new Grid { RowDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
        root.Add(new ScrollView { Content = column }, 0, 0);
        root.Add(new LandscapeFooter(110), 0, 1);
        Content = root;
        settings.Changed += (_, x) => Dispatcher.Dispatch(() => Sync(x));
    }

    public static string ThemeName(Storage.Settings.AppTheme theme) => theme switch
    {
        Storage.Settings.AppTheme.Light => AppResources.ThemeLight,
        Storage.Settings.AppTheme.Dark => AppResources.ThemeDark,
        _ => AppResources.ThemeSystem,
    };

    public override void Shown() => Sync(AppServices.Current.Settings.Current);

    private void Sync(AppSettings s)
    {
        _themeSubtitle.Text = ThemeName(s.Theme);
        _sound.IsToggled = s.SoundEnabled;
        _haptics.IsToggled = s.HapticsEnabled;
        _smartFill.IsToggled = s.SmartFill;
    }
}

/// <summary>Settings-bound switch rows shared by the Settings tab and its sections.</summary>
public static class SettingsRows
{
    /// <summary>Switch row that writes through <see cref="SettingsStore.Update"/> only when the value really changes.</summary>
    public static Grid Switch(string icon, string title, string? subtitle, bool value, Func<AppSettings, bool, AppSettings> apply, out Switch toggle)
    {
        var row = Ui.SwitchRow(icon, title, subtitle, value, v =>
        {
            var store = AppServices.Current.Settings;
            if (apply(store.Current, v) != store.Current)
            {
                store.Update(x => apply(x, v));
            }
        });
        toggle = (Switch)row.Children[2];
        return row;
    }
}
