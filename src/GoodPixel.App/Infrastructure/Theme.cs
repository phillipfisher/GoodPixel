namespace GoodPixel.App.Infrastructure;

/// <summary>Design tokens (colors, spacing, sizes) shared by every screen. Light/dark pairs follow the OS or user override.</summary>
public static class Theme
{
    public static readonly (Color Light, Color Dark) Background = (Color.FromArgb("#F5F3FF"), Color.FromArgb("#0E1126"));
    public static readonly (Color Light, Color Dark) Surface = (Color.FromArgb("#FFFFFF"), Color.FromArgb("#1A1E3A"));
    public static readonly (Color Light, Color Dark) SurfaceAlt = (Color.FromArgb("#EFEBFD"), Color.FromArgb("#252A4B"));
    public static readonly (Color Light, Color Dark) Accent = (Color.FromArgb("#6D35E8"), Color.FromArgb("#9B74FF"));
    public static readonly (Color Light, Color Dark) AccentSoft = (Color.FromArgb("#E9E1FF"), Color.FromArgb("#2F2A5E"));
    public static readonly (Color Light, Color Dark) OnAccent = (Colors.White, Color.FromArgb("#0E1126"));
    public static readonly (Color Light, Color Dark) Text = (Color.FromArgb("#141A46"), Color.FromArgb("#F2F0FF"));
    public static readonly (Color Light, Color Dark) TextSecondary = (Color.FromArgb("#55597A"), Color.FromArgb("#B9B8D6"));
    public static readonly (Color Light, Color Dark) Divider = (Color.FromArgb("#E4DEF5"), Color.FromArgb("#30355A"));
    public static readonly (Color Light, Color Dark) Danger = (Color.FromArgb("#C81E1E"), Color.FromArgb("#FF8A8A"));
    public static readonly (Color Light, Color Dark) DangerSoft = (Color.FromArgb("#FDE4E6"), Color.FromArgb("#3E1E2C"));
    public static readonly (Color Light, Color Dark) Success = (Color.FromArgb("#1E9E3A"), Color.FromArgb("#5AD97A"));
    public static readonly (Color Light, Color Dark) Shadow = (Color.FromArgb("#1F6D35E8"), Color.FromArgb("#40000000"));

    public const double Gap = 12;
    public const double PagePadding = 16;
    public const double CardRadius = 18;
    public const double MinTouch = 48;
    public const double MaxContentWidth = 720;

    /// <summary>The shared player, PIN and time screens in Good Pixel's colors.</summary>
    public static Good.Family.Client.FamilyTheme Family { get; } = new(
        new(Background.Light, Surface.Light, Text.Light, TextSecondary.Light, Accent.Light, OnAccent.Light, Divider.Light, Danger.Light),
        new(Background.Dark, Surface.Dark, Text.Dark, TextSecondary.Dark, Accent.Dark, OnAccent.Dark, Divider.Dark, Danger.Dark));

    public static bool IsDark => Application.Current?.RequestedTheme == AppTheme.Dark;

    public static Color Resolve((Color Light, Color Dark) pair) => IsDark ? pair.Dark : pair.Light;

    public static T Themed<T>(this T element, BindableProperty property, (Color Light, Color Dark) pair)
        where T : BindableObject
    {
        element.SetAppThemeColor(property, pair.Light, pair.Dark);
        return element;
    }

    public static void Apply(Storage.Settings.AppTheme theme)
    {
        if (Application.Current is { } app)
        {
            app.UserAppTheme = theme switch
            {
                Storage.Settings.AppTheme.Light => AppTheme.Light,
                Storage.Settings.AppTheme.Dark => AppTheme.Dark,
                _ => AppTheme.Unspecified,
            };
        }
    }
}
