using SkiaSharp;

namespace GoodPixel.App.Infrastructure;

/// <summary>Original line icons (24x24 grid, stroked) drawn natively so they tint with the theme.</summary>
public static class Icons
{
    public const string Compass = "M12 3a9 9 0 1 0 0 18a9 9 0 1 0 0-18z M15.5 8.5L13.4 13.4L8.5 15.5L10.6 10.6Z";
    public const string Image = "M4.5 5h15A1.5 1.5 0 0 1 21 6.5v11a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 17.5v-11A1.5 1.5 0 0 1 4.5 5z M8.5 8a1.5 1.5 0 1 0 0 3a1.5 1.5 0 1 0 0-3z M3.5 17l5-5 4 4 3-3 5 5";
    public const string Camera = "M4.5 8H7l2-3h6l2 3h2.5A1.5 1.5 0 0 1 21 9.5v8a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 17.5v-8A1.5 1.5 0 0 1 4.5 8z M12 10a3.5 3.5 0 1 0 0 7a3.5 3.5 0 1 0 0-7z";
    public const string Gear = "gear";
    public const string Search = "M11 4.5a6.5 6.5 0 1 0 0 13a6.5 6.5 0 1 0 0-13z M16 16l4.5 4.5";
    public const string Filter = "M4 5h16l-6 7.5V18l-4 2v-7.5z";
    public const string Back = "M19 12H5 M11 6l-6 6 6 6";
    public const string Chevron = "M9 6l6 6-6 6";
    public const string ChevronLeft = "M15 6l-6 6 6 6";
    public const string ChevronDown = "M6 9l6 6 6-6";
    public const string Brush = "M18.5 3.5l2 2-9 9-2-2z M9 12.5c-2.2 0-4 1.6-4 3.8 0 1.3-.8 2.3-2 2.9 3 1.2 7.2.4 8.2-3.1";
    public const string Sound = "M4 9h4l5-4v14l-5-4H4z M16 9a4 4 0 0 1 0 6 M18.5 6.5a7.5 7.5 0 0 1 0 11";
    public const string SoundOff = "M4 9h4l5-4v14l-5-4H4z M16.5 9.5l5 5 M21.5 9.5l-5 5";
    public const string Haptics = "M9.5 4h5A1.5 1.5 0 0 1 16 5.5v13a1.5 1.5 0 0 1-1.5 1.5h-5A1.5 1.5 0 0 1 8 18.5v-13A1.5 1.5 0 0 1 9.5 4z M5 9v6 M19 9v6 M2.5 10.5v3 M21.5 10.5v3";
    public const string Sparkles = "M10 3l1.8 5.2L17 10l-5.2 1.8L10 17l-1.8-5.2L3 10l5.2-1.8z M18 14l.8 2.2L21 17l-2.2.8L18 20l-.8-2.2L15 17l2.2-.8z";
    public const string CloudDownload = "M7 18a4.5 4.5 0 0 1-.6-9A6 6 0 0 1 18 8.5a4.5 4.5 0 0 1-1 9.5 M12 11v8 M9 16l3 3 3-3";
    public const string Database = "M5 6c0-1.7 3.1-3 7-3s7 1.3 7 3-3.1 3-7 3-7-1.3-7-3z M5 6v12c0 1.7 3.1 3 7 3s7-1.3 7-3V6 M5 12c0 1.7 3.1 3 7 3s7-1.3 7-3";
    public const string Archive = "M6.5 3H14l5 5v11.5a1.5 1.5 0 0 1-1.5 1.5h-11A1.5 1.5 0 0 1 5 19.5v-15A1.5 1.5 0 0 1 6.5 3z M14 3v5h5 M10 6h1 M10 9h1 M10 12h1 M9.5 15h2v3h-2z";
    public const string Gamepad = "M7 8h10a4 4 0 0 1 4 4v1a3 3 0 0 1-5.4 1.8L14.5 14h-5l-1.1 1.8A3 3 0 0 1 3 13v-1a4 4 0 0 1 4-4z M8 10.5v3 M6.5 12h3 M15.5 11h.5 M17.5 13h.5";
    public const string Accessibility = "M12 3a9 9 0 1 0 0 18a9 9 0 1 0 0-18z M12 6.5a1.3 1.3 0 1 0 0 2.6a1.3 1.3 0 1 0 0-2.6z M8 10.5l4 1 4-1 M12 11.5v3 M12 14.5l-2 3.5 M12 14.5l2 3.5";
    public const string Info = "M12 3a9 9 0 1 0 0 18a9 9 0 1 0 0-18z M12 11v5.5 M12 7.6v.4";
    public const string Shield = "M12 3l7 3v5c0 4.5-3 8-7 10-4-2-7-5.5-7-10V6z M9 12l2 2 4-4";
    public const string Trash = "M4 7h16 M9 7V4h6v3 M6 7l1 13h10l1-13 M10 11v5 M14 11v5";
    public const string Download = "M12 4v11 M7 10l5 5 5-5 M5 19h14";
    public const string Share = "M12 15V4 M8 8l4-4 4 4 M6 12v7.5h12V12";
    public const string File = "M6.5 3H14l5 5v11.5a1.5 1.5 0 0 1-1.5 1.5h-11A1.5 1.5 0 0 1 5 19.5v-15A1.5 1.5 0 0 1 6.5 3z M14 3v5h5";
    public const string FileImport = "M6.5 3H14l5 5v11.5a1.5 1.5 0 0 1-1.5 1.5h-11A1.5 1.5 0 0 1 5 19.5v-15A1.5 1.5 0 0 1 6.5 3z M14 3v5h5 M12 10v7 M9 14l3 3 3-3";
    public const string FileExport = "M6.5 3H14l5 5v11.5a1.5 1.5 0 0 1-1.5 1.5h-11A1.5 1.5 0 0 1 5 19.5v-15A1.5 1.5 0 0 1 6.5 3z M14 3v5h5 M12 17v-7 M9 13l3-3 3 3";
    public const string Refresh = "M20 11a8 8 0 0 0-14.5-4.5L4 8 M4 4v4h4 M4 13a8 8 0 0 0 14.5 4.5L20 16 M20 20v-4h-4";
    public const string CheckCircle = "M12 3a9 9 0 1 0 0 18a9 9 0 1 0 0-18z M8 12l3 3 5-6";
    public const string Check = "M5 12.5l4.5 4.5L19 7.5";
    public const string Calendar = "M5.5 5h13A1.5 1.5 0 0 1 20 6.5v12a1.5 1.5 0 0 1-1.5 1.5h-13A1.5 1.5 0 0 1 4 18.5v-12A1.5 1.5 0 0 1 5.5 5z M4 10h16 M8 3v4 M16 3v4";
    public const string Antenna = "M12 11v10 M9 21h6 M8.5 7.5a5 5 0 0 0 0 7 M15.5 7.5a5 5 0 0 1 0 7 M5.5 4.5a9 9 0 0 0 0 13 M18.5 4.5a9 9 0 0 1 0 13 M12 9.5a1.5 1.5 0 1 0 0 3a1.5 1.5 0 1 0 0-3z";
    public const string Grid = "M9 4v16 M15 4v16 M4 9h16 M4 15h16";
    public const string TextSize = "M3 18l5-12 5 12 M5 14h6 M15 10.5a3 3 0 0 1 6 0V18 M21 14.5h-3.5a2 2 0 1 0 0 4H21";
    public const string Motion = "M12 10a2 2 0 1 0 0 4a2 2 0 1 0 0-4z M7.5 7.5a6.5 6.5 0 0 0 0 9 M16.5 7.5a6.5 6.5 0 0 1 0 9 M4.5 4.5a10.5 10.5 0 0 0 0 15 M19.5 4.5a10.5 10.5 0 0 1 0 15";
    public const string Code = "M8 7l-5 5 5 5 M16 7l5 5-5 5 M14 4l-4 16";
    public const string Phone = "M8.5 3h7A1.5 1.5 0 0 1 17 4.5v15a1.5 1.5 0 0 1-1.5 1.5h-7A1.5 1.5 0 0 1 7 19.5v-15A1.5 1.5 0 0 1 8.5 3z M11 18h2";
    public const string Close = "M6 6l12 12 M18 6L6 18";
    public const string Plus = "M12 5v14 M5 12h14";
    public const string Minus = "M5 12h14";
    public const string Tap = "M9 11V5.5a1.5 1.5 0 0 1 3 0V11 M12 10V8.5a1.5 1.5 0 0 1 3 0V11 M15 10.5a1.5 1.5 0 0 1 3 0V14a7 7 0 0 1-7 7h-.5a6 6 0 0 1-5-2.7L3.7 15a1.5 1.5 0 0 1 2.5-1.7L9 16";
    public const string Drag = "M12 3v18 M3 12h18 M9 6l3-3 3 3 M9 18l3 3 3-3 M6 9l-3 3 3 3 M18 9l3 3-3 3";
    public const string Pinch = "M14 4h6v6 M20 4l-7 7 M10 20H4v-6 M4 20l7-7";
    public const string Hold = "M12 9a3 3 0 1 0 0 6a3 3 0 1 0 0-6z M12 5a7 7 0 1 0 0 14a7 7 0 1 0 0-14z";
    public const string Palette = "M12 3a9 9 0 1 0 0 18c1 0 1.6-.7 1.6-1.5 0-.4-.2-.8-.5-1.1-.3-.3-.4-.6-.4-1 0-.8.7-1.4 1.5-1.4H16a5 5 0 0 0 5-5c0-4.4-4-8-9-8z M7.5 11.5h.5 M10 7.5h.5 M14.5 7.5h.5 M17 11h.5";
    public const string Warning = "M12 4l9 16H3z M12 10v4.5 M12 17.3v.4";
    public const string Offline = "M3 3l18 18 M8.5 16.5a5 5 0 0 1 7 0 M5 12.5a10 10 0 0 1 4-2.4 M14.5 10.2A10 10 0 0 1 19 12.5 M2 9a15 15 0 0 1 4-2.6 M10.5 5.1A15 15 0 0 1 22 9 M12 19.5h.01";
    public const string More = "M5 10.8a1.2 1.2 0 1 0 0 2.4a1.2 1.2 0 1 0 0-2.4z M12 10.8a1.2 1.2 0 1 0 0 2.4a1.2 1.2 0 1 0 0-2.4z M19 10.8a1.2 1.2 0 1 0 0 2.4a1.2 1.2 0 1 0 0-2.4z";
    public const string Squares = "M4.5 4.5h6v6h-6z M13.5 4.5h6v6h-6z M4.5 13.5h6v6h-6z M13.5 13.5h6v6h-6z";
    public const string Play = "M12 3a9 9 0 1 0 0 18a9 9 0 1 0 0-18z M10 8.5l5.5 3.5-5.5 3.5z";
    public const string Heart = "M12 20s-7.5-4.6-9-9.4C2 7.3 4.2 4.5 7.3 4.5c2 0 3.6 1.1 4.7 2.8 1.1-1.7 2.7-2.8 4.7-2.8 3.1 0 5.3 2.8 4.3 6.1C19.5 15.4 12 20 12 20z";

    private static readonly Dictionary<string, SKPath> Cache = [];

    public static SKPath Path(string data)
    {
        lock (Cache)
        {
            if (!Cache.TryGetValue(data, out var path))
            {
                path = data == Gear ? BuildGear() : SKPath.ParseSvgPathData(data) ?? new SKPath();
                Cache[data] = path;
            }

            return path;
        }
    }

    private static SKPath BuildGear()
    {
        var p = new SKPath();
        const int teeth = 8;
        const double outer = 9.2, inner = 7.0;
        for (var i = 0; i < teeth * 4; i++)
        {
            var a = (i / (double)(teeth * 4) * Math.PI * 2) - (Math.PI / 2);
            var r = (i % 4) is 0 or 1 ? outer : inner;
            var x = (float)(12 + (r * Math.Cos(a)));
            var y = (float)(12 + (r * Math.Sin(a)));
            if (i == 0)
            {
                p.MoveTo(x, y);
            }
            else
            {
                p.LineTo(x, y);
            }
        }

        p.Close();
        p.AddCircle(12, 12, 3.2f);
        return p;
    }
}
