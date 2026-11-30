using SkiaSharp;

// The Lucide "languages" icon (24×24, stroke 2, round caps and joins), as TKCode.Arc.Icons.Lucide registers it.
const string Glyph = "M5 8l6 6 M4 14l6-6 2-3 M2 5h12 M7 2h1 M22 22l-5-10-5 10 M14 18h6";

var root = args.Length > 0 ? args[0] : Directory.GetCurrentDirectory();
var desktopAssets = Path.Combine(root, "src", "TKTranslate.Desktop", "Assets");
var androidRes = Path.Combine(root, "src", "TKTranslate.Android", "Resources");
Directory.CreateDirectory(desktopAssets);

// 1024 master (macOS makes its .icns from it; Linux uses it as the launcher icon).
File.WriteAllBytes(Path.Combine(desktopAssets, "tktranslate.png"), Render(1024, inset: 100f / 1024));

// Windows .ico: PNG-compressed entries (Vista and later), drawn per size with a smaller margin.
int[] icoSizes = [16, 24, 32, 48, 64, 128, 256];
File.WriteAllBytes(Path.Combine(desktopAssets, "tktranslate.ico"), Ico(icoSizes.Select(s => (s, Render(s, inset: 0.04f))).ToList()));

// Android launcher icons (legacy mipmaps; a full-bleed rounded square).
(string Folder, int Size)[] mipmaps = [("mipmap-mdpi", 48), ("mipmap-hdpi", 72), ("mipmap-xhdpi", 96), ("mipmap-xxhdpi", 144), ("mipmap-xxxhdpi", 192)];
foreach (var (folder, size) in mipmaps)
{
    var dir = Path.Combine(androidRes, folder);
    Directory.CreateDirectory(dir);
    File.WriteAllBytes(Path.Combine(dir, "tktranslate.png"), Render(size, inset: 0.04f));
}

Console.WriteLine($"icons written to {desktopAssets} and {androidRes}");

static byte[] Render(int size, float inset)
{
    using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
    var canvas = surface.Canvas;
    canvas.Clear(SKColors.Transparent);

    var margin = size * inset;
    var rect = new SKRect(margin, margin, size - margin, size - margin);
    var radius = rect.Width * 0.225f;

    // Soft drop shadow on the larger sizes only.
    if (size >= 128)
    {
        using var shadow = new SKPaint
        {
            IsAntialias = true,
            Color = new SKColor(15, 23, 42, 70),
            ImageFilter = SKImageFilter.CreateBlur(size * 0.018f, size * 0.018f),
        };
        canvas.DrawRoundRect(new SKRect(rect.Left, rect.Top + size * 0.012f, rect.Right, rect.Bottom + size * 0.012f), radius, radius, shadow);
    }

    using (var fill = new SKPaint
    {
        IsAntialias = true,
        Shader = SKShader.CreateLinearGradient(
            new SKPoint(rect.Left, rect.Top), new SKPoint(rect.Right, rect.Bottom),
            [new SKColor(0x4F, 0x8C, 0xFF), new SKColor(0x1E, 0x4F, 0xD8)], SKShaderTileMode.Clamp),
    })
    {
        canvas.DrawRoundRect(rect, radius, radius, fill);
    }

    // A faint top highlight gives the tile some depth.
    using (var gloss = new SKPaint
    {
        IsAntialias = true,
        Shader = SKShader.CreateLinearGradient(
            new SKPoint(0, rect.Top), new SKPoint(0, rect.MidY),
            [new SKColor(255, 255, 255, 46), new SKColor(255, 255, 255, 0)], SKShaderTileMode.Clamp),
    })
    {
        canvas.DrawRoundRect(rect, radius, radius, gloss);
    }

    // The glyph: 24-unit box scaled to ~58% of the tile, centred.
    using var path = SKPath.ParseSvgPathData(Glyph);
    var glyphSize = rect.Width * 0.58f;
    var scale = glyphSize / 24f;
    canvas.Save();
    canvas.Translate(rect.MidX - glyphSize / 2, rect.MidY - glyphSize / 2);
    canvas.Scale(scale);
    using var stroke = new SKPaint
    {
        IsAntialias = true,
        IsStroke = true,
        StrokeWidth = size <= 24 ? 2.6f : 2.1f,
        StrokeCap = SKStrokeCap.Round,
        StrokeJoin = SKStrokeJoin.Round,
        Color = SKColors.White,
    };
    canvas.DrawPath(path, stroke);
    canvas.Restore();

    using var image = surface.Snapshot();
    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
    return data.ToArray();
}

static byte[] Ico(IReadOnlyList<(int Size, byte[] Png)> images)
{
    using var stream = new MemoryStream();
    using var w = new BinaryWriter(stream);
    w.Write((ushort)0);            // reserved
    w.Write((ushort)1);            // icon
    w.Write((ushort)images.Count);
    var offset = 6 + 16 * images.Count;
    foreach (var (size, png) in images)
    {
        w.Write((byte)(size >= 256 ? 0 : size));
        w.Write((byte)(size >= 256 ? 0 : size));
        w.Write((byte)0);          // palette
        w.Write((byte)0);          // reserved
        w.Write((ushort)1);        // planes
        w.Write((ushort)32);       // bits per pixel
        w.Write(png.Length);
        w.Write(offset);
        offset += png.Length;
    }
    foreach (var (_, png) in images)
    {
        w.Write(png);
    }
    return stream.ToArray();
}
