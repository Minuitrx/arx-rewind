namespace Arx.Windows.Shell;

/// <summary>Dessin du message, séparé de la fenêtre pour être vérifiable en image.</summary>
internal static class OverlayLook
{
    public const float FontSize = 14;
    private const float Height = 44, Mark = 22, Pad = 14, Gap = 10, Corner = 10;

    public static (int Width, int Height) Size(Painter painter, string text, Painter.TextFont font, float scale) =>
        ((int)Math.Ceiling(painter.Measure(text, font).Width + (Pad * 2 + Mark + Gap + 4) * scale), (int)Math.Ceiling(Height * scale));

    /// <param name="seconds">Temps écoulé depuis l'arrivée de ce message.</param>
    public static void Draw(Painter painter, string text, Painter.TextFont font, OverlayTone tone, double seconds, int width, int height, float scale)
    {
        painter.Clear(0);
        painter.RoundedBox(Palette.Black, Palette.Hairline, 0.5f, 0.5f, width - 1, height - 1, Corner * scale);
        DrawMark(painter, tone, seconds, height, scale);
        float textHeight = painter.Measure(text, font).Height;
        painter.Text(text, font, Palette.OffWhite, (Pad + Mark + Gap) * scale, (height - textHeight) / 2);
    }

    private static void DrawMark(Painter painter, OverlayTone tone, double seconds, int height, float scale)
    {
        float cx = (Pad + Mark / 2) * scale, cy = height / 2f, radius = Mark * 0.4f * scale, line = 1.6f * scale, dot = 3 * scale;
        switch (tone)
        {
            case OverlayTone.Progress:
                OrbitMark.Draw(painter, cx, cy, radius, line, dot, Palette.OffWhite, Palette.Orange, turn: seconds / 0.9);
                break;
            case OverlayTone.Success:
                double closing = Ease(seconds / 0.35);
                OrbitMark.Draw(painter, cx, cy, radius, line, dot, Palette.OffWhite, Palette.Orange, turn: closing, closed: closing);
                break;
            case OverlayTone.Problem:
                painter.Arc(Palette.Orange, line, cx, cy, radius, 20, 120);
                painter.Arc(Palette.Orange, line, cx, cy, radius, 200, 120);
                break;
            default:
                OrbitMark.Draw(painter, cx, cy, radius, line, dot, Palette.OffWhite, Palette.Orange);
                break;
        }
    }

    public static double Ease(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return 1 - Math.Pow(1 - t, 3);
    }
}
