using Arx.Core.Library;

namespace Arx.Core.Editing;

/// <summary>La même action, vue par quelqu'un d'autre.</summary>
public sealed record EditAngle
{
    public required string Path { get; init; }
    public required MediaInfo Media { get; init; }

    /// <summary>Instant dans ce fichier moins instant dans le clip principal, pour la même action.</summary>
    public required double Offset { get; init; }
    public IReadOnlyList<EditMask> Masks { get; init; } = [];
}

public enum ViewLayout { Single, Split, Inset }

/// <param name="Main">Caméra montrée, ou caméra du fond en incrustation. 0 : le clip lui-même, 1 : le premier ami.</param>
public sealed record EditView(ViewLayout Layout = ViewLayout.Single, int Main = 0);

/// <summary>Une caméra à sa place dans l'image de sortie.</summary>
public readonly record struct ViewCell(int Camera, int X, int Y, int Width, int Height);

public static class ViewCells
{
    /// <summary>Part de l'image d'origine visible dans une case : entière avec des bandes, ou remplie et rognée au centre.</summary>
    private static (double X, double Y, double Width, double Height) Window(double source, double cell, bool fill)
    {
        bool wide = source > cell;
        double ratio = wide ? cell / source : source / cell;
        if (fill) return wide ? ((1 - ratio) / 2, 0, ratio, 1) : (0, (1 - ratio) / 2, 1, ratio);
        return wide ? (0, (1 - 1 / ratio) / 2, 1, 1 / ratio) : ((1 - 1 / ratio) / 2, 0, 1 / ratio, 1);
    }

    /// <summary>Où tombe, dans l'image de sortie, une zone de l'image d'origine. Vide si elle est rognée.</summary>
    public static Shield.Box Place(Shield.Box box, MediaInfo media, ViewCell cell, int width, int height)
    {
        bool whole = cell.Width == width && cell.Height == height;
        var (x, y, w, h) = Window((double)media.Width / media.Height, (double)cell.Width / cell.Height, !whole);
        var inside = new Shield.Box((box.X - x) / w, (box.Y - y) / h, box.Width / w, box.Height / h).Intersect(new Shield.Box(0, 0, 1, 1));
        return new Shield.Box((cell.X + inside.X * cell.Width) / width, (cell.Y + inside.Y * cell.Height) / height, inside.Width * cell.Width / width, inside.Height * cell.Height / height);
    }

    /// <summary>L'inverse : une zone tracée sur l'image de sortie, ramenée dans l'image d'origine.</summary>
    public static Shield.Box Unplace(Shield.Box box, MediaInfo media, ViewCell cell, int width, int height)
    {
        bool whole = cell.Width == width && cell.Height == height;
        var (x, y, w, h) = Window((double)media.Width / media.Height, (double)cell.Width / cell.Height, !whole);
        double left = (box.X * width - cell.X) / cell.Width, top = (box.Y * height - cell.Y) / cell.Height;
        return new Shield.Box(x + left * w, y + top * h, box.Width * width / cell.Width * w, box.Height * height / cell.Height * h).Intersect(new Shield.Box(0, 0, 1, 1));
    }

    private const int Gap = 4;

    /// <summary>Découpe l'image entre les caméras. Chaque case garde le centre de sa vue, sans déformer.</summary>
    public static IReadOnlyList<ViewCell> Of(EditView view, IReadOnlyList<int> cameras, int width, int height)
    {
        int main = cameras.Contains(view.Main) ? view.Main : 0;
        if (view.Layout == ViewLayout.Single || cameras.Count == 1) return [new ViewCell(main, 0, 0, width, height)];
        int Even(double value) => (int)Math.Round(value / 2) * 2;
        ViewCell Cell(int camera, double left, double top, double right, double bottom)
        {
            // Un filet noir sépare les vues, sans border l'image.
            int gap = Math.Max(2, Even(Gap * Math.Min(width, height) / 1080.0));
            int x = left <= 0 ? 0 : Even(left * width) + gap / 2, y = top <= 0 ? 0 : Even(top * height) + gap / 2;
            int x2 = right >= 1 ? width : Even(right * width) - gap / 2, y2 = bottom >= 1 ? height : Even(bottom * height) - gap / 2;
            return new ViewCell(camera, x & ~1, y & ~1, (x2 - x) & ~1, (y2 - y) & ~1);
        }
        int count = cameras.Count;
        if (view.Layout == ViewLayout.Inset)
        {
            var cells = new List<ViewCell> { new(main, 0, 0, width, height) };
            double share = width >= height ? 0.28 : 0.42;
            int w = Even(width * share), h = Even(w * 9 / 16.0), edge = Even(Math.Min(width, height) * 0.03), y = height - edge - h;
            foreach (int camera in cameras.Where(c => c != main))
            {
                cells.Add(new ViewCell(camera, width - edge - w, y, w, h));
                y -= h + edge / 2 & ~1;
            }
            return cells;
        }
        if (width <= height) return [.. cameras.Select((c, i) => Cell(c, 0, (double)i / count, 1, (i + 1.0) / count))];
        return count switch
        {
            2 => [Cell(cameras[0], 0, 0, 0.5, 1), Cell(cameras[1], 0.5, 0, 1, 1)],
            3 => [Cell(cameras[0], 0, 0, 0.5, 1), Cell(cameras[1], 0.5, 0, 1, 0.5), Cell(cameras[2], 0.5, 0.5, 1, 1)],
            _ => [.. cameras.Take(4).Select((c, i) => Cell(c, i % 2 * 0.5, i / 2 * 0.5, i % 2 * 0.5 + 0.5, i / 2 * 0.5 + 0.5))],
        };
    }
}
