using Arx.Core.Config;
using Arx.Core.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Arx.Studio;

/// <summary>Les commandes communes aux réglages et à l'accueil. Chaque changement s'applique aussitôt.</summary>
internal sealed class SettingsControls : IDisposable
{
    private readonly MainWindow _window;
    private readonly Studio _studio;
    private readonly UiText _text;
    private readonly DispatcherTimer _meterTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private LevelBar _level = new();
    private IMicrophoneMeter? _meter;

    public SettingsControls(MainWindow window)
    {
        _window = window;
        _studio = window.Studio;
        _text = _studio.Text;
        _meterTimer.Tick += (_, _) => _level.Value = _meter?.Level ?? 0;
    }

    public Settings Now => _studio.Current;

    public void Change(Func<Settings, Settings> change)
    {
        _studio.Change(change);
        _meter?.Update(Now);
    }

    public static Control Row(string label, Control value, string? hint = null)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 24 };
        var words = Look.Column(3, Look.Text(label, 14));
        words.VerticalAlignment = VerticalAlignment.Center;
        if (hint is not null) words.Children.Add(Look.Wrapped(hint));
        value.VerticalAlignment = VerticalAlignment.Center;
        value.HorizontalAlignment = HorizontalAlignment.Right;
        value.MaxWidth = 440;
        Grid.SetColumn(value, 1);
        grid.Children.Add(words);
        grid.Children.Add(value);
        return grid;
    }

    public Control Toggle(string label, bool value, Action<bool> apply, string? hint = null)
    {
        var toggle = new ToggleSwitch { IsChecked = value, OnContent = null, OffContent = null, MinWidth = 0 };
        Avalonia.Automation.AutomationProperties.SetName(toggle, label);
        toggle.IsCheckedChanged += (_, _) => apply(toggle.IsChecked == true);
        return Row(label, toggle, hint);
    }

    public Control Devices()
    {
        var devices = new List<(string? Id, string Name)> { (null, _text.DefaultDevice) };
        devices.AddRange(_studio.Services.Microphones().Select(m => ((string?)m.Id, m.Name)));
        var combo = new ComboBox { Width = 300, ItemsSource = devices.Select(d => d.Name).ToList(), SelectedIndex = Math.Max(0, devices.FindIndex(d => d.Id == Now.MicrophoneDevice)) };
        Avalonia.Automation.AutomationProperties.SetName(combo, _text.Device);
        combo.SelectionChanged += (_, _) => { if (combo.SelectedIndex >= 0) Change(x => x with { MicrophoneDevice = devices[combo.SelectedIndex].Id }); };
        return combo;
    }

    /// <summary>Niveau du micro, et le bouton qui lance le test.</summary>
    public Control MeterRow()
    {
        _level = new LevelBar { Width = 220, Height = 6, VerticalAlignment = VerticalAlignment.Center };
        Button test = null!;
        test = Look.Button(_text.Test, () =>
        {
            if (_meter is null) StartMeter();
            else StopMeter();
            test.Content = _meter is null ? _text.Test : _text.StopTest;
        }, "raised");
        return Look.Row(14, _level, test);
    }

    private void StartMeter()
    {
        _meter = _studio.Services.OpenMeter(Now);
        if (_meter is not null) _meterTimer.Start();
    }

    public void StopMeter()
    {
        _meterTimer.Stop();
        if (_meter?.Problem is { } problem) _window.Toast(problem);
        _meter?.Dispose();
        _meter = null;
        _level.Value = 0;
    }

    // Touches

    public Control KeyButton(Func<string?> read, Func<Settings, string?, Settings> write, bool optional = false)
    {
        var button = new Button { MinWidth = 120, HorizontalContentAlignment = HorizontalAlignment.Center };
        button.Classes.Add("arx");
        button.Classes.Add("raised");
        bool learning = false;
        void Show() => button.Content = read() ?? _text.AlwaysOpen;
        void Finish(string? key)
        {
            learning = false;
            var next = write(Now, key);
            string[] keys = [next.ClipHotkey, next.RecordingHotkey, next.ScreenshotHotkey, .. next.PushToTalkKey is { } talk ? new[] { talk } : []];
            if (key is not null && keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() < keys.Length) _window.Toast(_text.KeyUsed);
            else Change(s => write(s, key));
            Show();
        }
        button.Click += (_, _) => { learning = true; button.Content = _text.PressKey; };
        button.LostFocus += (_, _) => { learning = false; Show(); };
        button.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (!learning) return;
            e.Handled = true;
            if (e.Key == Key.Escape)
            {
                if (optional) Finish(null);
                else { learning = false; Show(); }
                return;
            }
            if (KeyNames.From(e.Key, e.KeyModifiers) is { } name) Finish(name);
        }, RoutingStrategies.Tunnel);
        if (optional)
            button.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
            {
                var kind = e.GetCurrentPoint(button).Properties.PointerUpdateKind;
                string? name = kind switch { PointerUpdateKind.MiddleButtonPressed => "Mouse3", PointerUpdateKind.XButton1Pressed => "Mouse4", PointerUpdateKind.XButton2Pressed => "Mouse5", _ => null };
                if (!learning || name is null) return;
                e.Handled = true;
                Finish(name);
            }, RoutingStrategies.Tunnel);
        Show();
        return button;
    }

    public void Dispose() => StopMeter();
}

internal static class KeyNames
{
    /// <summary>Nom utilisé dans les réglages, ou nul si la touche ne peut pas servir de raccourci.</summary>
    public static string? From(Key key, KeyModifiers modifiers)
    {
        string name = key switch
        {
            >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(System.Globalization.CultureInfo.InvariantCulture),
            >= Key.NumPad0 and <= Key.NumPad9 => "Num" + (int)(key - Key.NumPad0),
            Key.Snapshot => "PrintScreen", Key.Scroll => "ScrollLock", Key.Back => "Backspace",
            Key.Multiply => "Num*", Key.Add => "NumPlus", Key.Subtract => "Num-", Key.Decimal => "Num.", Key.Divide => "Num/",
            Key.PageUp => "PageUp", Key.PageDown => "PageDown",
            _ => key.ToString(),
        };
        string prefix = (modifiers.HasFlag(KeyModifiers.Control) ? "Ctrl+" : "") + (modifiers.HasFlag(KeyModifiers.Alt) ? "Alt+" : "") + (modifiers.HasFlag(KeyModifiers.Shift) ? "Shift+" : "");
        return Hotkey.TryParse(prefix + name, out var hotkey) ? hotkey.ToString() : null;
    }
}

/// <summary>Vumètre : une ligne qui se remplit, orange quand le micro sature.</summary>
internal sealed class LevelBar : Control
{
    private double _value;

    public double Value
    {
        get => _value;
        set { _value = Math.Max(value, _value - 0.03); InvalidateVisual(); }
    }

    public override void Render(DrawingContext context)
    {
        double shown = Math.Clamp((20 * Math.Log10(Math.Max(_value, 1e-4)) + 60) / 60, 0, 1);
        context.DrawRectangle(Look.Line, null, new RoundedRect(new Rect(Bounds.Size), 3));
        if (shown > 0.01) context.DrawRectangle(shown > 0.95 ? Look.Accent : Look.Ink, null, new RoundedRect(new Rect(0, 0, Bounds.Width * shown, Bounds.Height), 3));
    }
}
