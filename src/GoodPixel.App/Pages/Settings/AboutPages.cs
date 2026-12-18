using GoodPixel.App.Controls;
using GoodPixel.App.Infrastructure;
using GoodPixel.App.Resources.Strings;
using Microsoft.Maui.ApplicationModel;

namespace GoodPixel.App.Pages;

/// <summary>About: logo, version, free/no ads/no accounts, credits, open format, licenses and privacy.</summary>
public sealed class AboutPage : SubPage
{
    internal const string SupportEmail = "admin@sournerd.com";
    internal const string Website = "https://phillipfisher.github.io/GoodPixel.Website/";

    public AboutPage()
        : base(AppResources.TabSettings)
    {
        var name = new Label { Text = "Good Pixel", FontSize = 40, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center }.Themed(Label.TextColorProperty, Theme.Text);
        var tag = new Label { Text = AppResources.Tagline, FontSize = 13, CharacterSpacing = 4, HorizontalTextAlignment = TextAlignment.Center }.Themed(Label.TextColorProperty, Theme.Text);
        var logo = new HorizontalStackLayout
        {
            Spacing = 12,
            HorizontalOptions = LayoutOptions.Center,
            Children = { new PixelMark(80) { VerticalOptions = LayoutOptions.Center }, new VerticalStackLayout { VerticalOptions = LayoutOptions.Center, Children = { name, tag } } },
        };
        AutomationProperties.SetIsInAccessibleTree(logo, false);
        Add(Ui.Card(new VerticalStackLayout
        {
            Spacing = 8,
            Padding = new Thickness(20, 24),
            Children =
            {
                logo,
                Ui.Title(Labels.Format(AppResources.AboutTitleFormat, AppInfo.Current.VersionString), 24),
                Ui.Text(AppResources.AboutTagline, 16, secondary: true, align: TextAlignment.Center),
            },
        }));
        Add(Ui.RowsCard(
            Ui.Row(Icons.File, AppResources.OpenPuzzleFormat, onTap: () => Nav.PushAsync(InfoPages.Format())),
            Ui.Row(Icons.Code, AppResources.OpenSourceLicenses, onTap: () => Nav.PushAsync(InfoPages.Licenses())),
            Ui.Row(Icons.Shield, AppResources.Privacy, onTap: () => Nav.PushAsync(InfoPages.Privacy())),
            Ui.Row(Icons.Info, AppResources.ContactSupport, SupportEmail, onTap: () => OpenWebsiteAsync(this, "support/"))));
        Add(Section(AppResources.Credits, AppResources.CreditsText));
        Add(Ui.InfoNote(Icons.Image, AppResources.AboutPhotosNote));
    }

    internal static async Task OpenWebsiteAsync(Page page, string path)
    {
        var url = Website + path;
        if (!await Launcher.Default.TryOpenAsync(new Uri(url)))
        {
            await page.DisplayAlertAsync(AppResources.WebsiteUnavailable, url, AppResources.Ok);
        }
    }

    internal static View Section(string heading, string text)
    {
        var h = Ui.Text(heading, 18, bold: true);
        SemanticProperties.SetHeadingLevel(h, SemanticHeadingLevel.Level2);
        return Ui.Card(new VerticalStackLayout { Spacing = 6, Padding = new Thickness(18, 16), Children = { h, Ui.Text(text, 15, secondary: true) } });
    }
}

/// <summary>Read-only text pages (privacy, open format, licenses) built from localized sections.</summary>
public static class InfoPages
{
    public static SubPage Privacy()
    {
        var page = Build(AppResources.Privacy, AppResources.PrivacyPageSubtitle, Icons.Shield,
        [
            (AppResources.PrivacySection1, AppResources.PrivacyText1),
            (AppResources.PrivacySection2, AppResources.PrivacyText2),
            (AppResources.PrivacySection3, AppResources.PrivacyText3),
            (AppResources.PrivacySection4, AppResources.PrivacyText4),
            (AppResources.PrivacySection5, AppResources.PrivacyText5),
            (AppResources.PrivacySection6, AppResources.PrivacyText6),
        ]);
        page.Add(AboutPage.Section(AppResources.ContactSupport, AboutPage.SupportEmail));
        page.Add(Ui.RowsCard(Ui.Row(Icons.Shield, AppResources.ViewPrivacyPolicy, onTap: () => AboutPage.OpenWebsiteAsync(page, "privacy/"))));
        return page;
    }

    public static SubPage Format() => Build(AppResources.OpenPuzzleFormat, AppResources.FormatPageSubtitle, Icons.File,
    [
        (AppResources.FormatSection1, AppResources.FormatText1),
        (AppResources.FormatSection2, AppResources.FormatText2),
        (AppResources.FormatSection3, AppResources.FormatText3),
        (AppResources.FormatSection4, AppResources.FormatText4),
    ]);

    public static SubPage Licenses() => Build(AppResources.OpenSourceLicenses, AppResources.LicensesSubtitle, Icons.Code,
    [
        ("Good Pixel", AppResources.LicenseGoodPixel),
        (".NET", AppResources.LicenseDotnet),
        ("SkiaSharp", AppResources.LicenseSkiaSharp),
        ("Skia", AppResources.LicenseSkia),
        (AppResources.Credits, AppResources.LicenseAssets),
    ]);

    private static SubPage Build(string title, string subtitle, string icon, (string Heading, string Text)[] sections)
    {
        var page = new SubPage(AppResources.TabSettings);
        page.Add(Ui.Card(new Grid { Padding = new Thickness(14, 12), Children = { Ui.ScreenTitle(title, subtitle, icon) } }));
        foreach (var (heading, text) in sections)
        {
            page.Add(AboutPage.Section(heading, text));
        }

        return page;
    }
}
