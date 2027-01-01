using Arx.Core.BestOf;
using Arx.Core.Editing;
using Arx.Core.Pov;
using Arx.Core.Util;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace Arx.Studio;

/// <summary>La musique du montage : volume, départ, et coupes posées sur ses temps.</summary>
internal sealed partial class EditorPage
{
    private readonly ContentControl _musicHost = new();
    private EditMusic? _music;
    private Rhythm? _rhythm;
    private double _musicSeconds;

    /// <summary>Remplace le montage par une proposition. Tout y reste modifiable.</summary>
    public void Load(BestOfReader.Result result, string? music, double musicSeconds)
    {
        _parts.Clear();
        _parts.AddRange(result.Plan.Shots.Select(s => new EditPart { Path = s.Moment.Clip.Path, Media = s.Moment.Clip.Media, In = s.In, Out = s.Out }));
        _rhythm = result.Rhythm;
        _musicSeconds = musicSeconds;
        _music = music is null ? null : new EditMusic(music, result.Plan.MusicStart, 0.6);
        Select(0);
    }

    private void BuildMusic()
    {
        var column = Look.Column(6);
        if (_music is null) column.Children.Add(Look.Button(_text.AddMusic, PickMusic, "raised"));
        else
        {
            var name = Look.Text(Path.GetFileNameWithoutExtension(_music.Path), 13);
            name.HorizontalAlignment = HorizontalAlignment.Left;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.MaxWidth = 230;
            column.Children.Add(name);
            column.Children.Add(MusicSlider(_text.Volume, 0, 1.5, _music.Volume, Percent, value => _music = _music with { Volume = value }));
            double last = Math.Max(0, _musicSeconds - 5);
            column.Children.Add(MusicSlider(_text.MusicStart, 0, last, _music.Start, Clock, value => _music = _music with { Start = NearBar(value) }));
            if (_rhythm is not null) column.Children.Add(Look.Button(_text.SnapCuts, SnapCuts, hint: _text.SnapCutsHint));
            column.Children.Add(Look.Row(0, Look.Button(_text.Change, PickMusic), Look.Button(_text.Remove, () => { _music = null; _rhythm = null; BuildMusic(); Changed(picture: false); }, hint: $"{_text.Remove} : {_text.Music}")));
        }
        foreach (var child in column.Children.OfType<Button>()) child.HorizontalAlignment = HorizontalAlignment.Left;
        _musicHost.Content = column;
    }

    private Control MusicSlider(string label, double from, double to, double now, Func<double, string> show, Action<double> change)
    {
        var value = Look.Text(show(now), 12, Look.Quiet);
        value.HorizontalAlignment = HorizontalAlignment.Right;
        var slider = new Slider { Minimum = from, Maximum = Math.Max(from + 0.01, to), Value = now };
        Avalonia.Automation.AutomationProperties.SetName(slider, $"{_text.Music} : {label}");
        slider.ValueChanged += (_, e) =>
        {
            change(e.NewValue);
            value.Text = show(e.NewValue);
            Changed(picture: false);
        };
        return Look.Column(-4, new Panel { Children = { Look.Text(label, 13), value } }, slider);
    }

    /// <summary>Partir d'un début de mesure garde les coupes sur les temps.</summary>
    private double NearBar(double at)
    {
        if (_rhythm is null) return at;
        var bars = _rhythm.Beats.Where((_, i) => i % 4 == _rhythm.FirstBar).ToList();
        return bars.Count == 0 ? at : bars.MinBy(b => Math.Abs(b - at));
    }

    internal void SnapCuts()
    {
        if (_music is null || _rhythm is null) return;
        var snapped = BestOfPlanner.Snap(_parts, _rhythm, _music.Start);
        _parts.Clear();
        _parts.AddRange(snapped);
        Refresh();
        Changed();
    }

    private async void PickMusic()
    {
        if (await _window.PickMusicAsync() is { } path) await SetMusicAsync(path);
    }

    internal async Task SetMusicAsync(string path)
    {
        try
        {
            double seconds = await _studio.Tool.SoundSecondsAsync(path, _closed.Token);
            float[] sound = await new PovSync(_studio.Tool).SamplesAsync(path, 0, 0, Math.Min(600, seconds), _closed.Token);
            _rhythm = await Task.Run(() => Rhythm.Find(sound), _closed.Token);
            _musicSeconds = seconds;
            _music = new EditMusic(path, NearBar(0), _music?.Volume ?? 0.6);
            BuildMusic();
            Changed(picture: false);
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Log.Error("musique", $"Musique illisible : {path}", e);
            _window.Toast(_text.MusicUnreadable);
        }
    }
}
