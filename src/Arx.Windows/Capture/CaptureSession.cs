using System.Diagnostics;
using Arx.Core.Capture;
using Arx.Core.Clips;
using Arx.Core.Config;
using Arx.Core.Replay;
using Arx.Core.Util;
using Arx.Media;
using Arx.Windows.Audio;
using Arx.Windows.Graphics;
using TerraFX.Interop.Windows;

namespace Arx.Windows.Capture;

public sealed record CaptureTargetInfo
{
    public required string Game { get; init; }
    public required HWND Window { get; init; }
    public required HMONITOR Monitor { get; init; }

    /// <summary>Processus du jeu. 0 pour le bureau.</summary>
    public required uint ProcessId { get; init; }
    public required bool WholeMonitor { get; init; }

    /// <summary>Nom du fichier du jeu, vide pour le bureau.</summary>
    public string Exe { get; init; } = "";
}

public enum SessionEnd { Requested, NoFrames, EncoderFailed, Error }

public sealed record SessionReady(EncoderCandidate Encoder, int Width, int Height, long Bitrate, AdapterInfo Adapter);

public sealed class SessionStats
{
    public long NewFrames, Encoded, Repeated, Missed, Refused, LostPackets;
    public double AverageMilliseconds, WorstMilliseconds;

    public override string ToString() =>
        $"{Encoded} images encodées, {NewFrames} nouvelles, {Repeated} répétées, {Missed} sautées, {Refused} refusées par l'encodeur, " +
        $"{LostPackets} perdues à l'écriture, {AverageMilliseconds:0.00} ms par image (pire {WorstMilliseconds:0.0} ms)";
}

/// <summary>
/// Une capture continue, de l'ouverture du GPU à la fermeture de l'encodeur, sur un seul fil.
/// </summary>
public sealed unsafe class CaptureSession : IDisposable
{
    private static readonly TimeSpan FirstFrameTimeout = TimeSpan.FromSeconds(4);
    private static readonly long KeyframeInterval = Clock.Seconds(2);
    private static readonly long IdleAfter = Clock.Seconds(3);
    private static readonly long IdleInterval = Clock.Seconds(0.5);
    private static readonly long StatsInterval = Clock.Seconds(60);
    private const int SilentEncoderLimit = 180;

    private readonly CaptureTargetInfo _target;
    private readonly Settings _settings;
    private readonly ReplayBuffer _buffer;
    private readonly IReadOnlySet<string> _excludedEncoders;
    private readonly ManualResetEvent _stop = new(false);
    private readonly Thread _thread;
    private readonly Lock _requests = new();
    private readonly SessionStats _stats = new();
    private Action<Picture?>? _screenshot;
    private long _hurryUntil;
    private volatile bool _keyframeWanted;
    private volatile PacketWriter? _writer;
    private string? _recordingPath;
    private readonly Lock _ringGate = new();
    private volatile AudioSession? _audio;
    private volatile Settings _audioSettings;
    private PacketRing? _ring;
    private VideoEncoder? _encoder;
    private EpochInfo? _epoch;
    private long _origin;
    private bool _gap;
    private long _packets;

    public CaptureSession(CaptureTargetInfo target, Settings settings, ReplayBuffer buffer, IReadOnlySet<string> excludedEncoders)
    {
        _target = target;
        _settings = _audioSettings = settings;
        _buffer = buffer;
        _excludedEncoders = excludedEncoders;
        _thread = new Thread(Run) { Name = "ARX capture", IsBackground = true, Priority = ThreadPriority.AboveNormal };
    }

    public event Action<SessionReady>? Ready;
    public event Action<SessionEnd, string?>? Ended;
    public event Action<RecordingResult>? RecordingFinished;

    public CaptureTargetInfo Target => _target;

    /// <summary>Taille de la vidéo que demanderait la source actuelle. Change si le jeu change de résolution.</summary>
    public (int Width, int Height) WantedSize { get; private set; }
    public (int Width, int Height) VideoSize { get; private set; }

    /// <summary>État HDR de l'écran au démarrage, voir <see cref="Displays.HdrScale"/>.</summary>
    public float HdrScale { get; private set; }
    public string? EncoderName { get; private set; }

    public void Start() => _thread.Start();

    public void Hurry()
    {
        Volatile.Write(ref _hurryUntil, Clock.Now + Clock.Seconds(1.5));
    }

    public void StartRecording(string path)
    {
        lock (_requests)
        {
            if (_writer is { } writer) writer.StartRecording(path);
            else _recordingPath = path;
        }
        _keyframeWanted = true;
        Hurry();
    }

    /// <summary>Réglages du micro, appliqués sans redémarrer la capture.</summary>
    public void UpdateAudio(Settings settings)
    {
        _audioSettings = settings;
        _audio?.Update(settings);
    }

    public void StopRecording()
    {
        lock (_requests)
        {
            _recordingPath = null;
            _writer?.StopRecording();
        }
    }

    /// <summary>Livre l'image du jeu, à libérer par l'appelant, ou nul. Rappel sur le fil de capture.</summary>
    public void RequestScreenshot(Action<Picture?> callback)
    {
        Action<Picture?>? replaced;
        lock (_requests)
        {
            replaced = _screenshot;
            _screenshot = callback;
        }
        replaced?.Invoke(null);
    }

    private void Run()
    {
        uint taskIndex = 0;
        nint priority = NativeMethods.AvSetMmThreadCharacteristicsW("Capture", ref taskIndex);
        var end = SessionEnd.Error;
        string? detail = null;
        try
        {
            end = Capture(out detail);
        }
        catch (FFmpegException e)
        {
            end = SessionEnd.EncoderFailed;
            detail = e.Message;
            Log.Error("capture", "L'encodeur s'est arrêté", e);
        }
        catch (Exception e)
        {
            detail = e.Message;
            Log.Error("capture", "La capture s'est arrêtée", e);
        }
        finally
        {
            if (priority != 0) NativeMethods.AvRevertMmThreadCharacteristics(priority);
            TakeScreenshotRequest()?.Invoke(null);
        }
        Ended?.Invoke(end, detail);
    }

    private SessionEnd Capture(out string? detail)
    {
        detail = null;
        using var gpu = GpuDevice.CreateFor(_target.Monitor);
        float hdrScale = HdrScale = Displays.HdrScale(_target.Monitor);
        Log.Info("capture", $"Début : {_target.Game}, {(_target.WholeMonitor ? "écran entier" : "fenêtre")}, carte {gpu.Adapter.Name} " +
                            $"(pilote {gpu.Adapter.DriverVersion}), {Displays.Describe(_target.Monitor)}");

        using var capture = new ScreenCapture(gpu, _target.Window, _target.Monitor, _target.WholeMonitor, hdrScale > 0,
            _settings.CaptureCursor, _settings.Fps);
        CapturedFrame? held = WaitForFirstFrame(capture);
        if (held is null)
        {
            if (_stop.WaitOne(0)) return SessionEnd.Requested;
            detail = "Windows n'a livré aucune image.";
            Log.Warn("capture", detail);
            return SessionEnd.NoFrames;
        }

        FrameConverter? converter = null;
        try
        {
            VideoSize = WantedSize = SizeFor(held.Crop);
            converter = OpenEncoder(gpu, VideoSize.Width, VideoSize.Height, out long bitrate);
            EncoderName = _encoder!.Candidate.Name + "/" + _encoder.Candidate.Transfer;

            // Trois secondes de débit de pointe : le temps qu'un disque très occupé réponde.
            _ring = new PacketRing((int)Math.Clamp(bitrate * 3 / 2 * 3 / 8, 4 << 20, 48 << 20));
            var writer = new PacketWriter(_ring, _buffer);
            writer.RecordingFinished += r => RecordingFinished?.Invoke(r);
            lock (_requests)
            {
                _writer = writer;
                if (_recordingPath is not null) writer.StartRecording(_recordingPath);
                _recordingPath = null;
            }

            converter.Convert(held.Texture, held.Crop, hdrScale);
            Ready?.Invoke(new SessionReady(_encoder.Candidate, VideoSize.Width, VideoSize.Height, bitrate, gpu.Adapter));
            Loop(gpu, capture, converter, hdrScale, ref held);
            return SessionEnd.Requested;
        }
        finally
        {
            Close();
            converter?.Dispose();
            held?.Dispose();
            Log.Info("capture", $"Fin : {_target.Game}. {_stats}");
        }
    }

    private void StartAudio()
    {
        try
        {
            _audio = new AudioSession(_target.ProcessId, _origin, _audioSettings, OnAudio);
        }
        catch (FFmpegException e)
        {
            Log.Error("son", "Encodeur de son indisponible : les clips seront muets", e);
        }
    }

    private void OnAudio(in PacketHeader header, ReadOnlySpan<byte> payload)
    {
        lock (_ringGate)
            if (!_ring!.TryWrite(header, payload, TimeSpan.Zero)) _stats.LostPackets++;
    }

    private void Close()
    {
        _audio?.Dispose();
        if (_encoder is not null)
        {
            try { _encoder.Flush(); }
            catch (Exception e) { Log.Warn("capture", $"Dernières images non récupérées : {e.Message}"); }
        }
        PacketWriter? writer;
        lock (_requests)
        {
            writer = _writer;
            _writer = null;
        }
        writer?.Dispose();
        if (_ring is not null)
        {
            Log.Debug("capture", $"Anneau : pointe à {_ring.PeakUsage / 1024} Ko sur {_ring.Capacity / 1024} Ko");
            _ring.Dispose();
        }
        _encoder?.Dispose();
    }

    private CapturedFrame? WaitForFirstFrame(ScreenCapture capture)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < FirstFrameTimeout)
        {
            if (capture.TryGetLatest() is { } frame)
            {
                if (IsPrivate()) frame.Dispose();
                else return frame;
            }
            if (_stop.WaitOne(10)) return null;
        }
        return null;
    }

    private (int, int) SizeFor(PixelRect crop) =>
        VideoFormat.OutputSize(crop.Width, crop.Height, _settings.MaxHeight, _settings.Codec);

    private FrameConverter OpenEncoder(GpuDevice gpu, int width, int height, out long bitrate)
    {
        foreach (var candidate in EncoderCatalog.Plan(_settings.Codec, _settings.Encoder, gpu.Adapter.VendorId))
        {
            if (_excludedEncoders.Contains(candidate.Name + "/" + candidate.Transfer)) continue;
            FrameConverter? converter = null;
            try
            {
                bitrate = VideoFormat.Bitrate(width, height, _settings.Fps, _settings.Quality, candidate.Codec);
                var settings = new EncoderSettings { Width = width, Height = height, Fps = _settings.Fps, Bitrate = bitrate };
                converter = new FrameConverter(gpu, width, height, candidate.Transfer != FrameTransfer.SystemMemory);
                _encoder = VideoEncoder.Open(candidate, settings, (nint)gpu.Device, OnEncoded);
                Log.Info("capture", $"Encodeur retenu : {candidate.Label}, {width}×{height} à {_settings.Fps} i/s, {bitrate / 1e6:0.0} Mbit/s");
                return converter;
            }
            catch (Exception e) when (e is FFmpegException or WindowsApiException)
            {
                converter?.Dispose();
                Log.Info("capture", $"Encodeur écarté : {candidate.Label} · {e.Message}");
            }
        }
        throw new InvalidOperationException("Aucun encodeur vidéo utilisable sur ce PC.");
    }

    /// <summary>
    /// En capture d'écran entier, rien n'est lu quand le jeu n'est plus au premier plan : le bureau,
    /// les messages et le navigateur ne doivent pas se retrouver dans un clip.
    /// </summary>
    private bool IsPrivate()
    {
        if (!_target.WholeMonitor || _target.ProcessId == 0) return false;
        uint process;
        Win32.GetWindowThreadProcessId(Win32.GetForegroundWindow(), &process);
        return process != _target.ProcessId;
    }

    private void Loop(GpuDevice gpu, ScreenCapture capture, FrameConverter converter, float hdrScale, ref CapturedFrame? held)
    {
        const uint highResolution = 0x2, timerAccess = 0x1F0003;
        HANDLE timer = Win32.CreateWaitableTimerExW(null, null, highResolution, timerAccess);
        if (timer == HANDLE.NULL) timer = Win32.CreateWaitableTimerExW(null, null, 0, timerAccess);
        HANDLE* handles = stackalloc HANDLE[2];
        handles[0] = (HANDLE)_stop.SafeWaitHandle.DangerousGetHandle();
        handles[1] = timer;

        try
        {
            _origin = Clock.Now;
            StartAudio();
            var pacer = new FramePacer(_origin, _settings.Fps);
            long lastNew = _origin, lastEncoded = long.MinValue / 2, lastKey = long.MinValue / 2, nextStats = _origin + StatsInterval;
            bool fresh = true;

            while (true)
            {
                long wait = pacer.NextDueTicks - Clock.Now;
                if (wait > 0)
                {
                    LARGE_INTEGER due;
                    due.QuadPart = -wait;
                    Win32.SetWaitableTimer(timer, &due, 0, null, null, BOOL.FALSE);
                    if (Win32.WaitForMultipleObjects(2, handles, BOOL.FALSE, 1000) == 0) return;
                }
                else if (_stop.WaitOne(0)) return;

                long now = Clock.Now;
                long index = pacer.Advance(now);
                _stats.Missed = pacer.Skipped;

                if (capture.TryGetLatest() is { } frame)
                {
                    if (IsPrivate())
                    {
                        frame.Dispose();
                    }
                    else
                    {
                        held?.Dispose();
                        held = frame;
                        WantedSize = SizeFor(frame.Crop);
                        converter.Convert(frame.Texture, frame.Crop, hdrScale);
                        _stats.NewFrames++;
                        lastNew = now;
                        fresh = true;
                    }
                }

                if (TakeScreenshotRequest() is { } callback) Deliver(callback, converter, held, hdrScale);

                bool idle = now - lastNew > IdleAfter && now > Volatile.Read(ref _hurryUntil);
                if (idle && now - lastEncoded < IdleInterval) continue;

                bool keyframe = _keyframeWanted || now - lastKey >= KeyframeInterval;
                long started = Stopwatch.GetTimestamp();
                if (_encoder!.Encode(converter, pacer.PtsOf(index), keyframe))
                {
                    _stats.Encoded++;
                    if (!fresh) _stats.Repeated++;
                    fresh = false;
                    lastEncoded = now;
                    if (keyframe)
                    {
                        lastKey = now;
                        _keyframeWanted = false;
                    }
                }
                else
                {
                    _stats.Refused++;
                }
                Measure(Stopwatch.GetElapsedTime(started).TotalMilliseconds);

                if (_packets == 0 && _stats.Encoded > SilentEncoderLimit)
                    throw new FFmpegException($"{_encoder.Candidate.Name} accepte les images sans rien produire", FF_NoOutput);
                if (now >= nextStats)
                {
                    nextStats = now + StatsInterval;
                    Log.Info("capture", $"{_stats}. Tampon : {_buffer.StoredSeconds:0} s, {_buffer.StoredBytes / 1048576.0:0} Mo.");
                    if (!gpu.IsAlive) throw new InvalidOperationException("Le pilote graphique a été réinitialisé.");
                }
            }
        }
        finally
        {
            Win32.CloseHandle(timer);
        }
    }

    private const int FF_NoOutput = -541478725;

    private void Measure(double milliseconds)
    {
        _stats.WorstMilliseconds = Math.Max(_stats.WorstMilliseconds, milliseconds);
        _stats.AverageMilliseconds += (milliseconds - _stats.AverageMilliseconds) / Math.Min(_stats.Encoded + 1, 600);
    }

    private Action<Picture?>? TakeScreenshotRequest()
    {
        lock (_requests)
        {
            var request = _screenshot;
            _screenshot = null;
            return request;
        }
    }

    private static void Deliver(Action<Picture?> callback, FrameConverter converter, CapturedFrame? frame, float hdrScale)
    {
        if (frame is null)
        {
            callback(null);
            return;
        }
        try
        {
            callback(converter.ReadPicture(frame.Texture, frame.Crop, hdrScale));
        }
        catch (WindowsApiException e)
        {
            Log.Error("capture d'écran", "Lecture de l'image impossible", e);
            callback(null);
        }
    }

    private void OnEncoded(in PacketHeader header, ReadOnlySpan<byte> payload)
    {
        _packets++;
        if (_epoch is null)
        {
            byte[] extra = _encoder!.ExtraData;
            if (extra.Length == 0) extra = ParameterSets.Extract(_encoder.CodecName, payload);
            _epoch = new EpochInfo
            {
                Id = Guid.NewGuid(),
                OriginTicks = _origin,
                OriginUtc = Clock.ToUtc(_origin),
                Game = _target.Game,
                Encoder = _encoder.Candidate.Name,
                Streams =
                [
                    new StreamInfo
                    {
                        Kind = StreamKind.Video, Codec = _encoder.CodecName, Width = VideoSize.Width, Height = VideoSize.Height,
                        Fps = _settings.Fps, ExtraData = extra,
                    },
                    .. _audio?.Streams ?? [],
                ],
            };
            _writer!.Begin(_epoch);
            _audio?.Open();
        }

        // Après une perte, tout est inutilisable jusqu'à la prochaine image clé.
        if (_gap && !header.IsKey)
        {
            _stats.LostPackets++;
            return;
        }
        var sent = _gap ? header with { Flags = header.Flags | PacketFlags.AfterGap } : header;
        bool written;
        lock (_ringGate) written = _ring!.TryWrite(sent, payload, TimeSpan.FromMilliseconds(5));
        if (written)
        {
            _gap = false;
            return;
        }
        if (!_gap) Log.Warn("capture", "Disque trop lent : des images sont perdues.");
        _gap = true;
        _keyframeWanted = true;
        _stats.LostPackets++;
    }

    /// <summary>Demande l'arrêt et attend la fin de l'écriture.</summary>
    public void Dispose()
    {
        _stop.Set();
        if (_thread.IsAlive && Thread.CurrentThread != _thread && !_thread.Join(TimeSpan.FromSeconds(25)))
            Log.Error("capture", "Le fil de capture ne s'est pas arrêté à temps.");
    }
}
