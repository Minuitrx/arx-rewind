using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace Arx.Studio;

/// <summary>Noir OLED, blanc cassé, un seul accent. Tout l'habillage de l'interface est ici.</summary>
internal static class Look
{
    public static readonly Color Black = Color.Parse("#000000"), OffWhite = Color.Parse("#F2EFEA"), Muted = Color.Parse("#8C8880"), Orange = Color.Parse("#FF5A1F");
    public static readonly IBrush Ink = new SolidColorBrush(OffWhite).ToImmutable();
    public static readonly IBrush Quiet = new SolidColorBrush(Muted).ToImmutable();
    public static readonly IBrush Accent = new SolidColorBrush(Orange).ToImmutable();
    public static readonly IBrush Void = new SolidColorBrush(Black).ToImmutable();
    public static readonly IBrush Line = Tint(0.12), Raised = Tint(0.055), Hover = Tint(0.10), Clear = Brushes.Transparent;

    public static IBrush Tint(double opacity) => new SolidColorBrush(OffWhite, opacity).ToImmutable();

    /// <summary>Faux si la personne a coupé les animations dans Windows : tout apparaît alors d'un coup.</summary>
    public static bool Motion { get; set; } = true;

    public static TimeSpan Ms(double milliseconds) => Motion ? TimeSpan.FromMilliseconds(milliseconds) : TimeSpan.Zero;

    public static void FadeIn(Control control, double milliseconds)
    {
        if (!Motion) return;
        control.Opacity = 0;
        control.Transitions = [new DoubleTransition { Property = Visual.OpacityProperty, Duration = Ms(milliseconds) }];
        Dispatcher.UIThread.Post(() => control.Opacity = 1, DispatcherPriority.Background);
    }

    public static void Apply(Application app)
    {
        app.RequestedThemeVariant = ThemeVariant.Dark;
        var fluent = new FluentTheme();
        fluent.Palettes[ThemeVariant.Dark] = new ColorPaletteResources
        {
            Accent = Orange, RegionColor = Black, ErrorText = Orange,
            AltHigh = Black, AltLow = Black, AltMedium = Black, AltMediumHigh = Black, AltMediumLow = Black,
            BaseHigh = OffWhite, BaseMediumHigh = Color.Parse("#CFCBC4"), BaseMedium = Muted, BaseMediumLow = Color.Parse("#5B5852"), BaseLow = Color.Parse("#262522"),
            ChromeAltLow = OffWhite, ChromeBlackHigh = Black, ChromeBlackLow = OffWhite, ChromeBlackMedium = Black, ChromeBlackMediumLow = Black,
            ChromeDisabledHigh = Color.Parse("#262522"), ChromeDisabledLow = Muted, ChromeGray = Muted, ChromeHigh = Color.Parse("#5B5852"),
            ChromeLow = Color.Parse("#0E0E0D"), ChromeMedium = Color.Parse("#141413"), ChromeMediumLow = Color.Parse("#101010"), ChromeWhite = OffWhite,
            ListLow = Color.Parse("#1B1A18"), ListMedium = Color.Parse("#262522"),
        };
        app.Styles.Add(fluent);
        app.Resources["ControlCornerRadius"] = new CornerRadius(6);
        app.Resources["OverlayCornerRadius"] = new CornerRadius(8);
        foreach (string name in (string[])["ToggleSwitchKnobFillOn", "ToggleSwitchKnobFillOnPointerOver", "ToggleSwitchKnobFillOnPressed"]) app.Resources[name] = Void;
        foreach (string name in (string[])["SliderTrackValueFill", "SliderTrackValueFillPointerOver", "SliderTrackValueFillPressed", "SliderThumbBackground", "SliderThumbBackgroundPointerOver", "SliderThumbBackgroundPressed"])
            app.Resources[name] = Ink;
        foreach (string name in (string[])["SliderTrackFill", "SliderTrackFillPointerOver", "SliderTrackFillPressed"]) app.Resources[name] = Tint(0.2);
        foreach (string name in (string[])["TextControlPlaceholderForeground", "TextControlPlaceholderForegroundPointerOver", "TextControlPlaceholderForegroundFocused"]) app.Resources[name] = Quiet;
        app.Resources["TextControlBorderBrush"] = Tint(0.22);
        app.Resources["TextControlBorderBrushPointerOver"] = Tint(0.4);
        app.Resources["TextControlBorderBrushFocused"] = Ink;
        app.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(1);
        app.Resources["SliderHorizontalThumbWidth"] = 14.0;
        app.Resources["SliderHorizontalThumbHeight"] = 14.0;

        app.Styles.Add(new Style(x => x.OfType<Button>().Class("arx"))
        {
            Setters =
            {
                new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<Button>(ButtonBody)),
                new Setter(TemplatedControl.BackgroundProperty, Clear),
                new Setter(TemplatedControl.ForegroundProperty, Ink),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(12, 7)),
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(6)),
                new Setter(InputElement.CursorProperty, new Cursor(StandardCursorType.Hand)),
                new Setter(TemplatedControl.FontSizeProperty, 13.0),
            },
        });
        State(app, "arx", ":pointerover", Hover);
        State(app, "arx", ":pressed", Tint(0.16));
        app.Styles.Add(new Style(x => x.OfType<Button>().Class("raised")) { Setters = { new Setter(TemplatedControl.BackgroundProperty, Tint(0.08)) } });
        State(app, "raised", ":pointerover", Tint(0.14));
        app.Styles.Add(new Style(x => x.OfType<Button>().Class("primary"))
        {
            Setters = { new Setter(TemplatedControl.BackgroundProperty, Accent), new Setter(TemplatedControl.ForegroundProperty, Void), new Setter(TemplatedControl.FontWeightProperty, FontWeight.SemiBold) },
        });
        State(app, "primary", ":pointerover", new SolidColorBrush(Color.Parse("#FF7443")).ToImmutable());
        State(app, "primary", ":pressed", new SolidColorBrush(Color.Parse("#E84C14")).ToImmutable());
        app.Styles.Add(new Style(x => x.OfType<Button>().Class("chip"))
        {
            Setters = { new Setter(TemplatedControl.ForegroundProperty, Quiet), new Setter(TemplatedControl.PaddingProperty, new Thickness(11, 5)), new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(14)) },
        });
        app.Styles.Add(new Style(x => x.OfType<Button>().Class("chip").Class("on"))
        {
            Setters = { new Setter(TemplatedControl.ForegroundProperty, Void), new Setter(TemplatedControl.BackgroundProperty, Ink) },
        });
        State(app, "on", ":pointerover", Ink);
        app.Styles.Add(new Style(x => x.OfType<Button>().Class("arx").Class(":disabled")) { Setters = { new Setter(Visual.OpacityProperty, 0.35) } });
        app.Styles.Add(new Style(x => x.OfType<Button>().Class("arx").Class(":focus-visible")) { Setters = { new Setter(TemplatedControl.BorderBrushProperty, Ink) } });
        app.Styles.Add(new Style(x => x.OfType<TextBlock>()) { Setters = { new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis) } });
    }

    private static void State(Application app, string type, string state, IBrush background) =>
        app.Styles.Add(new Style(x => x.OfType<Button>().Class(type).Class(state)) { Setters = { new Setter(TemplatedControl.BackgroundProperty, background) } });

    private static Control ButtonBody(Button button, INameScope scope)
    {
        var presenter = new ContentPresenter
        {
            Name = "PART_ContentPresenter",
            [!ContentPresenter.ContentProperty] = button[!ContentControl.ContentProperty],
            [!ContentPresenter.ContentTemplateProperty] = button[!ContentControl.ContentTemplateProperty],
            [!ContentPresenter.PaddingProperty] = button[!TemplatedControl.PaddingProperty],
            [!ContentPresenter.BackgroundProperty] = button[!TemplatedControl.BackgroundProperty],
            [!ContentPresenter.CornerRadiusProperty] = button[!TemplatedControl.CornerRadiusProperty],
            [!ContentPresenter.BorderBrushProperty] = button[!TemplatedControl.BorderBrushProperty],
            [!TextElement.ForegroundProperty] = button[!TemplatedControl.ForegroundProperty],
            [!ContentPresenter.HorizontalContentAlignmentProperty] = button[!ContentControl.HorizontalContentAlignmentProperty],
            BorderThickness = new Thickness(1),
            VerticalContentAlignment = VerticalAlignment.Center,
            Transitions = [new BrushTransition { Property = ContentPresenter.BackgroundProperty, Duration = Ms(130) }],
        };
        scope.Register(presenter.Name, presenter);
        return presenter;
    }

    // Petites briques

    public static TextBlock Text(string text, double size = 13, IBrush? color = null, FontWeight weight = FontWeight.Normal) =>
        new() { Text = text, FontSize = size, Foreground = color ?? Ink, FontWeight = weight, VerticalAlignment = VerticalAlignment.Center };

    public static TextBlock Wrapped(string text, double size = 12, IBrush? color = null) =>
        new() { Text = text, FontSize = size, Foreground = color ?? Quiet, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None, LineHeight = size * 1.45 };

    public static Button Button(object content, Action onClick, string style = "", string? hint = null)
    {
        var button = new Button { Content = content, HorizontalContentAlignment = HorizontalAlignment.Center };
        button.Classes.Add("arx");
        foreach (string name in style.Split(' ', StringSplitOptions.RemoveEmptyEntries)) button.Classes.Add(name);
        if (hint is not null)
        {
            ToolTip.SetTip(button, hint);
            Avalonia.Automation.AutomationProperties.SetName(button, hint);
        }
        button.Click += (_, _) => onClick();
        return button;
    }

    public static Path Icon(string data, double size = 16, IBrush? color = null, bool filled = false) => new()
    {
        Data = Geometry.Parse(data), Width = size, Height = size, Stretch = Stretch.Uniform,
        Stroke = filled ? null : color ?? Ink, Fill = filled ? color ?? Ink : null, StrokeThickness = 1.5, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round,
    };

    public static StackPanel Row(double spacing, params Control[] children)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        panel.Children.AddRange(children);
        return panel;
    }

    public static StackPanel Column(double spacing, params Control[] children)
    {
        var panel = new StackPanel { Spacing = spacing };
        panel.Children.AddRange(children);
        return panel;
    }

    /// <summary>Choix unique sous forme de pastilles : tout est visible, un seul clic.</summary>
    public static WrapPanel Choice<T>(IEnumerable<(T Value, string Label)> options, T current, Action<T> onPick) where T : notnull
    {
        var panel = new WrapPanel { ItemSpacing = 4, LineSpacing = 4 };
        foreach (var (value, label) in options)
        {
            Button button = null!;
            button = Button(label, () =>
            {
                foreach (var other in panel.Children) other.Classes.Set("on", other == button);
                onPick(value);
            }, "chip");
            button.Classes.Set("on", EqualityComparer<T>.Default.Equals(value, current));
            panel.Children.Add(button);
        }
        return panel;
    }
}

internal static class Icons
{
    public const string Back = "M10,2 L4,8 L10,14", Star = "M8,1.5 L10,6 L15,6.4 L11.2,9.6 L12.4,14.4 L8,11.8 L3.6,14.4 L4.8,9.6 L1,6.4 L6,6 Z",
        Play = "M4,2 L14,8 L4,14 Z", Pause = "M4,2 L6.5,2 L6.5,14 L4,14 Z M9.5,2 L12,2 L12,14 L9.5,14 Z", Close = "M3,3 L13,13 M13,3 L3,13",
        More = "M1.4,8 A1.4,1.4 0 1 0 4.2,8 A1.4,1.4 0 1 0 1.4,8 Z M6.6,8 A1.4,1.4 0 1 0 9.4,8 A1.4,1.4 0 1 0 6.6,8 Z M11.8,8 A1.4,1.4 0 1 0 14.6,8 A1.4,1.4 0 1 0 11.8,8 Z", Copy = "M5.5,5.5 L13.5,5.5 L13.5,13.5 L5.5,13.5 Z M2.5,10.5 L2.5,2.5 L10.5,2.5";
}

/// <summary>Le signe d'ARX REWIND : un anneau d'orbite ouvert, parcouru à rebours par un point orange.</summary>
internal sealed class OrbitMark : Control
{
    public static readonly StyledProperty<double> AngleProperty = AvaloniaProperty.Register<OrbitMark, double>(nameof(Angle), 225);
    static OrbitMark() => AffectsRender<OrbitMark>(AngleProperty);

    /// <summary>Les prochains changements d'angle deviennent un mouvement.</summary>
    public void Animate(double milliseconds) =>
        Transitions = [new DoubleTransition { Property = AngleProperty, Duration = Look.Ms(milliseconds), Easing = new Avalonia.Animation.Easings.CubicEaseInOut() }];

    /// <summary>Position du point, en degrés dans le sens horaire depuis la droite.</summary>
    public double Angle { get => GetValue(AngleProperty); set => SetValue(AngleProperty, value); }

    public override void Render(DrawingContext context)
    {
        double size = Math.Min(Bounds.Width, Bounds.Height), radius = size * 0.336, stroke = Math.Max(1.2, size * 0.055);
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        Point At(double degrees) => center + new Vector(Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180)) * radius;
        var ring = new StreamGeometry();
        using (var draw = ring.Open())
        {
            draw.BeginFigure(At(Angle + 21), false);
            draw.ArcTo(At(Angle - 42), new Size(radius, radius), 0, true, SweepDirection.Clockwise);
            draw.EndFigure(false);
        }
        context.DrawGeometry(null, new Pen(Look.Ink, stroke, lineCap: PenLineCap.Round), ring);
        context.DrawEllipse(Look.Accent, null, At(Angle), size * 0.082, size * 0.082);
    }
}
