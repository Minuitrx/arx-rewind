using Arx.Core.Config;
using Arx.Core.Library;
using Arx.Core.Util;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace Arx.Studio;

/// <summary>Tous les réglages. Chacun s'applique aussitôt, sans bouton de validation.</summary>
internal sealed class SettingsPage : UserControl, IDisposable
{
    private readonly MainWindow _window;
    private readonly Studio _studio;
    private readonly UiText _text;
    private readonly SettingsControls _controls;
    private readonly ScrollViewer _scroll = new();
    private readonly List<(Button Link, Control Section)> _index = [];

    public SettingsPage(MainWindow window)
    {
        _window = window;
        _studio = window.Studio;
        _studio.Settings.Reload();
        _text = _studio.Text;
        _controls = new SettingsControls(window);
        Content = Build();
    }

    private Settings Now => _studio.Current;
    private void Change(Func<Settings, Settings> change) => _controls.Change(change);
    private static Control Row(string label, Control value, string? hint = null) => SettingsControls.Row(label, value, hint);
    private Control Toggle(string label, bool value, Action<bool> apply, string? hint = null) => _controls.Toggle(label, value, apply, hint);
    private Control KeyButton(Func<string?> read, Func<Settings, string?, Settings> write, bool optional = false) => _controls.KeyButton(read, write, optional);
    private static string Decibels(double value) => $"{(value > 0 ? "+" : "")}{value:0} dB";

    private Control Build()
    {
        (string Title, Control Section)[] sections =
        [
            (_text.SecClips, Clips()), (_text.SecVideo, Video()), (_text.SecSound, Sound()), (_text.SecVoice, Voice()), (_text.SecSpeech, Speech()), (_text.Smoothness, Smoothness()), (_text.SecGames, Games()),
            (_text.SecStorage, Storage()), (_text.SecShare, Sharing()), (_text.SecGeneral, General()), (_text.SecHelp, Help()),
        ];
        var page = Look.Column(34, [.. sections.Select(x => x.Section)]);
        page.MaxWidth = 720;
        page.Margin = new Thickness(0, 18, 32, 60);
        var index = Look.Column(2);
        index.Margin = new Thickness(26, 22, 24, 0);
        index.Width = 130;
        foreach (var (title, section) in sections)
        {
            var link = Look.Button(title, () => _scroll.Offset = new Vector(0, Math.Min(section.Bounds.Top, _scroll.Extent.Height - _scroll.Viewport.Height)));
            link.HorizontalAlignment = HorizontalAlignment.Left;
            index.Children.Add(link);
            _index.Add((link, section));
        }
        _scroll.Content = page;
        _scroll.ScrollChanged += (_, _) => MarkSection();
        var layout = new DockPanel();
        DockPanel.SetDock(index, Dock.Left);
        layout.Children.Add(index);
        layout.Children.Add(_scroll);
        MarkSection();
        return layout;
    }

    /// <summary>Affiche directement une section, une fois la page mesurée.</summary>
    public void GoTo(string title)
    {
        var link = _index.FirstOrDefault(x => x.Link.Content as string == title).Link;
        if (link is null) return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => link.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)), Avalonia.Threading.DispatcherPriority.Background);
    }

    /// <summary>Le sommaire suit la lecture. Tout en bas, c'est la dernière section qui compte.</summary>
    private void MarkSection()
    {
        bool bottom = _scroll.Offset.Y > 0 && _scroll.Offset.Y + _scroll.Viewport.Height >= _scroll.Extent.Height - 1;
        int current = bottom ? _index.Count - 1 : Math.Max(0, _index.FindLastIndex(x => x.Section.Bounds.Top <= _scroll.Offset.Y + 60));
        for (int i = 0; i < _index.Count; i++) _index[i].Link.Foreground = i == current ? Look.Ink : Look.Quiet;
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

    private Control Clips() => Section(_text.SecClips,
        Row(_text.ClipLength, Look.Choice(new[] { 15, 30, 60, 120, 300, 600 }.Append(Now.BufferSeconds).Distinct().Order().Select(s => (s, _text.Duration(s))), Now.BufferSeconds, s => Change(x => x with { BufferSeconds = s }))),
        Row(_text.ClipKey, KeyButton(() => Now.ClipHotkey, (s, k) => s with { ClipHotkey = k! })),
        Row(_text.RecordKey, KeyButton(() => Now.RecordingHotkey, (s, k) => s with { RecordingHotkey = k! })),
        Row(_text.ScreenshotKey, KeyButton(() => Now.ScreenshotHotkey, (s, k) => s with { ScreenshotHotkey = k! })),
        Row(_text.BufferPlace, Look.Choice([(BufferMode.Disk, _text.OnDisk), (BufferMode.Memory, _text.InMemory)], Now.BufferMode, m => Change(x => x with { BufferMode = m })), _text.BufferHint));

    private Control Video() => Section(_text.SecVideo,
        Row(_text.Quality, Look.Choice(Enum.GetValues<VideoQuality>().Select(q => (q, _text.QualityName(q))), Now.Quality, q => Change(x => x with { Quality = q }))),
        Row(_text.Resolution, Look.Choice([(720, "720p"), (1080, "1080p"), (1440, "1440p"), (2160, "4K"), (0, _text.GameSize)], Now.MaxHeight, h => Change(x => x with { MaxHeight = h }))),
        Row(_text.Rate, Look.Choice([(30, "30"), (60, "60"), (120, "120")], Now.Fps, f => Change(x => x with { Fps = f }))),
        Row(_text.Format, Look.Choice([(VideoCodec.H264, "H.264"), (VideoCodec.Hevc, "HEVC"), (VideoCodec.Av1, "AV1")], Now.Codec, c => Change(x => x with { Codec = c })), _text.FormatHint),
        Row(_text.Encoder, Look.Choice(Enum.GetValues<EncoderChoice>().Select(e => (e, _text.EncoderName(e))), Now.Encoder, e => Change(x => x with { Encoder = e })), _text.EncoderHint),
        Row(_text.Source, Look.Choice([(CaptureTarget.Auto, _text.Automatic), (CaptureTarget.Window, _text.GameWindow), (CaptureTarget.Monitor, _text.WholeScreen)], Now.Target, t => Change(x => x with { Target = t })), _text.SourceHint),
        Toggle(_text.Cursor, Now.CaptureCursor, on => Change(x => x with { CaptureCursor = on })));

    private Control Sound()
    {
        var gainText = Look.Text(Decibels(Now.MicrophoneGainDb), 12, Look.Quiet);
        gainText.Width = 52;
        gainText.TextAlignment = TextAlignment.Right;
        var gain = new Slider { Minimum = -20, Maximum = 30, Value = Now.MicrophoneGainDb, Width = 220, TickFrequency = 1, IsSnapToTickEnabled = true };
        Avalonia.Automation.AutomationProperties.SetName(gain, _text.Gain);
        gain.ValueChanged += (_, e) => { gainText.Text = Decibels(e.NewValue); Change(x => x with { MicrophoneGainDb = e.NewValue }); };

        return Section(_text.SecSound,
            Toggle(_text.GameSound, Now.GameAudio, on => Change(x => x with { GameAudio = on })),
            Toggle(_text.DiscordTrack, Now.ChatAudio, on => Change(x => x with { ChatAudio = on }), _text.DiscordHint),
            Toggle(_text.Microphone, Now.MicrophoneAudio, on => Change(x => x with { MicrophoneAudio = on })),
            Row(_text.Device, _controls.Devices()),
            Row(_text.Level, _controls.MeterRow()),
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
            if (Now.PushToTalkKey is { } key) commands.Children.Add(Look.Wrapped(_text.VoiceTalkNote(key)));
        }
        ShowCommands();
        return Section(_text.SecVoice,
            Toggle(_text.Voice, Now.VoiceEnabled, on => Change(x => x with { VoiceEnabled = on }), _text.VoiceHint),
            Row(_text.VoiceLanguage, Look.Choice([(UiLanguage.Auto, _text.Automatic), (UiLanguage.French, "Français"), (UiLanguage.English, "English")], Now.VoiceLanguage, l => { Change(x => x with { VoiceLanguage = l }); ShowCommands(); })),
            Row(_text.VoicePhrases, phrases, _text.VoicePhrasesHint),
            commands);
    }

    // Fluidité

    private readonly ContentControl _frames = new();

    private Control Smoothness()
    {
        ShowFrames();
        return Section(_text.Smoothness,
            Toggle(_text.MeasureFrames, Now.MeasureFrames, on => { Change(x => x with { MeasureFrames = on }); ShowFrames(); }, _text.MeasureFramesHint),
            _frames);
    }

    private void ShowFrames()
    {
        bool ready = _studio.Services.CanMeasureFrames;
        _frames.IsVisible = Now.MeasureFrames || ready && Now.FramesAllowed;
        if (ready) _frames.Content = Now.FramesAllowed ? Row(_text.FramesReady, Look.Button(_text.FramesForbid, () => AllowFrames(false))) : Look.Wrapped(_text.FramesReady);
        else
        {
            var allow = Look.Button(_text.FramesAllow, () => AllowFrames(true), "raised");
            allow.HorizontalAlignment = HorizontalAlignment.Left;
            _frames.Content = Look.Column(12, Look.Wrapped(Now.FramesAllowed ? _text.FramesLogOff : _text.FramesNeedRights, 13, Look.Ink), allow);
        }
    }

    private async void AllowFrames(bool allow)
    {
        if (!await _studio.Services.AllowFramesAsync(allow)) _window.Toast(_text.FramesRefused);
        else Change(x => x with { FramesAllowed = allow });
        ShowFrames();
    }

    // Recherche par la parole

    private readonly StackPanel _speech = new() { Spacing = 12 };

    private Control Speech()
    {
        _studio.Speech.Changed += ShowSpeech;
        ShowSpeech();
        return Section(_text.SecSpeech, _speech);
    }

    private void ShowSpeech()
    {
        var service = _studio.Speech;
        string size = _text.Size(service.DownloadBytes);
        _speech.Children.Clear();
        _speech.Children.Add(Look.Wrapped(_text.SpeechWhat, 13, Look.Ink));
        Control action;
        string state;
        switch (service.State)
        {
            case SpeechState.Absent:
                state = _text.SpeechAbsent(size);
                action = Look.Button(_text.SpeechInstall, InstallSpeech, "raised");
                break;
            case SpeechState.Installing:
                state = _text.SpeechStep(service.Installation.Step, (int)(service.Installation.Done * 100));
                action = Look.Button(_text.Cancel, service.CancelInstall, "raised");
                break;
            default:
                state = service.State switch
                {
                    SpeechState.Waiting => _text.SpeechWaiting(service.Pending),
                    SpeechState.Working => _text.ListeningTo(service.Pending),
                    _ => _text.SpeechReady,
                };
                action = Look.Button(_text.SpeechRemove, () => _window.Confirm(_text.SpeechRemoveQuestion, _text.Delete, RemoveSpeech));
                break;
        }
        _speech.Children.Add(Row(state, action));
        if (service.State == SpeechState.Installing)
            _speech.Children.Add(new ProgressBar { Minimum = 0, Maximum = 1, Value = service.Installation.Done, Height = 3, MinHeight = 3, Foreground = Look.Accent, Background = Look.Line });
        _speech.Children.Add(Look.Wrapped(_text.SpeechCost));
    }

    private async void InstallSpeech()
    {
        try
        {
            if (!await _studio.Speech.InstallAsync()) return;
            _window.Toast(_text.SpeechReady);
            _studio.Speech.Queue(ClipFile.Scan(_studio.ClipsFolder));
        }
        catch (Exception e) when (e is IOException or HttpRequestException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or SharpCompress.Common.SharpCompressException)
        {
            Log.Error("parole", "Installation du modèle impossible", e);
            _window.Toast(_text.Failed(e is HttpRequestException ? _text.NoConnection : e.Message));
        }
    }

    private void RemoveSpeech()
    {
        try { _studio.Speech.Remove(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("parole", "Suppression du modèle impossible", e);
            _window.Toast(_text.Failed(e.Message));
        }
    }

    // Jeux

    private Control Games()
    {
        var host = new StackPanel { Spacing = 8 };
        void Show()
        {
            host.Children.Clear();
            void Entry(string name, string detail, Func<Settings, Settings> remove)
            {
                var button = Look.Button(_text.RemovePart, () => { Change(remove); Show(); }, hint: $"{_text.RemovePart} {name}");
                var line = new DockPanel();
                DockPanel.SetDock(button, Dock.Right);
                line.Children.Add(button);
                line.Children.Add(Look.Column(1, Look.Text(name, 13), Look.Text(detail, 12, Look.Quiet)));
                host.Children.Add(line);
            }
            foreach (var game in Now.CustomGames)
                Entry(game.Name, _text.AddedGame(game.Exe), x => x with { CustomGames = [.. x.CustomGames.Where(g => g.Exe != game.Exe)] });
            foreach (string exe in Now.IgnoredGames)
                Entry(Path.GetFileNameWithoutExtension(exe), _text.IgnoredGame(exe), x => x with { IgnoredGames = [.. x.IgnoredGames.Where(g => g != exe)] });
            if (host.Children.Count == 0) host.Children.Add(Look.Wrapped(_text.NoGameChoice));
        }
        Show();
        return Section(_text.SecGames,
            Row(_text.MissingGame, Look.Button(_text.ChooseProgram, () => PickGame(Show), "raised"), _text.MissingGameHint),
            host,
            Toggle(_text.DesktopToo, Now.CaptureDesktop, on => Change(x => x with { CaptureDesktop = on }), _text.DesktopHint));
    }

    private async void PickGame(Action done)
    {
        var picked = await _window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = _text.MissingGame, FileTypeFilter = [new FilePickerFileType(_text.Programs) { Patterns = ["*.exe"] }],
        });
        if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } path) return;
        AddGame(Path.GetFileName(path));
        done();
    }

    internal void AddGame(string exe) => Change(x => x with
    {
        CustomGames = [.. x.CustomGames.Where(g => !g.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)), new CustomGame { Exe = exe, Name = Path.GetFileNameWithoutExtension(exe) }],
        IgnoredGames = [.. x.IgnoredGames.Where(g => !g.Equals(exe, StringComparison.OrdinalIgnoreCase))],
    });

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

    private Control Names()
    {
        var box = new TextBox { Width = 300, Text = string.Join(", ", Now.PrivateNames) };
        Avalonia.Automation.AutomationProperties.SetName(box, _text.PrivateNames);
        void Save() => Change(x => x with { PrivateNames = (box.Text ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) });
        box.LostFocus += (_, _) => Save();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Save(); };
        return box;
    }

    private Control PlayerName()
    {
        var box = new TextBox { Width = 300, Text = Now.PlayerName, MaxLength = 24 };
        Avalonia.Automation.AutomationProperties.SetName(box, _text.PlayerName);
        void Save() => Change(x => x with { PlayerName = box.Text });
        box.LostFocus += (_, _) => Save();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Save(); };
        return box;
    }

    private Control Sharing() => Section(_text.SecShare,
        Row(_text.PlayerName, PlayerName(), _text.PlayerNameHint),
        Row(_text.PrivateNames, Names(), _text.PrivateNamesHint),
        Row(_text.ShareSize, Look.Choice(new[] { 10, 25, 50, 100 }.Append(Now.ShareTargetMb).Distinct().Order().Select(m => (m, _text.Megabytes(m))), Now.ShareTargetMb, m => Change(x => x with { ShareTargetMb = m })), _text.ShareHint));

    private Control General() => Section(_text.SecGeneral,
        Row(_text.Language, Look.Choice([(UiLanguage.Auto, _text.Automatic), (UiLanguage.French, "Français"), (UiLanguage.English, "English")], Now.Language, l => { Change(x => x with { Language = l }); _window.ShowSettings(); })),
        Toggle(_text.StartWithWindows, Now.StartWithWindows, on => Change(x => x with { StartWithWindows = on })),
        Toggle(_text.AutoUpdate, Now.AutoUpdate, on => Change(x => x with { AutoUpdate = on })),
        Toggle(_text.Sounds, Now.Sound, on => Change(x => x with { Sound = on })),
        Toggle(_text.Overlay, Now.Overlay, on => Change(x => x with { Overlay = on })));

    private Control Help()
    {
        Button Ask(string label, Func<bool> send) => Look.Button(label, () => { if (!send()) _window.Toast(_text.AgentAbsent); }, "raised");
        return Section(_text.SecHelp,
            Row(_text.ExportLogs, Ask(_text.ExportLogsAction, _studio.Services.ExportLogs), _text.ExportLogsHint),
            Row(_text.Measure, Ask(_text.MeasureAction, _studio.Services.OpenMeasure), _text.MeasureHint),
            Row(_text.Guide, Look.Button(_text.GuideAction, _window.ShowWelcome, "raised")),
            Look.Text(_text.Version(_studio.Version), 12, Look.Quiet));
    }

    public void Dispose()
    {
        _studio.Speech.Changed -= ShowSpeech;
        _controls.Dispose();
    }
}
