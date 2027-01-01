using Arx.Core.Shield;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Arx.Studio;

/// <summary>Une zone proposée ou tracée à la main. <see cref="Blur"/> est nul tant que personne n'a tranché.</summary>
internal sealed class ZoneChoice(string path, ShieldZone zone)
{
    public string Path { get; } = path;
    public ShieldZone Zone { get; } = zone;
    public bool? Blur { get; set; }
}

/// <param name="Box">Place dans l'image de sortie, en fractions.</param>
internal readonly record struct ShownZone(ZoneChoice Choice, Box Box);

/// <summary>Par-dessus l'aperçu : le contour des zones à l'instant affiché, et le tracé d'une zone à la souris.</summary>
internal sealed class ShieldView : Control
{
    private IReadOnlyList<ShownZone> _zones = [];
    private double _aspect = 16.0 / 9;
    private Point? _from;
    private Point _to;
    private bool _drawing;

    public ShieldView() => IsHitTestVisible = false;

    /// <summary>Zone tracée à la main, en fractions de l'image.</summary>
    public event Action<Box>? Drawn;

    public void Show(IReadOnlyList<ShownZone> zones, double aspect)
    {
        _zones = zones;
        _aspect = aspect;
        InvalidateVisual();
    }

    public void StartDrawing()
    {
        _drawing = IsHitTestVisible = true;
        Cursor = new Cursor(StandardCursorType.Cross);
        InvalidateVisual();
    }

    public void StopDrawing()
    {
        _drawing = IsHitTestVisible = false;
        _from = null;
        InvalidateVisual();
    }

    /// <summary>Place réelle de l'image : elle garde ses proportions dans le cadre.</summary>
    private Rect Picture
    {
        get
        {
            double width = Math.Min(Bounds.Width, Bounds.Height * _aspect), height = width / _aspect;
            return new Rect((Bounds.Width - width) / 2, (Bounds.Height - height) / 2, width, height);
        }
    }

    public override void Render(DrawingContext context)
    {
        var picture = Picture;
        // Un fond invisible, pour recevoir la souris partout pendant le tracé.
        if (_drawing) context.FillRectangle(new SolidColorBrush(Colors.Black, 0.35), new Rect(Bounds.Size));
        foreach (var (choice, box) in _zones)
        {
            if (choice.Blur == false || box.Area <= 0) continue;
            var area = new Rect(picture.X + box.X * picture.Width, picture.Y + box.Y * picture.Height, box.Width * picture.Width, box.Height * picture.Height);
            var pen = choice.Blur is null ? new Pen(Look.Accent, 2) : new Pen(Look.Tint(0.5), 1);
            context.DrawRectangle(null, pen, new RoundedRect(area.Inflate(2), 4));
        }
        if (_from is { } from) context.DrawRectangle(Look.Tint(0.15), new Pen(Look.Accent, 2), new RoundedRect(new Rect(from, _to).Normalize(), 4));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!_drawing) return;
        _from = _to = e.GetPosition(this);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_from is null) return;
        _to = e.GetPosition(this);
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_from is not { } from) return;
        var picture = Picture;
        var area = new Rect(from, e.GetPosition(this)).Normalize().Intersect(picture);
        e.Pointer.Capture(null);
        StopDrawing();
        if (area.Width < 6 || area.Height < 6) return;
        Drawn?.Invoke(new Box((area.X - picture.X) / picture.Width, (area.Y - picture.Y) / picture.Height, area.Width / picture.Width, area.Height / picture.Height));
    }
}
