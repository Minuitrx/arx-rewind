using System.Globalization;
using Arx.Core.Editing;
using Arx.Core.Frames;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Arx.Studio;

/// <summary>
/// Le clip entier, ses deux poignées de coupe et la tête de lecture. La fine ligne du haut est l'orbite :
/// le point orange y court pendant la lecture, et se rembobine à la main.
/// </summary>
internal sealed class Timeline : Control
{
    private enum Grip { None, Start, End, Head }
    private const double Pad = 14, Orbit = 10, StripTop = 24, StripHeight = 58, WaveHeight = 34, GraphHeight = 40, GraphTop = StripTop + StripHeight + WaveHeight + 26;
    private EditPart? _part;
    private Preview? _strip;
    private float[] _wave = [];
    private double[] _marks = [];
    private FrameTrack? _frames;
    private double _head;
    private double? _pointed;
    private Grip _grip;

    public Timeline()
    {
        Height = StripTop + StripHeight + WaveHeight + 6;
        Focusable = true;
        ClipToBounds = true;
    }

    /// <summary>Position voulue, en secondes dans le fichier source.</summary>
    public event Action<double>? Seek;
    public event Action<double, double>? Trimmed;

    public void Show(EditPart part)
    {
        _part = part;
        InvalidateVisual();
    }

    public void SetStrip(Preview? strip)
    {
        _strip?.Image.Dispose();
        _strip = strip;
        InvalidateVisual();
    }

    public void SetWave(float[] wave)
    {
        _wave = wave;
        InvalidateVisual();
    }

    /// <summary>Repères posés en jeu, en secondes dans le fichier source.</summary>
    public void SetMarks(double[] marks)
    {
        _marks = marks;
        InvalidateVisual();
    }

    /// <summary>Temps de chaque image, mesuré en jeu. Nul : pas de graphe, et pas de place perdue.</summary>
    public void SetFrames(FrameTrack? frames)
    {
        _frames = frames;
        Height = frames is null ? StripTop + StripHeight + WaveHeight + 6 : GraphTop + GraphHeight + 6;
        InvalidateVisual();
    }

    public string FramesTitle { get; set; } = "";
    public Func<double, string> Milliseconds { get; set; } = ms => $"{ms:0} ms";

    public void SetHead(double seconds)
    {
        _head = seconds;
        InvalidateVisual();
    }

    private double X(double seconds) => Pad + seconds / _part!.Media.Seconds * (Bounds.Width - 2 * Pad);
    private double Time(double x) => Math.Clamp((x - Pad) / Math.Max(1, Bounds.Width - 2 * Pad), 0, 1) * _part!.Media.Seconds;

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (_part is null) return;
        double left = X(0), right = X(_part.Media.Seconds), start = X(_part.In), end = X(_part.Out), head = X(_head);
        var area = new Rect(left, StripTop, right - left, StripHeight);

        using (context.PushClip(new RoundedRect(area, 6)))
        {
            context.FillRectangle(Look.Raised, area);
            if (_strip is { } strip)
            {
                double cell = StripHeight * 16 / 9, frame = strip.Image.Size.Width / strip.Frames;
                using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.MediumQuality }))
                    for (double x = left; x < right; x += cell)
                    {
                        int index = Math.Min(strip.Frames - 1, (int)((x + cell / 2 - left) / (right - left) * strip.Frames));
                        context.DrawImage(strip.Image, new Rect(index * frame, 0, frame, strip.Image.Size.Height), new Rect(x, StripTop, cell, StripHeight));
                    }
            }
        }

        double middle = StripTop + StripHeight + 4 + WaveHeight / 2;
        if (_wave.Length > 0)
        {
            var quiet = new Pen(Look.Tint(0.28), 1.5, lineCap: PenLineCap.Round);
            var loud = new Pen(Look.Ink, 1.5, lineCap: PenLineCap.Round);
            for (double x = left; x < right; x += 3)
            {
                float peak = _wave[Math.Min(_wave.Length - 1, (int)((x - left) / (right - left) * _wave.Length))];
                double half = Math.Max(0.5, Math.Sqrt(peak) * WaveHeight / 2);
                context.DrawLine(x >= start && x <= end ? loud : quiet, new Point(x, middle - half), new Point(x, middle + half));
            }
        }

        if (_frames is not null) Graph(context, left, right, start, end);

        var veil = new SolidColorBrush(Colors.Black, 0.68);
        context.FillRectangle(veil, new Rect(left - 1, StripTop, Math.Max(0, start - left + 1), StripHeight));
        context.FillRectangle(veil, new Rect(end, StripTop, Math.Max(0, right - end + 1), StripHeight));
        context.DrawRectangle(null, new Pen(Look.Ink, 1.5), new RoundedRect(new Rect(start, StripTop + 0.75, Math.Max(1, end - start), StripHeight - 1.5), 4));
        Handle(context, start, -1);
        Handle(context, end, 1);

        context.DrawLine(new Pen(Look.Tint(0.22), 1), new Point(left, Orbit), new Point(right, Orbit));
        foreach (double mark in _marks)
        {
            double x = X(Math.Min(mark, _part.Media.Seconds));
            context.DrawLine(new Pen(Look.Ink, 2, lineCap: PenLineCap.Round), new Point(x, Orbit - 5), new Point(x, Orbit + 5));
        }
        if (head > start) context.DrawLine(new Pen(Look.Accent, 1.5), new Point(Math.Clamp(start, left, right), Orbit), new Point(head, Orbit));
        context.DrawLine(new Pen(Look.Accent, 1.5), new Point(head, Orbit), new Point(head, _frames is null ? StripTop + StripHeight + WaveHeight + 4 : GraphTop + GraphHeight));
        context.DrawEllipse(Look.Accent, new Pen(Look.Void, 3), new Point(head, Orbit), 7, 7);
    }

    /// <summary>
    /// Temps de chaque image : plus c'est haut, plus c'est lent. Chaque colonne montre la pire image qu'elle
    /// contient, et les freezes sont en orange.
    /// </summary>
    private void Graph(DrawingContext context, double left, double right, double start, double end)
    {
        var frames = _frames!;
        double top = GraphTop, bottom = GraphTop + GraphHeight, cap = Math.Max(1000 / 30.0, frames.Median * 4), length = _part!.Media.Seconds;
        double Y(double ms) => bottom - Math.Min(1, ms / cap) * GraphHeight;
        void Write(string text, double x, double y, IBrush brush, bool fromRight = false)
        {
            var words = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default), 11, brush);
            context.DrawText(words, new Point(fromRight ? x - words.Width : x, y));
        }

        context.DrawLine(new Pen(Look.Line, 1), new Point(left, bottom), new Point(right, bottom));
        const double sixty = 1000 / 60.0;
        context.DrawLine(new Pen(Look.Line, 1), new Point(left, Y(sixty)), new Point(right, Y(sixty)));

        const int step = 2;
        int count = Math.Max(1, (int)((right - left) / step));
        float[] columns = frames.Columns(count, length);
        void Curve(IBrush brush, double from, double to)
        {
            if (to <= from) return;
            var shape = new StreamGeometry();
            using (var draw = shape.Open())
            {
                bool open = false;
                for (int i = 0; i < count; i++)
                {
                    if (columns[i] <= 0)
                    {
                        if (open) draw.EndFigure(false);
                        open = false;
                        continue;
                    }
                    var point = new Point(left + (i + 0.5) * step, Y(columns[i]));
                    if (open) draw.LineTo(point);
                    else draw.BeginFigure(point, false);
                    open = true;
                }
                if (open) draw.EndFigure(false);
            }
            using (context.PushClip(new Rect(from, top - 2, to - from, GraphHeight + 4)))
                context.DrawGeometry(null, new Pen(brush, 1.5, lineJoin: PenLineJoin.Round), shape);
        }
        var quiet = Look.Tint(0.28);
        Curve(quiet, left, start);
        Curve(Look.Ink, start, end);
        Curve(quiet, end, right);
        foreach (var freeze in frames.Freezes)
        {
            double x = X(freeze.Start), width = Math.Max(3, X(freeze.Start + freeze.Milliseconds / 1000) - x);
            context.DrawRectangle(Look.Accent, null, new RoundedRect(new Rect(x, Y(freeze.Milliseconds), width, bottom - Y(freeze.Milliseconds)), new CornerRadius(2, 2, 0, 0)));
        }

        // La valeur lue suit la souris, ou la tête de lecture.
        double time = _pointed ?? _head;
        Write(FramesTitle, left + 6, top - 18, Look.Quiet);
        if (frames.At(time) is { } ms) Write($"{Milliseconds(ms)}  ·  {1000 / ms:0} FPS", right, top - 18, Look.Ink, fromRight: true);
        if (_pointed is { } pointed) context.DrawLine(new Pen(Look.Quiet, 1), new Point(X(pointed), top), new Point(X(pointed), bottom));
        var label = new FormattedText("60 FPS", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default), 10, Look.Quiet);
        var place = new Rect(right - label.Width - 4, Y(sixty) - label.Height / 2, label.Width + 4, label.Height);
        context.FillRectangle(Look.Void, place);
        context.DrawText(label, place.Position + new Vector(4, 0));
    }

    private static void Handle(DrawingContext context, double x, int side)
    {
        var box = new Rect(side < 0 ? x - 9 : x, StripTop, 9, StripHeight);
        context.DrawRectangle(Look.Ink, null, new RoundedRect(box, side < 0 ? new CornerRadius(5, 0, 0, 5) : new CornerRadius(0, 5, 5, 0)));
        context.DrawLine(new Pen(Look.Void, 1.5, lineCap: PenLineCap.Round), new Point(box.Center.X, box.Center.Y - 8), new Point(box.Center.X, box.Center.Y + 8));
    }

    private Grip GripAt(Point point)
    {
        if (_part is null) return Grip.None;
        bool onStrip = point.Y >= StripTop && point.Y <= StripTop + StripHeight;
        double start = X(_part.In), end = X(_part.Out);
        if (onStrip && point.X >= start - 14 && point.X <= start + 5) return Grip.Start;
        if (onStrip && point.X >= end - 5 && point.X <= end + 14) return Grip.End;
        return Grip.Head;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _grip = GripAt(e.GetPosition(this));
        e.Pointer.Capture(this);
        Drag(e.GetPosition(this).X);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        if (_grip != Grip.None) Drag(point.X);
        bool onGraph = _frames is not null && point.Y >= GraphTop - 6 && _part is not null;
        if (onGraph || _pointed is not null)
        {
            _pointed = onGraph ? Time(point.X) : null;
            InvalidateVisual();
        }
        if (_grip == Grip.None) Cursor = new Cursor(GripAt(point) is Grip.Start or Grip.End ? StandardCursorType.SizeWestEast : StandardCursorType.Hand);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _grip = Grip.None;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _pointed = null;
        InvalidateVisual();
    }

    private void Drag(double x)
    {
        if (_part is null) return;
        double time = Time(x);
        switch (_grip)
        {
            case Grip.Start:
                Trimmed?.Invoke(Math.Min(time, _part.Out - 0.2), _part.Out);
                break;
            case Grip.End:
                Trimmed?.Invoke(_part.In, Math.Max(time, _part.In + 0.2));
                break;
            case Grip.Head:
                // La tête s'accroche à un repère tout proche.
                foreach (double mark in _marks)
                    if (Math.Abs(X(mark) - x) < 6) time = mark;
                Seek?.Invoke(Math.Clamp(time, _part.In, _part.Out));
                break;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        SetStrip(null);
    }
}
