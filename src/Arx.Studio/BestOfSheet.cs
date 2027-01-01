using Arx.Core.BestOf;
using Arx.Core.Config;
using Arx.Core.Library;
using Arx.Core.Util;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace Arx.Studio;

/// <summary>Demande la durée et la musique, prépare le best-of, puis ouvre l'éditeur dessus.</summary>
internal static class BestOfSheet
{
    private static readonly int[] Lengths = [20, 30, 60, 90];
    private static int s_length = 30;

    public static void Show(MainWindow window, Session session)
    {
        var studio = window.Studio;
        var text = studio.Text;
        string? music = studio.Current.BestOfMusic is { } last && File.Exists(last) ? last : null;
        var musicHost = new ContentControl();
        void ShowMusic()
        {
            var name = Look.Text(music is null ? text.NoMusic : Path.GetFileNameWithoutExtension(music), 13, music is null ? Look.Quiet : Look.Ink);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.MaxWidth = 230;
            var row = Look.Row(4, name, Look.Button(music is null ? text.ChooseMusic : text.Change, async () =>
            {
                if (await window.PickMusicAsync() is { } picked) { music = picked; ShowMusic(); }
            }, music is null ? "raised" : ""));
            if (music is not null) row.Children.Add(Look.Button(text.NoMusic, () => { music = null; ShowMusic(); }));
            musicHost.Content = row;
        }
        ShowMusic();
        var buttons = Look.Row(8, Look.Button(text.Cancel, window.CloseSheet, "raised"), Look.Button(text.CreateBestOf, () => { window.CloseSheet(); _ = MakeAsync(window, session, music, s_length); }, "primary"));
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        window.ShowSheet(Look.Column(18,
            Look.Column(4, Look.Text(text.BestOf, 17, weight: FontWeight.SemiBold), Look.Wrapped(text.SessionDetail(session.Clips.Count, text.Day(session.Start, DateTime.Now), session.Start, session.End), 13)),
            Look.Column(6, Look.Text(text.Length, 13), Look.Choice(Lengths.Select(l => (l, $"{l} s")), s_length, l => s_length = l)),
            Look.Column(6, Look.Text(text.Music, 13), musicHost, Look.Wrapped(text.MusicNote)),
            buttons), 480);
    }

    internal static async Task MakeAsync(MainWindow window, Session session, string? music, int seconds)
    {
        var studio = window.Studio;
        var text = studio.Text;
        if (studio.Services.GameRunning)
        {
            window.Toast(text.GameFirst);
            return;
        }
        bool working = true;
        try
        {
            window.Progress(text.MakingBestOf(0));
            var reader = new BestOfReader(studio.Tool, studio.Library, new MarkStore(AppPaths.Marks));
            var result = await reader.RunAsync(session, music, seconds, new Progress<double>(p => { if (working) window.Progress(text.MakingBestOf((int)(p * 100))); }));
            working = false;
            if (result.Plan.Shots.Count == 0)
            {
                window.Toast(text.NothingForBestOf);
                return;
            }
            studio.Change(s => s with { BestOfMusic = music, BestOfSeen = session.End });
            double length = music is null ? 0 : await studio.Tool.SoundSecondsAsync(music);
            var first = ClipFile.FromPath(result.Plan.Shots[0].Moment.Clip.Path)!;
            window.OpenBestOf(first, result, music, length);
            window.Toast(music is not null && result.Rhythm is null ? text.NoRhythm : text.BestOfReady(result.Plan.Shots.Count));
        }
        catch (Exception e)
        {
            working = false;
            Log.Error("best-of", "Best-of impossible", e);
            window.Toast(music is null ? text.Failed(text.Unreadable) : text.MusicUnreadable);
        }
    }
}
