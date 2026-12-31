using Arx.Core.Util;
using TerraFX.Interop.Gdiplus;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Gdiplus.Gdiplus;

namespace Arx.Windows.Shell;

/// <summary>Les couleurs d'ARX REWIND, en ARGB.</summary>
public static class Palette
{
    public const uint Black = 0xFF000000;
    public const uint OffWhite = 0xFFF2EFEA;
    public const uint Muted = 0xFF8C8880;
    public const uint Orange = 0xFFFF5A1F;
    public const uint Hairline = 0x26F2EFEA;

    public static uint WithOpacity(uint color, double opacity) =>
        (uint)Math.Round((color >> 24) * Math.Clamp(opacity, 0, 1)) << 24 | (color & 0xFFFFFF);
}

/// <summary>Dessin avec GDI+, déjà présent dans Windows : rien à livrer, peu de mémoire.</summary>
internal sealed unsafe class Painter : IDisposable
{
    private static nuint s_token;
    private static readonly Lock Gate = new();
    private readonly GpGraphics* _graphics;

    public Painter(HDC dc)
    {
        Start();
        GpGraphics* graphics;
        Check(GdipCreateFromHDC(dc, &graphics));
        _graphics = graphics;
        Configure();
    }

    public Painter(GpBitmap* bitmap)
    {
        GpGraphics* graphics;
        Check(GdipGetImageGraphicsContext((GpImage*)bitmap, &graphics));
        _graphics = graphics;
        Configure();
    }

    public static void Start()
    {
        lock (Gate)
        {
            if (s_token != 0) return;
            nuint token;
            var input = new GdiplusStartupInput { GdiplusVersion = 1 };
            Check(GdiplusStartup(&token, &input, null));
            s_token = token;
        }
    }

    private static void Check(GpStatus status)
    {
        if (status != GpStatus.Ok) throw new InvalidOperationException($"GDI+ : {status}");
    }

    private void Configure()
    {
        GdipSetSmoothingMode(_graphics, SmoothingMode.SmoothingModeAntiAlias8x8);
        GdipSetPixelOffsetMode(_graphics, PixelOffsetMode.PixelOffsetModeHalf);
        GdipSetTextRenderingHint(_graphics, TextRenderingHint.TextRenderingHintAntiAlias);
    }

    public void Clear(uint color) => GdipGraphicsClear(_graphics, color);

    public void Arc(uint color, float thickness, float centerX, float centerY, float radius, float startDegrees, float sweepDegrees)
    {
        GpPen* pen;
        if (GdipCreatePen1(color, thickness, GpUnit.UnitPixel, &pen) != GpStatus.Ok) return;
        GdipSetPenStartCap(pen, GpLineCap.LineCapRound);
        GdipSetPenEndCap(pen, GpLineCap.LineCapRound);
        GdipDrawArc(_graphics, pen, centerX - radius, centerY - radius, radius * 2, radius * 2, startDegrees, sweepDegrees);
        GdipDeletePen(pen);
    }

    public void Dot(uint color, float centerX, float centerY, float radius)
    {
        GpSolidFill* brush;
        if (GdipCreateSolidFill(color, &brush) != GpStatus.Ok) return;
        GdipFillEllipse(_graphics, (GpBrush*)brush, centerX - radius, centerY - radius, radius * 2, radius * 2);
        GdipDeleteBrush((GpBrush*)brush);
    }

    public void RoundedBox(uint fill, uint border, float x, float y, float width, float height, float radius)
    {
        GpPath* path;
        if (GdipCreatePath(GpFillMode.FillModeAlternate, &path) != GpStatus.Ok) return;
        float d = radius * 2;
        GdipAddPathArc(path, x, y, d, d, 180, 90);
        GdipAddPathArc(path, x + width - d, y, d, d, 270, 90);
        GdipAddPathArc(path, x + width - d, y + height - d, d, d, 0, 90);
        GdipAddPathArc(path, x, y + height - d, d, d, 90, 90);
        GdipClosePathFigure(path);

        GpSolidFill* brush;
        if (GdipCreateSolidFill(fill, &brush) == GpStatus.Ok)
        {
            GdipFillPath(_graphics, (GpBrush*)brush, path);
            GdipDeleteBrush((GpBrush*)brush);
        }
        GpPen* pen;
        if (GdipCreatePen1(border, 1, GpUnit.UnitPixel, &pen) == GpStatus.Ok)
        {
            GdipDrawPath(_graphics, pen, path);
            GdipDeletePen(pen);
        }
        GdipDeletePath(path);
    }

    public void Text(string text, TextFont font, uint color, float x, float y)
    {
        GpSolidFill* brush;
        if (GdipCreateSolidFill(color, &brush) != GpStatus.Ok) return;
        var area = new GpRectF { X = x, Y = y, Width = 4000, Height = 400 };
        fixed (char* characters = text)
            GdipDrawString(_graphics, characters, text.Length, font.Font, &area, font.Format, (GpBrush*)brush);
        GdipDeleteBrush((GpBrush*)brush);
    }

    public (float Width, float Height) Measure(string text, TextFont font)
    {
        var area = new GpRectF { Width = 4000, Height = 400 };
        GpRectF bounds;
        fixed (char* characters = text)
            GdipMeasureString(_graphics, characters, text.Length, font.Font, &area, font.Format, &bounds, null, null);
        return (bounds.Width, bounds.Height);
    }

    /// <summary>Dessine une icône carrée.</summary>
    public static HICON DrawIcon(int size, Action<Painter, int> draw)
    {
        const int premultiplied = 0xE200B; // PixelFormat32bppPARGB
        Start();
        GpBitmap* bitmap;
        Check(GdipCreateBitmapFromScan0(size, size, 0, premultiplied, null, &bitmap));
        try
        {
            using (var painter = new Painter(bitmap))
            {
                painter.Clear(0);
                draw(painter, size);
            }
            HICON icon;
            Check(GdipCreateHICONFromBitmap(bitmap, &icon));
            return icon;
        }
        finally
        {
            GdipDisposeImage((GpImage*)bitmap);
        }
    }

    public void Dispose() => GdipDeleteGraphics(_graphics);

    internal sealed class TextFont : IDisposable
    {
        private static readonly string[] Families = ["Segoe UI Variable Text", "Segoe UI", "Arial"];

        public TextFont(float pixels, bool semibold)
        {
            Start();
            GpFontFamily* family = null;
            string[] names = semibold ? ["Segoe UI Variable Text Semibold", "Segoe UI Semibold", .. Families] : Families;
            foreach (string name in names)
            {
                fixed (char* text = name)
                    if (GdipCreateFontFamilyFromName(text, null, &family) == GpStatus.Ok) break;
                family = null;
            }
            if (family == null) throw new InvalidOperationException("Aucune police utilisable.");
            GpFont* font;
            var status = GdipCreateFont(family, pixels, 0, GpUnit.UnitPixel, &font);
            GdipDeleteFontFamily(family);
            Check(status);
            Font = font;

            GpStringFormat* shared, format;
            Check(GdipStringFormatGetGenericTypographic(&shared));
            Check(GdipCloneStringFormat(shared, &format));
            Format = format;
        }

        public GpFont* Font { get; private set; }
        public GpStringFormat* Format { get; private set; }

        public void Dispose()
        {
            GdipDeleteFont(Font);
            GdipDeleteStringFormat(Format);
            Font = null;
            Format = null;
        }
    }
}
