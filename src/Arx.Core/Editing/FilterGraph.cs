using System.Security.Cryptography;
using System.Text;
using Arx.Core.Library;
using Arx.Core.Replay;

namespace Arx.Core.Editing;

/// <summary>Traduit un montage en graphe FFmpeg, pour l'aperçu comme pour l'export.</summary>
public static class FilterGraph
{
    public sealed record Result(IReadOnlyList<string> Inputs, string Graph, bool HasVideo, bool HasAudio, string? Folder = null);

    /// <param name="width">Largeur de sortie voulue ; l'aperçu travaille en petit.</param>
    /// <param name="from">Début de lecture dans le montage, en secondes.</param>
    public static Result Build(EditProject project, int width, int height, double fps, bool video, bool audio, double from = 0)
    {
        project.Validated();
        var inputs = new List<string>();
        var graph = new StringBuilder();
        var joined = new StringBuilder();
        int count = 0, input = 0;
        double at = 0;
        foreach (var original in project.Parts)
        {
            double partStart = at;
            at += original.Seconds;
            var part = original;
            if (from >= at - 0.001) continue;
            if (from > partStart) part = original with { In = original.In + (from - partStart) * original.Speed };
            if (part.Out - part.In < 0.02) continue;

            int own = input;
            // Le son vient toujours du clip principal : il contient déjà la voix des amis.
            if (audio || part.Visible.Contains(0))
            {
                inputs.AddRange(["-ss", FFmpegTool.Number(part.In), "-t", FFmpegTool.Number(part.Out - part.In), "-i", part.Path]);
                input++;
            }
            if (video)
            {
                var sources = new Dictionary<int, Source>();
                foreach (int camera in part.Visible)
                {
                    if (camera == 0)
                    {
                        sources[0] = new Source(own, part.Media, part.ActiveMasks, part.In, 0, 0);
                        continue;
                    }
                    var angle = part.Angles[camera - 1];
                    double start = part.In + angle.Offset, end = part.Out + angle.Offset, first = Math.Max(0, start), stop = Math.Min(end, angle.Media.Seconds);
                    inputs.AddRange(["-ss", FFmpegTool.Number(first), "-t", FFmpegTool.Number(stop - first), "-i", angle.Path]);
                    sources[camera] = new Source(input++, angle.Media, angle.Masks.Where(m => m.Start < stop && m.End > first), first, (first - start) / part.Speed, (end - stop) / part.Speed);
                }
                graph.Append(VideoChain(project, part, sources, count, width, height, fps)).Append(';');
                joined.Append($"[v{count}]");
            }
            if (audio)
            {
                graph.Append(AudioChain(project, part, own, count)).Append(';');
                joined.Append($"[a{count}]");
            }
            count++;
        }
        if (count == 0) throw new ArgumentOutOfRangeException(nameof(from), "Position après la fin du montage.");

        bool subtitles = video && project.HasSubtitles;
        string last = subtitles ? "plain" : "video";
        string afterJoin = project.Overlays.Count > 0 && video ? "joined" : last;
        graph.Append($"{joined}concat=n={count}:v={(video ? 1 : 0)}:a={(audio ? 1 : 0)}");
        if (video) graph.Append($"[{afterJoin}]");
        if (audio) graph.Append(project.Music is null ? "[audio]" : "[clips]");
        if (audio && project.Music is { } music)
        {
            // La musique s'éteint avec le montage, au lieu d'être coupée net.
            double left = project.Seconds - from, fade = Math.Min(1.5, project.Seconds / 4);
            inputs.AddRange(["-ss", FFmpegTool.Number(music.Start + from), "-t", FFmpegTool.Number(left), "-i", music.Path]);
            graph.Append($";[{input++}:a:0]asetpts=PTS-STARTPTS,aformat=sample_rates=48000:channel_layouts=stereo:sample_fmts=fltp,volume={FFmpegTool.Number(music.Volume)},afade=t=out:st={FFmpegTool.Number(Math.Max(0, left - fade))}:d={FFmpegTool.Number(Math.Min(fade, left))}[music]");
            graph.Append(";[clips][music]amix=inputs=2:normalize=0:duration=first,alimiter=limit=0.95:level=0[audio]");
        }

        if (video)
        {
            string current = afterJoin;
            for (int i = 0; i < project.Overlays.Count; i++)
            {
                var overlay = project.Overlays[i];
                string next = i == project.Overlays.Count - 1 ? last : $"o{i}";
                inputs.AddRange(["-loop", "1", "-framerate", "2", "-i", overlay.Path]);
                graph.Append($";[{input + i}:v]scale={width}:{height},format=rgba[t{i}]");
                graph.Append($";[{current}][t{i}]overlay=shortest=1:enable='between(t,{FFmpegTool.Number(overlay.Start - from)},{FFmpegTool.Number(overlay.End - from)})'[{next}]");
                current = next;
            }
        }
        if (!subtitles) return new Result(inputs, graph.ToString(), video, audio);

        // Un nom court dans le dossier de travail : aucun accent ni deux-points de chemin Windows à protéger.
        string script = SubtitleScript.Build(project, width, height, from);
        string name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(script)))[..16].ToLowerInvariant() + ".ass";
        Directory.CreateDirectory(project.SubtitleFolder!);
        File.WriteAllText(Path.Combine(project.SubtitleFolder!, name), script);
        graph.Append($";[plain]ass=filename={name}:fontsdir=.[video]");
        return new Result(inputs, graph.ToString(), video, audio, project.SubtitleFolder);
    }

    /// <param name="Input">Numéro du fichier dans la commande.</param>
    /// <param name="Start">Instant du fichier où commence la lecture.</param>
    /// <param name="Before">Temps à combler avant la première image, si cette caméra a commencé plus tard.</param>
    private sealed record Source(int Input, MediaInfo Media, IEnumerable<EditMask> Masks, double Start, double Before, double After);

    private static string VideoChain(EditProject project, EditPart part, Dictionary<int, Source> sources, int index, int width, int height, double fps)
    {
        var cells = ViewCells.Of(part.View, part.Visible, width, height);
        if (cells.Count == 1) return CameraChain(project, part, sources[cells[0].Camera], $"{index}", width, height, fps);
        var graph = new StringBuilder();
        for (int i = 0; i < cells.Count; i++)
        {
            var cell = cells[i];
            // En incrustation, la caméra du fond suit le cadrage choisi. Les autres remplissent leur case.
            bool whole = cell.Width == width && cell.Height == height;
            var framing = whole ? project : project with { Shape = FrameShape.Square, Fill = FrameFill.Crop, CropX = project.Shape == FrameShape.Original ? 0.5 : project.CropX };
            graph.Append(CameraChain(framing, part, sources[cell.Camera], $"{index}c{i}", cell.Width, cell.Height, fps)).Append(';');
        }
        string current = $"[v{index}c0]";
        if (cells[0] is var first && (first.Width != width || first.Height != height))
        {
            graph.Append($"{current}pad={width}:{height}:{first.X}:{first.Y}:black[l{index}c0];");
            current = $"[l{index}c0]";
        }
        for (int i = 1; i < cells.Count; i++)
        {
            string next = i == cells.Count - 1 ? $"[v{index}]" : $"[l{index}c{i}]", small = $"[v{index}c{i}]";
            if (part.View.Layout == ViewLayout.Inset)
            {
                int line = Math.Max(2, height / 540 * 2);
                graph.Append($"{small}drawbox=0:0:iw:ih:0xF2EFEA:{line}[b{index}c{i}];");
                small = $"[b{index}c{i}]";
            }
            graph.Append($"{current}{small}overlay={cells[i].X}:{cells[i].Y}:eof_action=repeat{(i == cells.Count - 1 ? ",setsar=1,format=yuv420p" : "")}{next}{(i == cells.Count - 1 ? "" : ";")}");
            current = next;
        }
        return graph.ToString();
    }

    private static string CameraChain(EditProject project, EditPart part, Source camera, string index, int width, int height, double fps)
    {
        string timing = $"setpts=(PTS-STARTPTS)/{FFmpegTool.Number(part.Speed)},fps={FFmpegTool.Number(fps)}";
        // Cette caméra a commencé après ou fini avant : son image se fige au lieu de laisser un trou noir.
        if (camera.Before > 0.001 || camera.After > 0.001)
            timing += $",tpad=start_mode=clone:start_duration={FFmpegTool.Number(Math.Max(0, camera.Before))}:stop_mode=clone:stop_duration={FFmpegTool.Number(Math.Max(0, camera.After))}";
        string end = $"setsar=1,format=yuv420p[v{index}]";
        string masks = MaskChain(camera, index, out string source);
        if (project.Shape == FrameShape.Original)
            return $"{masks}{source}{timing},scale={width}:{height}:force_original_aspect_ratio=decrease:flags=bicubic,pad={width}:{height}:-1:-1,{end}";

        if (project.Fill == FrameFill.Crop)
        {
            string ratio = FFmpegTool.Number((double)width / height), x = FFmpegTool.Number(Math.Clamp(project.CropX, 0, 1));
            return $"{masks}{source}{timing},crop='min(iw,ih*{ratio})':'min(ih,iw/{ratio})':'(iw-ow)*{x}':'(ih-oh)/2',scale={width}:{height}:flags=bicubic,{end}";
        }

        // Le fond flou est calculé en tout petit : même résultat, bien moins de travail.
        int smallWidth = Math.Max(2, width / 8 & ~1), smallHeight = Math.Max(2, height / 8 & ~1);
        return $"{masks}{source}{timing},split[b{index}][f{index}];" +
               $"[b{index}]scale={smallWidth}:{smallHeight}:force_original_aspect_ratio=increase,crop={smallWidth}:{smallHeight},gblur=sigma=5,scale={width}:{height}:flags=bilinear,format=yuv420p,lutyuv=y='16+(val-16)*0.65'[c{index}];" +
               $"[f{index}]scale={width}:{height}:force_original_aspect_ratio=decrease:flags=bicubic[g{index}];" +
               $"[c{index}][g{index}]overlay=(W-w)/2:(H-h)/2,{end}";
    }

    /// <summary>
    /// Chaque zone est réduite à deux rangées de quelques points, puis ré-étirée. Un point couvre plusieurs
    /// lettres : contrairement à un flou léger, il ne reste pas de quoi retrouver le texte.
    /// </summary>
    private static string MaskChain(Source camera, string index, out string source)
    {
        source = $"[{camera.Input}:v:0]";
        var graph = new StringBuilder();
        int count = 0;
        foreach (var mask in camera.Masks)
        {
            int Even(double value, int limit) => Math.Clamp((int)Math.Round(value / 2) * 2, 0, limit);
            int frameWidth = camera.Media.Width & ~1, frameHeight = camera.Media.Height & ~1;
            int x = Even(Math.Floor(mask.Box.X * frameWidth), frameWidth - 8), y = Even(Math.Floor(mask.Box.Y * frameHeight), frameHeight - 8);
            int w = Math.Max(8, Even(mask.Box.Width * frameWidth + 1, frameWidth - x)), h = Math.Max(8, Even(mask.Box.Height * frameHeight + 1, frameHeight - y));
            int columns = Math.Clamp((int)Math.Round(w / (1.5 * h)), 2, 16);
            string name = $"{index}m{count++}";
            graph.Append($"{source}split[p{name}][q{name}];[q{name}]crop={w}:{h}:{x}:{y},scale={columns}:2:flags=area,scale={w}:{h}:flags=bicubic[r{name}];");
            graph.Append($"[p{name}][r{name}]overlay={x}:{y}:enable='between(t,{FFmpegTool.Number(mask.Start - camera.Start)},{FFmpegTool.Number(mask.End - camera.Start)})'[s{name}];");
            source = $"[s{name}]";
        }
        return graph.ToString();
    }

    private static string AudioChain(EditProject project, EditPart part, int input, int index)
    {
        string length = FFmpegTool.Number(part.Out - part.In);
        string end = $"aformat=sample_rates=48000:channel_layouts=stereo:sample_fmts=fltp,apad=whole_dur={length},atrim=duration={length},asetpts=PTS-STARTPTS{Tempo(part.Speed)}[a{index}]";
        var chosen = ChooseTracks(project, part.Media);
        if (chosen.Count == 0) return $"anullsrc=r=48000:cl=stereo,atrim=duration={length},{end}";
        if (chosen.Count == 1) return $"[{input}:a:{chosen[0].Track.Index}]asetpts=PTS-STARTPTS,volume={FFmpegTool.Number(chosen[0].Volume)},{end}";
        var graph = new StringBuilder();
        var labels = new StringBuilder();
        foreach (var (track, volume) in chosen)
        {
            graph.Append($"[{input}:a:{track.Index}]asetpts=PTS-STARTPTS,volume={FFmpegTool.Number(volume)}[a{index}t{track.Index}];");
            labels.Append($"[a{index}t{track.Index}]");
        }
        return $"{graph}{labels}amix=inputs={chosen.Count}:normalize=0:duration=longest,alimiter=limit=0.95:level=0,{end}";
    }

    /// <summary>Le mixage d'origine si aucun volume n'a changé, sinon les pistes séparées qui restent audibles.</summary>
    internal static List<(MediaTrack Track, double Volume)> ChooseTracks(EditProject project, MediaInfo media)
    {
        var separate = media.Audio.Where(t => t.Role != AudioRole.Mix).ToList();
        var mix = media.Audio.FirstOrDefault(t => t.Role == AudioRole.Mix);
        bool untouched = separate.All(t => Math.Abs(project.VolumeOf(t.Role) - 1) < 0.001);
        if (mix is not null && (untouched || separate.Count == 0))
        {
            double volume = project.VolumeOf(AudioRole.Mix);
            return volume > 0.001 ? [(mix, volume)] : [];
        }
        return [.. separate.Select(t => (t, project.VolumeOf(t.Role))).Where(p => p.Item2 > 0.001)];
    }

    private static string Tempo(double speed)
    {
        // atempo garde la hauteur de la voix ; ses limites imposent plusieurs étapes.
        var text = new StringBuilder();
        while (speed < 0.5) { text.Append(",atempo=0.5"); speed /= 0.5; }
        while (speed > 2) { text.Append(",atempo=2"); speed /= 2; }
        if (Math.Abs(speed - 1) > 0.0001) text.Append($",atempo={FFmpegTool.Number(speed)}");
        return text.ToString();
    }
}
