#:project ../../../../src/GoodPixel.Formats/GoodPixel.Formats.csproj
#:property TreatWarningsAsErrors=false
#:property PublishAot=false

// Draws the five original, procedurally generated sample artworks used by docs/generator/samples/batch.json.
// Everything is computed from code below (no external images), so the artwork is original to this repository.
// Run from the repository root:  dotnet run docs/generator/samples/tools/draw-sample-art.cs
using GoodPixel.Formats.Png;

var outDir = Path.GetFullPath(args.Length > 0 ? args[0] : Path.Combine("docs", "generator", "samples", "art"));
Directory.CreateDirectory(outDir);

Save("smiling-sun.png", Upscale(SmilingSun(), 8));
Save("little-sailboat.png", Upscale(Sailboat(), 6));
Save("mushroom-cottage.png", MushroomCottage());
Save("hot-air-balloons.png", Balloons());
Save("mountain-lake.png", MountainLake());

void Save(string name, RgbaImage img)
{
    var path = Path.Combine(outDir, name);
    File.WriteAllBytes(path, PngEncoder.Encode(img, allowIndexed: false));
    Console.WriteLine($"{path} {img.Width}x{img.Height}");
}

static (byte R, byte G, byte B) Hex(string h) => (Convert.ToByte(h[1..3], 16), Convert.ToByte(h[3..5], 16), Convert.ToByte(h[5..7], 16));

static void Put(RgbaImage img, int x, int y, (byte R, byte G, byte B) c)
{
    if (x >= 0 && y >= 0 && x < img.Width && y < img.Height)
    {
        img.SetPixel(x, y, c.R, c.G, c.B, 255);
    }
}

static void Disc(RgbaImage img, double cx, double cy, double r, (byte, byte, byte) c)
{
    for (var y = 0; y < img.Height; y++)
    {
        for (var x = 0; x < img.Width; x++)
        {
            var dx = x + 0.5 - cx;
            var dy = y + 0.5 - cy;
            if (dx * dx + dy * dy <= r * r)
            {
                Put(img, x, y, c);
            }
        }
    }
}

static void Rect(RgbaImage img, int x0, int y0, int w, int h, (byte, byte, byte) c)
{
    for (var y = y0; y < y0 + h; y++)
    {
        for (var x = x0; x < x0 + w; x++)
        {
            Put(img, x, y, c);
        }
    }
}

static RgbaImage Upscale(RgbaImage src, int k)
{
    var dst = RgbaImage.Create(src.Width * k, src.Height * k);
    for (var y = 0; y < dst.Height; y++)
    {
        for (var x = 0; x < dst.Width; x++)
        {
            var p = src.GetPixel(x / k, y / k);
            dst.SetPixel(x, y, (byte)(p >> 24), (byte)(p >> 16), (byte)(p >> 8), (byte)p);
        }
    }

    return dst;
}

// 16x16, 6 colours, transparent corners (beginner).
static RgbaImage SmilingSun()
{
    var img = RgbaImage.Create(16, 16);
    var ray = Hex("#F28C28");
    var sun = Hex("#FFD23F");
    var cheek = Hex("#FF9AA2");
    var ink = Hex("#5A3A1A");
    var sky = Hex("#8FD3FF");
    Disc(img, 8, 8, 7.6, sky);
    for (var i = 0; i < 8; i++)
    {
        var a = i * Math.PI / 4;
        for (var r = 5.5; r < 7.5; r += 0.25)
        {
            Put(img, (int)(8 + Math.Cos(a) * r), (int)(8 + Math.Sin(a) * r), ray);
        }
    }

    Disc(img, 8, 8, 4.6, sun);
    Put(img, 6, 7, ink);
    Put(img, 9, 7, ink);
    Put(img, 5, 9, cheek);
    Put(img, 10, 9, cheek);
    Put(img, 6, 10, ink);
    Put(img, 7, 11, ink);
    Put(img, 8, 11, ink);
    Put(img, 9, 10, ink);
    return img;
}

// 32x32, 9 colours (easy).
static RgbaImage Sailboat()
{
    var img = RgbaImage.Create(32, 32);
    Rect(img, 0, 0, 32, 20, Hex("#BDE6FF"));
    Rect(img, 0, 20, 32, 12, Hex("#2E86C1"));
    for (var x = 0; x < 32; x += 4)
    {
        Rect(img, x + (x / 4 % 2), 24 + (x / 4 % 3), 2, 1, Hex("#85C1E9"));
    }

    Disc(img, 25, 6, 3.5, Hex("#FFE066"));
    Rect(img, 4, 4, 5, 1, Hex("#FFFFFF"));
    Rect(img, 3, 5, 8, 1, Hex("#FFFFFF"));
    Rect(img, 15, 4, 1, 15, Hex("#6E4B2A"));
    for (var y = 5; y < 17; y++)
    {
        var w = (y - 4) * 9 / 12;
        Rect(img, 16, y, w, 1, Hex("#FDFEFE"));
        Rect(img, 14 - w * 2 / 3, y, w * 2 / 3, 1, Hex("#E74C3C"));
    }

    for (var y = 18; y < 22; y++)
    {
        var inset = y - 18;
        Rect(img, 7 + inset, y, 18 - inset * 2, 1, Hex("#8E5A2B"));
    }

    Rect(img, 7, 18, 18, 1, Hex("#F4D03F"));
    return img;
}

// 256x256 smooth illustration -> photo mode, medium preset (64x64, 18 colours).
static RgbaImage MushroomCottage()
{
    var img = RgbaImage.Create(256, 256);
    for (var y = 0; y < 256; y++)
    {
        for (var x = 0; x < 256; x++)
        {
            var t = y / 255.0;
            var sky = Lerp(Hex("#7FB3E6"), Hex("#E8F6FF"), t);
            var hill = 170 + 18 * Math.Sin(x / 40.0);
            var c = y > hill ? Lerp(Hex("#5DAE4B"), Hex("#2F6B2A"), (y - hill) / 90.0) : sky;
            Put(img, x, y, c);
        }
    }

    Rect(img, 98, 150, 60, 70, Hex("#F3E5C8"));
    Rect(img, 118, 182, 20, 38, Hex("#8B5A2B"));
    Disc(img, 107, 168, 7, Hex("#9AD0EC"));
    Disc(img, 149, 168, 7, Hex("#9AD0EC"));
    for (var y = 80; y < 158; y++)
    {
        for (var x = 50; x < 206; x++)
        {
            var dx = (x - 128) / 78.0;
            var dy = (y - 158) / 78.0;
            if (dx * dx + dy * dy <= 1)
            {
                var shade = 1 - (y - 80) / 160.0;
                Put(img, x, y, Lerp(Hex("#B0302A"), Hex("#E2473F"), shade));
            }
        }
    }

    Disc(img, 100, 120, 10, Hex("#FFF8F0"));
    Disc(img, 150, 108, 13, Hex("#FFF8F0"));
    Disc(img, 176, 140, 7, Hex("#FFF8F0"));
    Disc(img, 76, 145, 6, Hex("#FFF8F0"));
    return img;
}

// 384x288 smooth scene with soft gradients -> photo mode, hard preset (96x96, 24 colours, centre crop).
static RgbaImage Balloons()
{
    var img = RgbaImage.Create(384, 288);
    for (var y = 0; y < 288; y++)
    {
        for (var x = 0; x < 384; x++)
        {
            Put(img, x, y, Lerp(Hex("#FFB88C"), Hex("#6A82FB"), 1 - (y / 287.0)));
        }
    }

    Balloon(img, 150, 110, 52, Hex("#E63946"), Hex("#F1FAEE"));
    Balloon(img, 250, 150, 38, Hex("#2A9D8F"), Hex("#E9C46A"));
    Balloon(img, 210, 70, 26, Hex("#F4A261"), Hex("#264653"));
    for (var x = 0; x < 384; x++)
    {
        var top = 250 + (int)(12 * Math.Sin(x / 30.0));
        for (var y = top; y < 288; y++)
        {
            Put(img, x, y, Hex("#3D5A40"));
        }
    }

    return img;
}

static void Balloon(RgbaImage img, int cx, int cy, int r, (byte, byte, byte) a, (byte, byte, byte) b)
{
    for (var y = cy - r; y <= cy + r; y++)
    {
        for (var x = cx - r; x <= cx + r; x++)
        {
            var dx = (x - cx) / (double)r;
            var dy = (y - cy) / (double)r;
            if (dx * dx + dy * dy <= 1)
            {
                var stripe = (int)Math.Floor((dx + 1) * 3) % 2 == 0 ? a : b;
                var light = 0.75 + 0.25 * (1 - Math.Sqrt((dx + 0.3) * (dx + 0.3) + (dy + 0.3) * (dy + 0.3)));
                Put(img, x, y, Scale(stripe, light));
            }
        }
    }

    for (var i = 0; i < r / 2; i++)
    {
        Put(img, cx - r / 3 + i / 4, cy + r + i, Hex("#5B3A29"));
        Put(img, cx + r / 3 - i / 4, cy + r + i, Hex("#5B3A29"));
    }

    Rect(img, cx - r / 4, cy + r + r / 2, r / 2, r / 4, Hex("#8D5524"));
}

// 640x480 smooth landscape -> photo mode with ordered dither, expert preset (160x160, 32 colours).
static RgbaImage MountainLake()
{
    var img = RgbaImage.Create(640, 480);
    for (var y = 0; y < 480; y++)
    {
        for (var x = 0; x < 640; x++)
        {
            var sky = Lerp(Hex("#FF7E5F"), Hex("#2B1B5A"), 1 - y / 300.0);
            var m1 = 190 + 70 * Math.Abs(Math.Sin(x / 110.0)) + 15 * Math.Sin(x / 23.0);
            var m2 = 240 + 40 * Math.Abs(Math.Cos(x / 70.0));
            (byte, byte, byte) c = sky;
            if (y > m1)
            {
                c = Lerp(Hex("#5E4B8B"), Hex("#2D2350"), (y - m1) / 120.0);
            }

            if (y > m2)
            {
                c = Lerp(Hex("#3B6E4F"), Hex("#1E3D2B"), (y - m2) / 80.0);
            }

            if (y > 320)
            {
                var my = 640 - y;
                var refl = my < 300 ? Lerp(Hex("#FF7E5F"), Hex("#2B1B5A"), 1 - my / 300.0) : Hex("#2B1B5A");
                c = Scale(Lerp(refl, Hex("#1B4F72"), 0.45 + 0.1 * Math.Sin(y / 3.0)), 0.9);
            }

            Put(img, x, y, c);
        }
    }

    Disc(img, 420, 230, 34, Hex("#FFD59E"));
    return img;
}

static (byte R, byte G, byte B) Lerp((byte R, byte G, byte B) a, (byte R, byte G, byte B) b, double t)
{
    t = Math.Clamp(t, 0, 1);
    return ((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}

static (byte R, byte G, byte B) Scale((byte R, byte G, byte B) c, double k) =>
    ((byte)Math.Clamp(c.R * k, 0, 255), (byte)Math.Clamp(c.G * k, 0, 255), (byte)Math.Clamp(c.B * k, 0, 255));
