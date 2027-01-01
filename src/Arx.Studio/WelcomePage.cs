using Arx.Core.Config;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Arx.Studio;

/// <summary>Premier lancement : trois écrans courts. L'orbite se rembobine d'un tiers de tour à chaque étape.</summary>
internal sealed class WelcomePage : DockPanel, IDisposable
{
    private const int Steps = 3;
    private readonly MainWindow _window;
    private readonly Studio _studio;
    private readonly UiText _text;
    private readonly SettingsControls _controls;
    private readonly OrbitMark _mark = new() { Width = 108, Height = 108, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-16, 0, 0, 0) };
    private readonly ContentControl _body = new() { MinHeight = 360, VerticalContentAlignment = VerticalAlignment.Top };
    private readonly StackPanel _buttons = Look.Row(8);
    private readonly TextBlock _count = Look.Text("", 12, Look.Quiet);
    private int _step;

    public WelcomePage(MainWindow window)
    {
        _window = window;
        _studio = window.Studio;
        _text = _studio.Text;
        _controls = new SettingsControls(window);
        _mark.Animate(700);

        var foot = new DockPanel { Margin = new Thickness(0, 26, 0, 0) };
        SetDock(_buttons, Dock.Right);
        foot.Children.Add(_buttons);
        foot.Children.Add(_count);
        var column = Look.Column(0, _mark, _body, foot);
        column.Width = 620;
        column.VerticalAlignment = VerticalAlignment.Center;
        Children.Add(new ScrollViewer { Content = new Border { Child = column, Padding = new Thickness(32, 12, 32, 40) } });
        Show(0);
    }

    public int Step => _step;

    private Settings Now => _studio.Current;

    private void Show(int step)
    {
        _step = step;
        _mark.Angle = 225 - 120 * step;
        var (title, text) = step switch
        {
            0 => (_text.WelcomeTitle, _text.WelcomeText),
            1 => (_text.WelcomeSoundTitle, _text.WelcomeSoundText),
            _ => (_text.WelcomeVoiceTitle, _text.WelcomeVoiceText),
        };
        Control[] rows = step switch
        {
            0 =>
            [
                SettingsControls.Row(_text.ClipKey, _controls.KeyButton(() => Now.ClipHotkey, (s, k) => s with { ClipHotkey = k! })),
                SettingsControls.Row(_text.ClipLength, Look.Choice(new[] { 15, 30, 60, 120, 300 }.Append(Now.BufferSeconds).Distinct().Order().Select(s => (s, _text.Duration(s))), Now.BufferSeconds, s => _controls.Change(x => x with { BufferSeconds = s }))),
            ],
            1 =>
            [
                _controls.Toggle(_text.Microphone, Now.MicrophoneAudio, on => _controls.Change(x => x with { MicrophoneAudio = on })),
                SettingsControls.Row(_text.Device, _controls.Devices()),
                SettingsControls.Row(_text.Level, _controls.MeterRow()),
                _controls.Toggle(_text.DiscordTrack, Now.ChatAudio, on => _controls.Change(x => x with { ChatAudio = on }), _text.DiscordHint),
            ],
            _ => [_controls.Toggle(_text.Voice, Now.VoiceEnabled, on => _controls.Change(x => x with { VoiceEnabled = on }), _text.VoiceHint)],
        };
        var heading = Look.Wrapped(title, 32, Look.Ink);
        heading.FontWeight = FontWeight.SemiBold;
        heading.LetterSpacing = -0.8;
        var words = Look.Wrapped(text(Now.ClipHotkey, Now.VoiceIsFrench(_studio.Services.SystemIsFrench)), 15);
        words.Margin = new Thickness(0, 10, 0, 24);
        var body = Look.Column(0, heading, words);
        foreach (var row in rows) body.Children.Add(new Border { Child = row, BorderBrush = Look.Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 14) });
        _controls.StopMeter();
        _body.Content = body;
        Look.FadeIn(body, 260);

        _count.Text = $"{step + 1} / {Steps}";
        _buttons.Children.Clear();
        if (step > 0) _buttons.Children.Add(Look.Button(_text.Back, () => Show(step - 1)));
        var next = Look.Button(Look.Text(step == Steps - 1 ? _text.WelcomeDone : _text.Continue, 13, Look.Void, FontWeight.SemiBold), step == Steps - 1 ? Finish : () => Show(step + 1), "primary");
        _buttons.Children.Add(next);
        next.AttachedToVisualTree += (_, _) => next.Focus();
    }

    private void Finish()
    {
        _controls.Change(x => x with { Welcomed = true });
        _window.ShowLibrary();
    }

    public void Dispose() => _controls.Dispose();
}
