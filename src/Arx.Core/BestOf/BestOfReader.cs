using System.Diagnostics;
using Arx.Core.Clips;
using Arx.Core.Library;
using Arx.Core.Pov;
using Arx.Core.Replay;
using Arx.Core.Util;

namespace Arx.Core.BestOf;

/// <summary>Une soirée de jeu : des clips qui se suivent sans longue pause.</summary>
public sealed record Session(IReadOnlyList<ClipFile> Clips)
{
    public DateTime Start => Clips[^1].Date;
    public DateTime End => Clips[0].Date;

    public static readonly TimeSpan Pause = TimeSpan.FromHours(3);

    /// <summary>La dernière session. Les captures et les montages n'y comptent pas.</summary>
    public static Session? Last(IEnumerable<ClipFile> files)
    {
        var clips = new List<ClipFile>();
        foreach (var file in files.Where(f => f.Kind != CaptureKind.Screenshot && !f.Edited).OrderByDescending(f => f.Date))
        {
            if (clips.Count > 0 && clips[^1].Date - file.Date > Pause) break;
            clips.Add(file);
        }
        return clips.Count == 0 ? null : new Session(clips);
    }
}

/// <summary>Écoute les clips et la musique, puis propose un montage.</summary>
public sealed class BestOfReader(FFmpegTool tool, LibraryStore library, MarkStore marks)
{
    public sealed record Result(BestOfPlan Plan, Rhythm? Rhythm);

    public async Task<Result> RunAsync(Session session, string? music, double target, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var clock = Stopwatch.StartNew();
        int done = 0, steps = session.Clips.Count + (music is null ? 0 : 1);
        void Advance() => progress?.Report((double)Interlocked.Increment(ref done) / steps);

        // Quelques clips à la fois : le PC reste utilisable.
        using var gate = new SemaphoreSlim(Math.Clamp(Environment.ProcessorCount / 4, 1, 4));
        var stories = await Task.WhenAll(session.Clips.Select(async file =>
        {
            await gate.WaitAsync(cancel);
            try { return await ReadAsync(file, cancel); }
            catch (Exception e) when (e is ToolException or InvalidDataException or IOException)
            {
                Log.Warn("best-of", $"{file.Name} ignoré : {e.Message}");
                return null;
            }
            finally { gate.Release(); Advance(); }
        }));
        Rhythm? rhythm = null;
        if (music is not null)
        {
            double seconds = Math.Min(600, await tool.SoundSecondsAsync(music, cancel));
            float[] sound = await new PovSync(tool).SamplesAsync(music, 0, 0, seconds, cancel);
            rhythm = await Task.Run(() => Rhythm.Find(sound), cancel);
            Advance();
        }
        var moments = Highlights.Find([.. stories.OfType<ClipStory>()]);
        var plan = BestOfPlanner.Build(moments, rhythm, target);
        Log.Info("best-of", $"{session.Clips.Count} clips, {moments.Count} moments, {plan.Shots.Count} plans, {plan.Seconds:0.0} s, {(rhythm is null ? "sans rythme" : $"{rhythm.Tempo:0.0} temps par minute")}, en {clock.Elapsed.TotalSeconds:0.0} s");
        return new Result(plan, rhythm);
    }

    private async Task<ClipStory> ReadAsync(ClipFile file, CancellationToken cancel)
    {
        var media = await tool.ProbeAsync(file.Path, cancel);
        (AudioRole Role, float Weight)[] roles = media.Audio.Any(t => t.Role != AudioRole.Mix)
            ? [(AudioRole.Microphone, 0.5f), (AudioRole.Chat, 0.25f), (AudioRole.Game, 0.25f)] : [(AudioRole.Mix, 1)];
        var activity = new float[(int)Math.Ceiling(media.Seconds / Highlights.Step)];
        double loudest = 0;
        foreach (var (role, weight) in roles)
        {
            if (media.Audio.FirstOrDefault(t => t.Role == role) is not { } track) continue;
            float[] levels = await tool.LevelsAsync(file.Path, track.Index, Highlights.Step, cancel);
            if (role is AudioRole.Microphone or AudioRole.Mix && levels.Length > 0) loudest = levels.Max();
            levels = PovDirector.Spread(levels);
            for (int i = 0; i < Math.Min(levels.Length, activity.Length); i++) activity[i] += levels[i] * weight;
        }
        return new ClipStory
        {
            Path = file.Path, Media = media, Date = file.Date, Activity = activity, Loudest = loudest,
            Marks = marks.For(file.Key), Favorite = library.Get(file.Key).Favorite, Recording = file.Kind == CaptureKind.Recording,
        };
    }
}
