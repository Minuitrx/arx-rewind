using Arx.Core.Config;
using Arx.Core.Editing;
using Arx.Core.Frames;
using Arx.Core.Library;
using Avalonia.Controls;
using Avalonia.Layout;

namespace Arx.Studio;

/// <summary>La fluidité mesurée en jeu : trois chiffres, et la liste des freezes pour y aller d'un clic.</summary>
internal sealed partial class EditorPage
{
    private const int ListedFreezes = 6;
    private readonly ContentControl _framesHost = new();
    private Control? _smoothness;

    private void LoadFrames(EditPart part)
    {
        var track = new FrameStore(AppPaths.Frames).Get(ClipFile.KeyOf(part.Path));
        _timeline.SetFrames(track);
        _smoothness!.IsVisible = track is not null;
        if (track is null) return;
        var column = Look.Column(5, Figure(_text.AverageFps, $"{track.Average:0} FPS"), Figure(_text.LowFps, $"{track.Low:0} FPS", _text.LowFpsHint), Figure(_text.WorstFrame, _text.Milliseconds(track.Worst)));
        if (track.Freezes.Count == 0) column.Children.Add(Look.Wrapped(_text.NoFreeze));
        else
        {
            var title = Look.Wrapped(_text.FreezeCount(track.Freezes.Count), 13, Look.Ink);
            title.Margin = new Avalonia.Thickness(0, 6, 0, 0);
            column.Children.Add(title);
            foreach (var freeze in track.Freezes.OrderByDescending(f => f.Milliseconds).Take(ListedFreezes).OrderBy(f => f.Start))
            {
                var jump = Look.Button(Look.Text($"{Clock(freeze.Start)}   {_text.Milliseconds(freeze.Milliseconds)}", 13), () => SeekSource(freeze.Start - 0.5), "raised", _text.GoToFreeze);
                jump.HorizontalAlignment = HorizontalAlignment.Left;
                column.Children.Add(jump);
            }
        }
        _framesHost.Content = column;
    }

    private static Panel Figure(string label, string value, string? hint = null)
    {
        var right = Look.Text(value, 13);
        right.HorizontalAlignment = HorizontalAlignment.Right;
        var row = new Panel { Background = Avalonia.Media.Brushes.Transparent, Children = { Look.Text(label, 13, Look.Quiet), right } };
        if (hint is not null) ToolTip.SetTip(row, hint);
        return row;
    }

    /// <summary>Va à un instant du fichier, ou au plus près si la coupe l'a retiré.</summary>
    internal void SeekSource(double source)
    {
        var part = _parts[_selected];
        SeekTo(StartOf(_selected) + (Math.Clamp(source, part.In, part.Out) - part.In) / part.Speed);
    }
}
