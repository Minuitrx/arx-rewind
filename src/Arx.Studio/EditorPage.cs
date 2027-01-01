using System.Globalization;
using Arx.Core.Clips;
using Arx.Core.Config;
using Arx.Core.Editing;
using Arx.Core.Library;
using Arx.Core.Replay;
using Arx.Core.Util;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Arx.Studio;

/// <summary>Regarder, couper, assembler, habiller et partager un clip. L'aperçu montre le résultat exact.</summary>
internal sealed partial class EditorPage : DockPanel, IDisposable
{
    private readonly MainWindow _window;
    private readonly Studio _studio;
    private readonly UiText _text;
    private readonly ClipFile _file;
    private readonly string? _title;
    private readonly List<EditPart> _parts;
    private readonly Dictionary<AudioRole, double> _volumes = [];
    private readonly PreviewPlayer _player;
    private readonly Thumbnails _thumbnails;
    private readonly Timeline _timeline = new();
    private readonly Image _picture = new() { Stretch = Stretch.Uniform };
    private readonly ContentControl _playIcon = new();
    private readonly TextBlock _time = Look.Text("", 13);
    private readonly TextBlock _mode = Look.Text("", 12, Look.Quiet);
    private readonly WrapPanel _partList = new() { ItemSpacing = 6, LineSpacing = 6 };
    private readonly ContentControl _speedHost = new(), _soundHost = new(), _framingHost = new();
    private readonly CancellationTokenSource _closed = new();
    private readonly CancellationTokenSource _export = new();
    private int _selected;
    private double _position;
    private FrameShape _shape;
    private FrameFill _fill;
    private double _cropX = 0.5;
    private string _caption = "";
    private string? _overlay;
    private bool _exporting;
    private int _load;

    public EditorPage(MainWindow window, ClipFile file, MediaInfo media, double at = 0, string? title = null)
    {
        _window = window;
        _studio = window.Studio;
        _text = _studio.Text;
        _file = file;
        _title = title;
        _parts = [new EditPart { Path = file.Path, Media = media, In = 0, Out = media.Seconds }];
        _thumbnails = new Thumbnails(_studio.Tool, AppPaths.Thumbnails);
        _player = new PreviewPlayer(_studio.Tool, _studio.Services.OpenAudio);
        _player.Frame += bitmap =>
        {
            _picture.Source = bitmap;
            _picture.InvalidateVisual();
        };
        _player.Failed += errors => Log.Warn("aperçu", errors.Trim());
        _timeline.Seek += source => SeekTo(StartOf(_selected) + (source - _parts[_selected].In) / _parts[_selected].Speed);
        _timeline.Trimmed += Trim;
        _timeline.FramesTitle = _text.FrameTimes;
        _timeline.Milliseconds = _text.Milliseconds;
        _shieldView.Drawn += AddZone;

        Children.Add(Header());
        var side = SidePanel();
        SetDock(side, Dock.Right);
        Children.Add(side);
        var bottom = Bottom();
        SetDock(bottom, Dock.Bottom);
        Children.Add(bottom);
        Children.Add(new Border { Child = new Panel { Children = { _picture, _shieldView } }, Margin = new Thickness(24, 4, 20, 8), Background = Look.Raised, CornerRadius = new CornerRadius(8), ClipToBounds = true });
        Refresh();
        LoadPart();
        // Un peu avant la phrase trouvée, pour voir ce qui l'a provoquée.
        _position = Math.Clamp(at - 1, 0, Math.Max(0, media.Seconds - 0.1));
        _ = _player.ShowAsync(Project, _position);
        UpdateLabels();
        _studio.Speech.Changed += BuildSubtitles;
    }

    internal EditProject Project => new()
    {
        Parts = [.. _parts.Select(WithMasks).Select(WithWords).Select(WithAngles)], Volumes = new Dictionary<AudioRole, double>(_volumes), Shape = _shape, Fill = _fill, CropX = _cropX, SubtitleFolder = _subtitleFolder, Music = _music,
        Overlays = _overlay is null ? [] : [new EditOverlay(_overlay, 0, _parts.Sum(p => p.Seconds) + 1)],
    };

    internal PreviewPlayer Player => _player;
    internal double At => _position;

    // Mise en page

    private Control Header()
    {
        var notes = _studio.Library.Get(_file.Key);
        var back = Look.Button(Look.Row(8, Look.Icon(Icons.Back, 13), Look.Text(_text.Back)), _window.ShowLibrary);
        var name = Look.Text(_title ?? notes.Title ?? _file.Game, 15, weight: FontWeight.SemiBold);
        var date = Look.Text($"{_text.Day(_file.Date, DateTime.Now)}, {_file.Date:HH:mm}", 13, Look.Quiet);
        var actions = Look.Row(8, _mode,
            Look.Button(Look.Text(_text.CopyForDiscord(_studio.Current.ShareTargetMb)), Share, "raised"),
            Look.Button(Look.Text(_text.Export, 13, Look.Void, FontWeight.SemiBold), Export, "primary", _text.Export + " (Ctrl+E)"));
        _mode.Margin = new Thickness(0, 0, 8, 0);
        var head = new DockPanel { Margin = new Thickness(16, 6, 20, 8) };
        SetDock(actions, Dock.Right);
        head.Children.Add(actions);
        head.Children.Add(Look.Row(12, back, name, date));
        SetDock(head, Dock.Top);
        return head;
    }

    private Control Bottom()
    {
        var play = Look.Button(_playIcon, TogglePlay, "raised", _text.Play);
        play.Padding = new Thickness(11);
        play.CornerRadius = new CornerRadius(20);
        var tools = Look.Row(4,
            Look.Button(_text.MarkIn, () => Trim(SourcePosition, _parts[_selected].Out), hint: _text.MarkIn + " (I)"),
            Look.Button(_text.MarkOut, () => Trim(_parts[_selected].In, SourcePosition), hint: _text.MarkOut + " (O)"),
            Look.Button(_text.Split, Split, hint: _text.Split + " (S)"));
        var bar = new Panel { Margin = new Thickness(24, 0, 20, 6), Children = { Look.Row(14, play, _time), tools } };
        tools.HorizontalAlignment = HorizontalAlignment.Right;
        _timeline.Margin = new Thickness(10, 0, 6, 0);
        _partList.Margin = new Thickness(24, 8, 20, 18);
        return Look.Column(0, bar, _timeline, _partList);
    }

    private Control SidePanel()
    {
        var caption = new TextBox { PlaceholderText = _text.TextHint, MaxLength = 80 };
        caption.TextChanged += (_, _) => { _caption = caption.Text ?? ""; RenderCaption(); Changed(); };
        _smoothness = Section(_text.Smoothness, _framesHost);
        _smoothness.IsVisible = false;
        var content = Look.Column(22,
            _smoothness, Section(_text.Speed, _speedHost), Section(_text.Volume, _soundHost), Section(_text.Framing, _framingHost), Section(_text.Pov, _povHost), Section(_text.Music, _musicHost),
            Section(_text.TextLabel, Look.Column(6, caption, Look.Wrapped(_text.TextWhen))), Section(_text.Subtitles, _subtitleHost), Section(_text.Shield, _shieldHost));
        content.Margin = new Thickness(20, 8, 24, 24);
        return new Border { Width = 288, Child = new ScrollViewer { Content = content }, BorderBrush = Look.Line, BorderThickness = new Thickness(1, 0, 0, 0) };
    }

    private static Control Section(string title, Control content) => Look.Column(9, Look.Text(title, 13, weight: FontWeight.SemiBold), content);

    private void Refresh()
    {
        BuildParts();
        _speedHost.Content = Look.Choice<double>([(0.25, "×¼"), (0.5, "×½"), (1, "×1"), (1.5, _text.IsFrench ? "×1,5" : "×1.5"), (2, "×2")], _parts[_selected].Speed, speed =>
        {
            double source = SourcePosition;
            _parts[_selected] = _parts[_selected] with { Speed = speed };
            _position = StartOf(_selected) + (source - _parts[_selected].In) / speed;
            BuildParts();
            Changed();
        });
        BuildSound();
        BuildFraming();
        BuildMusic();
        UpdateLabels();
    }

    private void BuildSound()
    {
        var roles = _parts.SelectMany(p => p.Media.Audio).Select(a => a.Role).Distinct().ToList();
        if (roles.Count > 1) roles.Remove(AudioRole.Mix);
        if (roles.Count == 0)
        {
            _soundHost.Content = Look.Wrapped(_text.NoSound);
            return;
        }
        var column = Look.Column(4);
        foreach (var role in roles)
        {
            var value = Look.Text(Percent(_volumes.GetValueOrDefault(role, 1)), 12, Look.Quiet);
            var slider = new Slider { Minimum = 0, Maximum = 2, Value = _volumes.GetValueOrDefault(role, 1), TickFrequency = 0.05, IsSnapToTickEnabled = true };
            Avalonia.Automation.AutomationProperties.SetName(slider, _text.Role(role));
            slider.ValueChanged += (_, e) =>
            {
                _volumes[role] = e.NewValue;
                value.Text = Percent(e.NewValue);
                Changed(picture: false);
            };
            value.HorizontalAlignment = HorizontalAlignment.Right;
            column.Children.Add(Look.Column(-4, new Panel { Children = { Look.Text(_text.Role(role), 13), value } }, slider));
        }
        _soundHost.Content = column;
    }

    private string Percent(double value) => value < 0.001 ? (_text.IsFrench ? "coupé" : "muted") : $"{value * 100:0} %";

    private void BuildFraming()
    {
        var column = Look.Column(10, Look.Choice<FrameShape>([(FrameShape.Original, _text.ShapeOriginal), (FrameShape.Vertical, "9:16"), (FrameShape.Square, "1:1")], _shape, shape =>
        {
            _shape = shape;
            RenderCaption();
            BuildFraming();
            Changed();
        }));
        if (_shape != FrameShape.Original)
        {
            column.Children.Add(Look.Choice<FrameFill>([(FrameFill.Crop, _text.Fill), (FrameFill.Blur, _text.Blur)], _fill, fill => { _fill = fill; BuildFraming(); Changed(); }));
            if (_fill == FrameFill.Crop)
            {
                var slider = new Slider { Minimum = 0, Maximum = 1, Value = _cropX };
                Avalonia.Automation.AutomationProperties.SetName(slider, _text.Position);
                slider.ValueChanged += (_, e) => { _cropX = e.NewValue; Changed(); };
                column.Children.Add(Look.Column(-4, Look.Text(_text.Position, 12, Look.Quiet), slider));
            }
        }
        _framingHost.Content = column;
    }

    private void BuildParts()
    {
        _partList.Children.Clear();
        if (_parts.Count > 1)
        {
            for (int i = 0; i < _parts.Count; i++)
            {
                int index = i;
                var button = Look.Button($"{i + 1}  ·  {Seconds(_parts[i].Seconds)}{(_parts[i].Speed == 1 ? "" : "  " + SpeedName(_parts[i].Speed))}{CameraName(_parts[i])}", () => Select(index), "chip");
                button.Classes.Set("on", i == _selected);
                _partList.Children.Add(button);
            }
            _partList.Children.Add(Look.Button(_text.MoveLeft, MoveEarlier));
            _partList.Children.Add(Look.Button(_text.RemovePart, RemovePart));
        }
        _partList.Children.Add(Look.Button("+  " + _text.AddClip, AddClip));
        BuildPov();
        BuildShield();
        BuildSubtitles();
    }

    private string CameraName(EditPart part) => FriendsOf(part.Path) is not { Count: > 0 } friends ? "" : "  ·  " + part.View.Layout switch
    {
        ViewLayout.Split => _text.SplitScreen,
        ViewLayout.Inset => _text.Inset,
        _ => part.View.Main == 0 ? _text.You : friends[part.View.Main - 1].Name,
    };

    private string SpeedName(double speed) => speed switch { 0.25 => "×¼", 0.5 => "×½", 1.5 when _text.IsFrench => "×1,5", _ => "×" + speed.ToString("0.##", CultureInfo.InvariantCulture) };

    // Temps

    private double StartOf(int part) => _parts.Take(part).Sum(p => p.Seconds);
    private double SourcePosition => Math.Clamp(_parts[_selected].In + (_position - StartOf(_selected)) * _parts[_selected].Speed, _parts[_selected].In, _parts[_selected].Out);
    private string Seconds(double value) => value.ToString("0.0", CultureInfo.InvariantCulture).Replace('.', _text.IsFrench ? ',' : '.') + " s";

    private void UpdateLabels()
    {
        double total = _parts.Sum(p => p.Seconds);
        static string Clock(double s) => $"{(int)s / 60}:{(int)s % 60:00}.{(int)(s * 10) % 10}";
        _time.Text = $"{Clock(_position)}  /  {Clock(total)}";
        _playIcon.Content = Look.Icon(_player.IsPlaying ? Icons.Pause : Icons.Play, 13, filled: true);
        _mode.Text = Project.CanCopy ? _text.Lossless : _text.Reencoded;
        _timeline.Show(_parts[_selected]);
        _timeline.SetHead(SourcePosition);
        ShowZones();
    }

    private void Changed(bool picture = true)
    {
        _player.Stop();
        _position = Math.Clamp(_position, 0, _parts.Sum(p => p.Seconds));
        UpdateLabels();
        if (picture) _ = _player.ShowAsync(Project, _position);
    }

    internal void SeekTo(double position)
    {
        _position = position;
        FollowPart();
        Changed();
    }

    private void FollowPart()
    {
        double at = 0;
        for (int i = 0; i < _parts.Count; i++)
        {
            at += _parts[i].Seconds;
            if (_position > at + 0.001 && i < _parts.Count - 1) continue;
            if (i == _selected) return;
            _selected = i;
            Refresh();
            LoadPart();
            return;
        }
    }

    internal void Trim(double start, double end)
    {
        var part = _parts[_selected];
        start = Math.Clamp(start, 0, part.Media.Seconds);
        end = Math.Clamp(end, 0, part.Media.Seconds);
        if (end - start < 0.2) return;
        bool movedEnd = Math.Abs(end - part.Out) > 0.001;
        _parts[_selected] = part with { In = start, Out = end };
        _position = StartOf(_selected) + (movedEnd ? Math.Max(0, _parts[_selected].Seconds - 0.04) : 0);
        BuildParts();
        Changed();
    }

    internal void Split()
    {
        double at = SourcePosition;
        var part = _parts[_selected];
        if (at - part.In < 0.2 || part.Out - at < 0.2) return;
        _parts[_selected] = part with { Out = at };
        _parts.Insert(_selected + 1, part with { In = at });
        Refresh();
        Changed();
    }

    private void Select(int index)
    {
        _selected = index;
        _position = StartOf(index);
        Refresh();
        LoadPart();
        Changed();
    }

    private void RemovePart()
    {
        if (_parts.Count < 2) return;
        _parts.RemoveAt(_selected);
        Select(Math.Min(_selected, _parts.Count - 1));
    }

    private void MoveEarlier()
    {
        if (_selected == 0) return;
        (_parts[_selected - 1], _parts[_selected]) = (_parts[_selected], _parts[_selected - 1]);
        Select(_selected - 1);
    }

    private void AddClip()
    {
        var list = Look.Column(2);
        foreach (var file in ClipFile.Scan(_studio.ClipsFolder).Where(f => f.Kind != CaptureKind.Screenshot).Take(60))
        {
            var button = Look.Button(Look.Column(1, Look.Text(_studio.Library.Get(file.Key).Title ?? file.Game, 13), Look.Text($"{_text.Day(file.Date, DateTime.Now)}, {file.Date:HH:mm}", 12, Look.Quiet)), () => Append(file));
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            list.Children.Add(button);
        }
        var cancel = Look.Button(_text.Cancel, _window.CloseSheet, "raised");
        cancel.HorizontalAlignment = HorizontalAlignment.Right;
        _window.ShowSheet(Look.Column(14, Look.Text(_text.ChooseClip, 15, weight: FontWeight.SemiBold), new ScrollViewer { Content = list, MaxHeight = 380 }, cancel));
    }

    internal async void Append(ClipFile file)
    {
        _window.CloseSheet();
        try
        {
            var media = await _studio.Tool.ProbeAsync(file.Path);
            _parts.Add(new EditPart { Path = file.Path, Media = media, In = 0, Out = media.Seconds });
            Select(_parts.Count - 1);
        }
        catch (Exception e)
        {
            Log.Error("éditeur", $"Ajout impossible : {file.Path}", e);
            _window.Toast(_text.Unreadable);
        }
    }

    private async void LoadPart()
    {
        int load = ++_load;
        var part = _parts[_selected];
        _timeline.SetWave([]);
        LoadFrames(part);
        _timeline.SetMarks(ClipFile.FromPath(part.Path) is { } source ? new MarkStore(AppPaths.Marks).For(source.Key) : []);
        try
        {
            if (ClipFile.FromPath(part.Path) is { } file && await _thumbnails.LoadAsync(file, _closed.Token) is { } strip)
            {
                if (load == _load && !_closed.IsCancellationRequested) _timeline.SetStrip(strip);
                else strip.Image.Dispose();
            }
            if (part.Media.Audio.Length == 0 || load != _load) return;
            float[] wave = await Task.Run(() => _studio.Tool.WaveformAsync(part.Path, 0, 800, part.Media.Seconds, _closed.Token), _closed.Token);
            if (load == _load) _timeline.SetWave(wave);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException) { }
    }

    // Texte

    private void RenderCaption()
    {
        if (string.IsNullOrWhiteSpace(_caption))
        {
            _overlay = null;
            return;
        }
        var (width, height) = Project.OutputSize;
        using var image = new RenderTargetBitmap(new PixelSize(width, height));
        double size = Math.Min(width, height) * 0.075;
        var text = new FormattedText(_caption.Trim(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Parse("fonts:Inter#Inter, $Default"), FontStyle.Normal, FontWeight.Bold), size, Brushes.White)
        {
            MaxTextWidth = width * 0.88, TextAlignment = TextAlignment.Center, MaxLineCount = 3,
        };
        var origin = new Point(width * 0.06, height * 0.9 - text.Height);
        using (var draw = image.CreateDrawingContext())
            if (text.BuildGeometry(origin) is { } shape)
            {
                draw.DrawGeometry(null, new Pen(Brushes.Black, size * 0.16, lineJoin: PenLineJoin.Round), shape);
                draw.DrawGeometry(Brushes.White, null, shape);
            }
        Directory.CreateDirectory(AppPaths.Work);
        string path = Path.Combine(AppPaths.Work, $"texte-{Guid.NewGuid():N}.png");
        using (var file = File.Create(path)) image.Save(file, new PngBitmapEncoderOptions());
        _overlay = path;
    }

    // Lecture

    internal void TogglePlay()
    {
        if (_player.IsPlaying)
        {
            _player.Stop();
            Changed();
            return;
        }
        _player.Play(Project, _position);
        UpdateLabels();
        TopLevel.GetTopLevel(this)?.RequestAnimationFrame(OnScreenRefresh);
    }

    private void OnScreenRefresh(TimeSpan _)
    {
        if (!_player.IsPlaying) return;
        bool playing = _player.Tick();
        _position = _player.Position;
        FollowPart();
        UpdateLabels();
        if (playing) TopLevel.GetTopLevel(this)?.RequestAnimationFrame(OnScreenRefresh);
    }

    public void HandleKey(KeyEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox) return;
        double frame = 1 / Math.Max(1, _parts[_selected].Media.Fps), step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 1 : frame;
        switch (e.Key)
        {
            case Key.Space: TogglePlay(); break;
            case Key.E when e.KeyModifiers == KeyModifiers.Control: Export(); break;
            case Key.I: Trim(SourcePosition, _parts[_selected].Out); break;
            case Key.O: Trim(_parts[_selected].In, SourcePosition); break;
            case Key.S: Split(); break;
            case Key.Left: SeekTo(Math.Max(0, _position - step)); break;
            case Key.Right: SeekTo(_position + step); break;
            case Key.Home: SeekTo(0); break;
            case Key.Delete: RemovePart(); break;
            case Key.Escape: _window.ShowLibrary(); break;
            default: return;
        }
        e.Handled = true;
    }

    // Export

    private async void Share()
    {
        if (_exporting || _scanning || _syncing || AskAboutZones(Share)) return;
        _exporting = true;
        _player.Stop();
        UpdateLabels();
        await _window.CopySmallAsync(Project, ClipNaming.Sanitize(_studio.Library.Get(_file.Key).Title ?? _file.Name));
        _exporting = false;
    }

    private async void Export()
    {
        if (_exporting || _scanning || _syncing || AskAboutZones(Export)) return;
        _exporting = true;
        _player.Stop();
        UpdateLabels();
        try
        {
            string target = ClipNaming.BuildEditedPath(Path.GetDirectoryName(_file.Path)!, _file.Game, _file.Date);
            _window.Progress(_text.Exporting(0));
            var result = await new Exporter(_studio.Tool).RunAsync(Project, target, new ExportSettings(),
                new Progress<double>(p => { if (_exporting) _window.Progress(_text.Exporting((int)(p * 100))); }), _export.Token);
            _exporting = false;
            Log.Info("export", $"{result.Path} : {result.Bytes / 1e6:0.0} Mo en {result.Elapsed.TotalSeconds:0.0} s ({(result.Copied ? "recopie" : result.Encoder)})");
            _window.Toast(result.Copied ? _text.ExportedCopy(_text.Size(result.Bytes)) : _text.Exported(_text.Size(result.Bytes)));
        }
        catch (OperationCanceledException)
        {
            _window.Toast(_text.Cancel);
        }
        catch (Exception e)
        {
            Log.Error("export", "Export impossible", e);
            _window.Toast(_text.Failed(e is InvalidOperationException or ArgumentException ? e.Message : _text.Unreadable));
        }
        finally
        {
            _exporting = false;
        }
    }

    public void Dispose()
    {
        _studio.Speech.Changed -= BuildSubtitles;
        _closed.Cancel();
        _export.Cancel();
        _player.Dispose();
    }
}
