using GoodPixel.App.Controls;
using GoodPixel.App.Infrastructure;
using GoodPixel.App.Pages;
using GoodPixel.App.Resources.Strings;
using GoodPixel.App.Services;
using Microsoft.Maui.Controls.Shapes;

namespace GoodPixel.App.Views;

/// <summary>
/// Create tab: choose a photo with the native picker (no library-wide permission) to start the
/// crop → difficulty → preview flow, or import a .goodpixel file. Photos are processed only on this device.
/// </summary>
public sealed class CreateView : TabView
{
    private bool _busy;

    public CreateView()
    {
        var art = new Border
        {
            WidthRequest = 132,
            HeightRequest = 132,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 32 },
            HorizontalOptions = LayoutOptions.Center,
            Content = new IconView(Icons.Image, 76) { HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center }
                .Themed(IconView.ColorProperty, Theme.Accent),
        }.Themed(VisualElement.BackgroundColorProperty, Theme.AccentSoft);
        AutomationProperties.SetIsInAccessibleTree(art, false);
        var heroTitle = Ui.Title(AppResources.ChoosePhoto, 26, TextAlignment.Center);
        var heroText = Ui.Text(AppResources.ChoosePhotoSubtitle, 15, secondary: true, align: TextAlignment.Center);
        var hero = Ui.Card(new VerticalStackLayout
        {
            Spacing = 16,
            Padding = new Thickness(24, 44, 24, 36),
            Children = { art, heroTitle, heroText },
        });
        hero.MinimumHeightRequest = 300;
        Ui.MakeButton(hero, AppResources.ChoosePhoto, ChoosePhotoAsync);

        var import = Ui.Card(Ui.Row(Icons.File, AppResources.ImportFile, onTap: ImportAsync), 0);
        var note = Ui.InfoNote(Icons.Shield, AppResources.CreatePrivacyNote);

        var column = new VerticalStackLayout
        {
            Spacing = 14,
            Padding = new Thickness(Theme.PagePadding, 4, Theme.PagePadding, 16),
            MaximumWidthRequest = Theme.MaxContentWidth,
            Children = { hero, import, note },
        };
        var root = new Grid { RowDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
        root.Add(new ScrollView { Content = column }, 0, 0);
        root.Add(new LandscapeFooter(110), 0, 1);
        Content = root;
    }

    private async Task ChoosePhotoAsync()
    {
        if (_busy || this.FindAppPage() is not { } page)
        {
            return;
        }

        _busy = true;
        try
        {
            FileResult? file;
            try
            {
                var picked = await MediaPicker.Default.PickPhotosAsync(new MediaPickerOptions { SelectionLimit = 1, Title = AppResources.ChoosePhoto });
                file = picked?.FirstOrDefault();
            }
            catch (PermissionException)
            {
                await page.AlertAsync(Icons.Image, AppResources.PhotosDeniedTitle, AppResources.PhotosDeniedMessage);
                return;
            }
            catch (FeatureNotSupportedException)
            {
                await page.AlertAsync(Icons.Warning, AppResources.PhotoUnsupportedTitle, AppResources.PhotoPickerUnavailable);
                return;
            }

            if (file is null)
            {
                return;
            }

            var decoded = await page.BusyAsync(AppResources.OpeningPhoto, async () =>
            {
                try
                {
                    await using var stream = await file.OpenReadAsync();
                    return await PhotoDecoder.DecodeAsync(stream);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return new DecodedPhoto(PhotoDecodeStatus.Unsupported);
                }
            });

            switch (decoded.Status)
            {
                case PhotoDecodeStatus.Ok:
                    await Nav.PushAsync(new CropPage(decoded.Image!));
                    break;
                case PhotoDecodeStatus.TooLarge:
                    await page.AlertAsync(Icons.Warning, AppResources.PhotoUnsupportedTitle, AppResources.PhotoTooLarge);
                    break;
                default:
                    await page.AlertAsync(Icons.Warning, AppResources.PhotoUnsupportedTitle, AppResources.PhotoUnsupported);
                    break;
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task ImportAsync()
    {
        if (_busy || this.FindAppPage() is not { } page)
        {
            return;
        }

        _busy = true;
        string? temp = null;
        try
        {
            var types = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
            {
                [DevicePlatform.Android] = [FileHelpers.PuzzleMime, "application/zip", "application/octet-stream"],
                [DevicePlatform.iOS] = ["com.phillipfisher.goodpixel.puzzle", "public.zip-archive"],
                [DevicePlatform.MacCatalyst] = ["com.phillipfisher.goodpixel.puzzle", "public.zip-archive"],
                [DevicePlatform.WinUI] = [GoodPixel.Formats.Packages.PuzzlePackage.FileExtension],
            });
            var file = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = AppResources.ImportFile, FileTypes = types });
            if (file is null)
            {
                return;
            }

            temp = await page.BusyAsync(AppResources.Importing, async () =>
            {
                try
                {
                    await using var stream = await file.OpenReadAsync();
                    return await FileHelpers.CopyBoundedAsync(stream, file.FileName);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return null;
                }
            });
            if (temp is null)
            {
                await page.AlertAsync(Icons.Warning, AppResources.ImportFailedTitle, AppResources.ImportReadFailed);
                return;
            }

            await ImportFlow.ImportFileAsync(page, temp);
        }
        catch (PermissionException)
        {
            await page.AlertAsync(Icons.Warning, AppResources.ImportFailedTitle, AppResources.ImportReadFailed);
        }
        finally
        {
            if (temp is not null)
            {
                FileHelpers.TryDelete(temp);
            }

            _busy = false;
        }
    }
}
