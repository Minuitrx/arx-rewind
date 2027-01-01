using System.Collections.Concurrent;
using System.Diagnostics;
using Arx.Core.Editing;
using Arx.Core.Library;
using Arx.Core.Util;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Arx.Studio;

/// <summary>
/// Joue un montage tel qu'il sera exporté : même graphe FFmpeg, en plus petit. Deux processus, image et
/// son, vivent seulement pendant la lecture.
/// </summary>
internal sealed class PreviewPlayer : IDisposable
{
    private const int MaxHeight = 720, MaxWidth = 1280, Queue = 5;
    private readonly FFmpegTool _tool;
    private readonly Func<IAudioOutput> _openAudio;
    private Session? _session;
    private WriteableBitmap? _bitmap;
    private CancellationTokenSource? _stillCancel;
    private bool _disposed;

    public PreviewPlayer(FFmpegTool tool, Func<IAudioOutput> openAudio)
    {
        _tool = tool;
        _openAudio = openAudio;
    }

    /// <summary>Une nouvelle image est prête.</summary>
    public event Action<WriteableBitmap>? Frame;
    public event Action<string>? Failed;

    public bool IsPlaying => _session is not null;
    public double Position { get; private set; }

    internal static (int Width, int Height) PreviewSize(EditProject project)
    {
        var (width, height) = project.OutputSize;
        double scale = Math.Min(1, Math.Min((double)MaxWidth / width, (double)MaxHeight / height));
        return ((int)Math.Round(width * scale / 2) * 2, (int)Math.Round(height * scale / 2) * 2);
    }

    /// <summary>Affiche l'image d'un instant. Un nouvel appel remplace le précédent.</summary>
    public async Task ShowAsync(EditProject project, double at)
    {
        Stop();
        double last = Math.Max(0, project.Seconds - 0.04);
        Position = Math.Clamp(at, 0, project.Seconds);
        _stillCancel?.Cancel();
        var cancel = _stillCancel = new CancellationTokenSource();
        try
        {
            await Task.Delay(15, cancel.Token); // pendant un glissement, seule la dernière position compte
            var (width, height) = PreviewSize(project);
            var graph = FilterGraph.Build(project, width, height, 30, video: true, audio: false, Math.Min(at, last));
            var data = new byte[width * height * 4];
            int read = await Task.Run(() => ReadStill(graph, data, cancel.Token), cancel.Token);
            if (cancel.IsCancellationRequested || _disposed || read < data.Length) return;
            Publish(data, width, height);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or InvalidOperationException or ArgumentException)
        {
            Log.Warn("aperçu", e.Message);
        }
    }

    private int ReadStill(FilterGraph.Result graph, byte[] data, CancellationToken cancel)
    {
        using var process = StartVideo(graph, ["-frames:v", "1"]);
        using var stop = cancel.Register(() => Kill(process));
        int read = process.StandardOutput.BaseStream.ReadAtLeast(data, data.Length, throwOnEndOfStream: false);
        if (read < data.Length && !cancel.IsCancellationRequested) Failed?.Invoke(process.StandardError.ReadToEnd());
        Kill(process);
        return read;
    }

    private Process StartVideo(FilterGraph.Result graph, string[] extra) => Process.Start(_tool.Command("ffmpeg",
        ["-v", "error", .. graph.Inputs, "-filter_complex", graph.Graph, "-map", "[video]", .. extra, "-pix_fmt", "bgra", "-f", "rawvideo", "pipe:1"], graph.Folder))!;

    private static void Kill(Process process)
    {
        try { if (!process.HasExited) process.Kill(); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    public void Play(EditProject project, double from)
    {
        Stop();
        _stillCancel?.Cancel();
        if (from >= project.Seconds - 0.05) from = 0;
        Position = from;
        _session = new Session(this, project, from);
    }

    public void Stop()
    {
        var session = _session;
        _session = null;
        session?.Dispose();
    }

    /// <summary>À appeler à chaque rafraîchissement de l'écran. Renvoie faux quand la lecture est finie.</summary>
    public bool Tick()
    {
        if (_session is not { } session) return false;
        if (session.Advance(out double position, out byte[]? frame))
        {
            Position = position;
            if (frame is not null)
            {
                Publish(frame, session.Width, session.Height);
                session.Recycle(frame);
            }
            return true;
        }
        Position = position;
        Stop();
        return false;
    }

    private unsafe void Publish(byte[] data, int width, int height)
    {
        if (_bitmap is null || _bitmap.PixelSize != new PixelSize(width, height))
            _bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var target = _bitmap.Lock())
            for (int y = 0; y < height; y++)
                data.AsSpan(y * width * 4, width * 4).CopyTo(new Span<byte>((byte*)target.Address + y * target.RowBytes, width * 4));
        Frame?.Invoke(_bitmap);
    }

    public void Dispose()
    {
        _disposed = true;
        _stillCancel?.Cancel();
        Stop();
    }

    private sealed class Session : IDisposable
    {
        private readonly CancellationTokenSource _cancel = new();
        private readonly BlockingCollection<byte[]> _frames = new(Queue);
        private readonly ConcurrentBag<byte[]> _free = [];
        private readonly Process _video, _sound;
        private readonly IAudioOutput _output;
        private readonly double _from, _fps, _length;
        private readonly Thread _videoThread, _soundThread;
        private long _shown;
        private byte[]? _next;

        public Session(PreviewPlayer owner, EditProject project, double from)
        {
            _from = from;
            _length = project.Seconds;
            _fps = Math.Min(60, Math.Round(project.Parts.Max(p => p.Media.Fps)));
            (Width, Height) = PreviewSize(project);
            _video = owner.StartVideo(FilterGraph.Build(project, Width, Height, _fps, video: true, audio: false, from), []);
            var sound = FilterGraph.Build(project, Width, Height, _fps, video: false, audio: true, from);
            _sound = Process.Start(owner._tool.Command("ffmpeg", ["-v", "error", .. sound.Inputs, "-filter_complex", sound.Graph, "-map", "[audio]", "-ac", "2", "-ar", "48000", "-f", "f32le", "pipe:1"]))!;
            _ = _video.StandardError.ReadToEndAsync();
            _ = _sound.StandardError.ReadToEndAsync();
            _output = owner._openAudio();
            _videoThread = new Thread(ReadVideo) { IsBackground = true, Name = "Aperçu image" };
            _soundThread = new Thread(ReadSound) { IsBackground = true, Name = "Aperçu son" };
            _videoThread.Start();
            _soundThread.Start();
        }

        public int Width { get; }
        public int Height { get; }

        private void ReadVideo()
        {
            try
            {
                while (!_cancel.IsCancellationRequested)
                {
                    if (!_free.TryTake(out byte[]? data)) data = new byte[Width * Height * 4];
                    if (_video.StandardOutput.BaseStream.ReadAtLeast(data, data.Length, throwOnEndOfStream: false) < data.Length) break;
                    _frames.Add(data, _cancel.Token);
                }
            }
            catch (Exception e) when (e is OperationCanceledException or IOException or ObjectDisposedException or InvalidOperationException) { }
            finally { _frames.CompleteAdding(); }
        }

        private void ReadSound()
        {
            var bytes = new byte[4096 * 8];
            var samples = new float[4096 * 2];
            try
            {
                // Le son attend la première image : les deux partent ensemble.
                while (_frames.Count == 0 && !_frames.IsAddingCompleted && !_cancel.IsCancellationRequested) Thread.Sleep(2);
                while (!_cancel.IsCancellationRequested)
                {
                    int read = _sound.StandardOutput.BaseStream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false) / 8 * 8;
                    if (read == 0) break;
                    Buffer.BlockCopy(bytes, 0, samples, 0, read);
                    _output.Write(samples.AsSpan(0, read / 4), _cancel.Token);
                }
            }
            catch (Exception e) when (e is OperationCanceledException or IOException or ObjectDisposedException or InvalidOperationException) { }
        }

        public bool Advance(out double position, out byte[]? frame)
        {
            double clock = _output.PlayedSeconds;
            position = Math.Min(_length, _from + clock);
            frame = null;
            while (_shown <= clock * _fps)
            {
                if (_next is null && !_frames.TryTake(out _next)) break;
                if (frame is not null) Recycle(frame);
                frame = _next;
                _next = null;
                _shown++;
            }
            if (frame is not null || !_frames.IsCompleted) return true;
            return clock < _length - _from - 0.05 && _soundThread.IsAlive;
        }

        public void Recycle(byte[] data) => _free.Add(data);

        public void Dispose()
        {
            _cancel.Cancel();
            Kill(_video);
            Kill(_sound);
            _videoThread.Join(1000);
            _soundThread.Join(1000);
            _output.Dispose();
            _video.Dispose();
            _sound.Dispose();
        }
    }
}
