using Arx.Core.Config;
using Arx.Core.Editing;
using Arx.Core.Library;
using Arx.Core.Replay;
using Arx.Core.Speech;
using Arx.Core.Util;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform;

namespace Arx.Studio;

/// <summary>Sous-titres : ce qui a été dit, affiché mot à mot dans la vidéo.</summary>
internal sealed partial class EditorPage
{
    private readonly ContentControl _subtitleHost = new();
    private AudioRole[] _subtitles = [];
    private string? _subtitleFolder;

    private Transcript? TranscriptOf(string path) => _studio.Speech.Transcripts.Get(ClipFile.KeyOf(path));

    private EditPart WithWords(EditPart part) =>
        _subtitles.Length == 0 || TranscriptOf(part.Path) is not { } said ? part : part with { Words = [.. said.Words.Where(w => _subtitles.Contains(w.Role))] };

    private void BuildSubtitles()
    {
        var paths = _parts.Select(p => p.Path).Distinct().ToList();
        var missing = paths.Where(p => TranscriptOf(p) is null).Select(ClipFile.FromPath).OfType<ClipFile>().ToList();
        var roles = paths.Select(TranscriptOf).OfType<Transcript>().SelectMany(t => t.Words).Select(w => w.Role).Distinct().Order().ToArray();
        var column = Look.Column(8);
        if (roles.Length > 0)
        {
            var options = new List<(int, string)> { (0, _text.SubtitlesNone) };
            if (roles.Length == 1) options.Add((99, _text.SubtitlesShow));
            else
            {
                options.AddRange(roles.Select(r => ((int)r, _text.Speaker(r))));
                options.Add((99, _text.SubtitlesAll));
            }
            int now = _subtitles.Length == 0 ? 0 : _subtitles.Length == roles.Length ? 99 : (int)_subtitles[0];
            column.Children.Add(Look.Choice(options, now, value =>
            {
                _subtitles = value == 0 ? [] : value == 99 ? roles : [(AudioRole)value];
                if (_subtitles.Length > 0) _subtitleFolder ??= PrepareSubtitles();
                Changed();
            }));
            column.Children.Add(Look.Button(_text.FixWords, FixWords));
        }
        else if (missing.Count == 0) column.Children.Add(Look.Wrapped(_text.NothingSaid));

        if (missing.Count > 0)
        {
            if (_studio.Speech.State is SpeechState.Absent or SpeechState.Installing) column.Children.Add(Look.Column(8, Look.Wrapped(_text.SubtitlesNeedModel), Look.Button(_text.OpenSpeechSettings, () => _window.ShowSettings(_text.SecSpeech), "raised")));
            else if (_studio.Speech.State is SpeechState.Working or SpeechState.Waiting) column.Children.Add(Look.Wrapped(_studio.Speech.State == SpeechState.Waiting ? _text.GameFirst : _text.Listening));
            else column.Children.Add(Look.Button(_text.TranscribeNow, () => { foreach (var file in missing) _studio.Speech.First(file); }, "raised"));
        }
        foreach (var child in column.Children) child.HorizontalAlignment = HorizontalAlignment.Left;
        _subtitleHost.Content = column;
    }

    /// <summary>libass lit la police dans un dossier : celle de l'interface y est copiée.</summary>
    private static string PrepareSubtitles()
    {
        string folder = AppPaths.Subtitles, font = Path.Combine(folder, "Inter-Bold.ttf");
        Directory.CreateDirectory(folder);
        foreach (string old in Directory.EnumerateFiles(folder, "*.ass"))
            try { File.Delete(old); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Debug("sous-titres", e.Message); }
        if (File.Exists(font)) return folder;
        using var source = AssetLoader.Open(new Uri("avares://Avalonia.Fonts.Inter/Assets/Inter-Bold.ttf"));
        using var target = File.Create(font);
        source.CopyTo(target);
        return folder;
    }

    /// <summary>Aucune transcription n'est parfaite : chaque phrase se corrige à la main.</summary>
    private void FixWords()
    {
        var part = _parts[_selected];
        if (ClipFile.FromPath(part.Path) is not { } file || _studio.Speech.Transcripts.Get(file.Key) is not { } said) return;
        var rows = new List<(SpokenWord[] Words, TextBox Box)>();
        var list = Look.Column(8);
        foreach (var words in TranscriptEdit.Phrases(said))
        {
            var box = new TextBox { Text = string.Join(' ', words.Select(w => w.Text)), HorizontalAlignment = HorizontalAlignment.Stretch };
            rows.Add((words, box));
            list.Children.Add(Look.Column(3, Look.Text($"{Clock(words[0].Start)} · {_text.Speaker(words[0].Role)}", 12, Look.Quiet), box));
        }
        void Save()
        {
            _studio.Speech.Transcripts.Save(file.Key, new Transcript { Words = [.. rows.SelectMany(r => TranscriptEdit.Replace(r.Words, r.Box.Text ?? "")).OrderBy(w => w.Start)] });
            _window.CloseSheet();
            BuildSubtitles();
            Changed();
        }
        var buttons = Look.Row(8, Look.Button(_text.Cancel, _window.CloseSheet, "raised"), Look.Button(_text.Save, Save, "primary"));
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        list.Margin = new Thickness(0, 0, 14, 0);
        _window.ShowSheet(Look.Column(16, Look.Text(_text.FixWords, 15), new ScrollViewer { Content = list, MaxHeight = 380 }, buttons), 560);
    }

    private static string Clock(double at) => TimeSpan.FromSeconds(at).ToString(at >= 3600 ? @"h\:mm\:ss" : @"m\:ss");
}
