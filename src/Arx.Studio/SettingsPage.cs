using Arx.Core.Config;
using Arx.Core.Input;
using Arx.Core.Library;
using Arx.Core.Util;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Arx.Studio;

/// <summary>Tous les réglages. Chacun s'applique aussitôt, sans bouton de validation.</summary>
internal sealed class SettingsPage : UserControl, IDisposable
{
    private readonly MainWindow _window;
    private readonly Studio _studio;
    private readonly UiText _text;
    private readonly DispatcherTimer _meterTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly LevelBar _level = new() { Height = 6, VerticalAlignment = VerticalAlignment.Center };
    private IMicrophoneMeter? _meter;

    public SettingsPage(MainWindow window)
    {
        _window = window;
        _studio = window.Studio;
        _studio.Settings.Reload();
        _text = _studio.Text;
        _meterTimer.Tick += (_, _) => _level.Value = _meter?.Level ?? 0;
        Content = new ScrollViewer { Content = Build() };
    }

    private Settings Now => _studio.Current;

    private void Change(Func<Settings, Settings> change)
    {
        _studio.Change(change);
        _meter?.Update(Now);
    }

    private Control Build()
    {
        var page = Look.Column(34, Clips(), Video(), Sound(), Voice(), Storage(), Sharing(), General());
        page.MaxWidth = 760;
        page.Margin = new Thickness(32, 18, 32, 60);
        return page;
    }

    private Control Section(string title, params Control[] rows)
    {
        var head = Look.Text(title, 20, weight: FontWeight.SemiBold);
        head.Margin = new Thickness(0, 0, 0, 8);
        var column = Look.Column(0, head);
        foreach (var row in rows)
            column.Children.Add(new Border { Child = row, BorderBrush = Look.Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 13) });
        return column;
    }

    private static Control Row(string label, Control value, string? hint = null)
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

    private Control Toggle(string label, bool value, Action<bool> apply, string? hint = null)
    {
        var toggle = new ToggleSwitch { IsChecked = value, OnContent = null, OffContent = null, MinWidth = 0 };
        Avalonia.Automation.AutomationProperties.SetName(toggle, label);
        toggle.IsCheckedChanged += (_, _) => apply(toggle.IsChecked == true);
        return Row(label, toggle, hint);
    }

    private Control Clips() => Section(_text.SecClips,
        Row(_text.ClipLength, Look.Choice(new[] { 15, 30, 60, 120, 300, 600 }.Append(Now.BufferSeconds).Distinct().Order().Select(s => (s, _text.Duration(s))), Now.BufferSeconds, s => Change(x => x with { BufferSeconds = s }))),
        Row(_text.ClipKey, KeyButton(() => Now.ClipHotkey, (s, k) => s with { ClipHotkey = k! })),
        Row(_text.RecordKey, KeyButton(() => Now.RecordingHotkey, (s, k) => s with { RecordingHotkey = k! })),
        Row(_text.ScreenshotKey, KeyButton(() => Now.ScreenshotHotkey, (s, k) => s with { ScreenshotHotkey = k! })),
        Row(_text.BufferPlace, Look.Choice([(BufferMode.Disk, _text.OnDisk), (BufferMode.Memory, _text.InMemory)], Now.BufferMode, m => Change(x => x with { BufferMode = m }))));

    private Control Video() => Section(_text.SecVideo,
        Row(_text.Quality, Look.Choice(Enum.GetValues<VideoQuality>().Select(q => (q, _text.QualityName(q))), Now.Quality, q => Change(x => x with { Quality = q }))),
        Row(_text.Resolution, Look.Choice([(720, "720p"), (1080, "1080p"), (1440, "1440p"), (2160, "4K"), (0, _text.GameSize)], Now.MaxHeight, h => Change(x => x with { MaxHeight = h }))),
        Row(_text.Rate, Look.Choice([(30, "30"), (60, "60"), (120, "120")], Now.Fps, f => Change(x => x with { Fps = f }))),
        Row(_text.Format, Look.Choice([(VideoCodec.H264, "H.264"), (VideoCodec.Hevc, "HEVC"), (VideoCodec.Av1, "AV1")], Now.Codec, c => Change(x => x with { Codec = c })), _text.FormatHint));

    private Control Sound()
    {
        var devices = new List<(string? Id, string Name)> { (null, _text.DefaultDevice) };
        devices.AddRange(_studio.Services.Microphones().Select(m => ((string?)m.Id, m.Name)));
        var combo = new ComboBox { Width = 300, ItemsSource = devices.Select(d => d.Name).ToList(), SelectedIndex = Math.Max(0, devices.FindIndex(d => d.Id == Now.MicrophoneDevice)) };
        Avalonia.Automation.AutomationProperties.SetName(combo, _text.Device);
        combo.SelectionChanged += (_, _) => { if (combo.SelectedIndex >= 0) Change(x => x with { MicrophoneDevice = devices[combo.SelectedIndex].Id }); };

        var gainText = Look.Text(Decibels(Now.MicrophoneGainDb), 12, Look.Quiet);
        gainText.Width = 52;
        gainText.TextAlignment = TextAlignment.Right;
        var gain = new Slider { Minimum = -20, Maximum = 30, Value = Now.MicrophoneGainDb, Width = 220, TickFrequency = 1, IsSnapToTickEnabled = true };
        Avalonia.Automation.AutomationProperties.SetName(gain, _text.Gain);
        gain.ValueChanged += (_, e) => { gainText.Text = Decibels(e.NewValue); Change(x => x with { MicrophoneGainDb = e.NewValue }); };

        _level.Width = 220;
        Button test = null!;
        test = Look.Button(_text.Test, () =>
        {
            if (_meter is null) StartMeter();
            else StopMeter();
            test.Content = _meter is null ? _text.Test : _text.StopTest;
        }, "raised");

        return Section(_text.SecSound,
            Toggle(_text.GameSound, Now.GameAudio, on => Change(x => x with { GameAudio = on })),
            Toggle(_text.DiscordTrack, Now.ChatAudio, on => Change(x => x with { ChatAudio = on }), _text.DiscordHint),
            Toggle(_text.Microphone, Now.MicrophoneAudio, on => Change(x => x with { MicrophoneAudio = on })),
            Row(_text.Device, combo),
            Row(_text.Level, Look.Row(14, _level, test)),
            Row(_text.Gain, Look.Row(8, gain, gainText)),
            Toggle(_text.Noise, Now.NoiseReduction, on => Change(x => x with { NoiseReduction = on }), _text.NoiseHint),
            Row(_text.PushToTalk, KeyButton(() => Now.PushToTalkKey, (s, k) => s with { PushToTalkKey = k }, optional: true)));
    }

    private Control Voice()
    {
        var phrases = new TextBox { Width = 300, Text = string.Join(", ", Now.VoicePhrases), PlaceholderText = _text.VoicePhrasesExample };
        Avalonia.Automation.AutomationProperties.SetName(phrases, _text.VoicePhrases);
        async void Save()
        {
            string[] wanted = [.. Core.Voice.VoicePhrases.Normalize((phrases.Text ?? "").Split(','))];
            if (wanted.SequenceEqual(Now.VoicePhrases)) return;
            Change(x => x with { VoicePhrases = wanted });
            phrases.Text = string.Join(", ", wanted);
            string[] words = [.. wanted.SelectMany(p => p.Split(' ')).Distinct()];
            if (words.Length > 0 && await _studio.Services.UnknownVoiceWordsAsync(words) is { Length: > 0 } unknown) _window.Toast(_text.VoiceUnknown(string.Join(", ", unknown)));
        }
        phrases.LostFocus += (_, _) => Save();
        phrases.KeyDown += (_, e) => { if (e.Key == Key.Enter) Save(); };

        var commands = new StackPanel { Spacing = 7, HorizontalAlignment = HorizontalAlignment.Left };
        void ShowCommands()
        {
            commands.Children.Clear();
            commands.Children.Add(Look.Text(_text.VoiceSay, 14));
            foreach (var (phrase, effect) in _text.VoiceCommands(Now.VoiceIsFrench(_studio.Services.SystemIsFrench)))
                commands.Children.Add(Look.Column(1, Look.Text(phrase, 13), Look.Wrapped(effect)));
            if (Now.BufferMode == BufferMode.Memory) commands.Children.Add(Look.Wrapped(_text.VoiceMemoryNote));
        }
        ShowCommands();
        return Section(_text.SecVoice,
            Toggle(_text.Voice, Now.VoiceEnabled, on => Change(x => x with { VoiceEnabled = on }), _text.VoiceHint),
            Row(_text.VoiceLanguage, Look.Choice([(UiLanguage.Auto, _text.Automatic), (UiLanguage.French, "Français"), (UiLanguage.English, "English")], Now.VoiceLanguage, l => { Change(x => x with { VoiceLanguage = l }); ShowCommands(); })),
            Row(_text.VoicePhrases, phrases, _text.VoicePhrasesHint),
            commands);
    }

    private static string Decibels(double value) => $"{(value > 0 ? "+" : "")}{value:0} dB";

    private void StartMeter()
    {
        _meter = _studio.Services.OpenMeter(Now);
        if (_meter is not null) _meterTimer.Start();
    }

    private void StopMeter()
    {
        _meterTimer.Stop();
        if (_meter?.Problem is { } problem) _window.Toast(problem);
        _meter?.Dispose();
        _meter = null;
        _level.Value = 0;
    }

    private Control Storage()
    {
        var folder = Look.Text(_studio.ClipsFolder, 13, Look.Quiet);
        folder.MaxWidth = 320;
        folder.TextTrimming = TextTrimming.PrefixCharacterEllipsis;
        ToolTip.SetTip(folder, _studio.ClipsFolder);
        var change = Look.Button(_text.Change, () => PickFolder(folder), "raised");
        long used = ClipFile.Scan(_studio.ClipsFolder).Sum(f => f.Bytes);
        return Section(_text.SecStorage,
            Row(_text.Folder, Look.Row(12, folder, change), _text.Size(used)),
            Row(_text.Limit, Look.Choice(new[] { 0, 20, 50, 100, 250, 500 }.Append(Now.StorageLimitGb).Distinct().Order().Select(g => (g, g == 0 ? _text.NoLimit : _text.Gigabytes(g))), Now.StorageLimitGb, g => SetLimit(g, used)), _text.LimitHint));
    }

    /// <summary>Une limite déjà dépassée efface des clips sur-le-champ : jamais sur un simple clic.</summary>
    private void SetLimit(int gigabytes, long used)
    {
        void Apply() => Change(x => x with { StorageLimitGb = gigabytes });
        long over = used - gigabytes * (1L << 30);
        if (gigabytes == 0 || over <= 0) Apply();
        else _window.Confirm(_text.LimitQuestion(_text.Size(over)), _text.Delete, Apply, onNo: _window.ShowSettings);
    }

    private async void PickFolder(TextBlock label)
    {
        try
        {
            var picked = await _window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = _text.Folder });
            if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } path) return;
            string probe = Path.Combine(path, $".arx-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            Change(x => x with { ClipsFolder = path });
            label.Text = path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warn("dossier", e.Message);
            _window.Toast(_text.Failed(e.Message));
        }
    }

    private Control Sharing() => Section(_text.SecShare,
        Row(_text.ShareSize, Look.Choice(new[] { 10, 25, 50, 100 }.Append(Now.ShareTargetMb).Distinct().Order().Select(m => (m, _text.Megabytes(m))), Now.ShareTargetMb, m => Change(x => x with { ShareTargetMb = m })), _text.ShareHint));

    private Control General() => Section(_text.SecGeneral,
        Row(_text.Language, Look.Choice([(UiLanguage.Auto, _text.Automatic), (UiLanguage.French, "Français"), (UiLanguage.English, "English")], Now.Language, l => { Change(x => x with { Language = l }); _window.ShowSettings(); })),
        Toggle(_text.StartWithWindows, Now.StartWithWindows, on => Change(x => x with { StartWithWindows = on })),
        Toggle(_text.AutoUpdate, Now.AutoUpdate, on => Change(x => x with { AutoUpdate = on })),
        Toggle(_text.Sounds, Now.Sound, on => Change(x => x with { Sound = on })),
        Toggle(_text.Overlay, Now.Overlay, on => Change(x => x with { Overlay = on })));

    // Touches

    private Control KeyButton(Func<string?> read, Func<Settings, string?, Settings> write, bool optional = false)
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
        button.AddHandler(KeyDownEvent, (_, e) =>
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
            button.AddHandler(PointerPressedEvent, (_, e) =>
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
