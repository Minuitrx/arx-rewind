using Arx.Core.Clips;
using Arx.Core.Config;
using Arx.Core.Games;
using Arx.Core.Replay;
using Arx.Core.Util;
using Arx.Media;
using Arx.Windows.Games;
using Arx.Windows.Graphics;
using TerraFX.Interop.Windows;

namespace Arx.Windows.Capture;

public enum CaptureState { Idle, Starting, Capturing, Retrying }

public sealed record CaptureStatus(CaptureState State, string Game, HMONITOR Monitor, bool Recording);

public sealed record CaptureFolders(string Buffer, Func<string> Clips);

/// <summary>
/// Suit le jeu au premier plan, ouvre et ferme les captures, et les relance en cas de problème.
/// Le buffer lui appartient : il survit aux redémarrages de la capture.
/// </summary>
public sealed class CaptureController : IReplaySource, IDisposable
{
    private const int MinGameWidth = 480, MinGameHeight = 270;
    private const int ResizeConfirmations = 3;
    private static readonly long KeepAfterEnd = Clock.Seconds(120);
    private static readonly long StableAfter = Clock.Seconds(120);
    private static readonly long[] RetryDelays = [Clock.Seconds(1), Clock.Seconds(3), Clock.Seconds(10), Clock.Seconds(30)];

    private readonly SettingsStore _settings;
    private readonly CaptureFolders _folders;
    private readonly Func<string> _desktopName;
    private readonly GameDetector _detector = new(new WindowsGameHints());
    private readonly ForegroundProbe _probe = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private readonly Lock _gate = new();
    private readonly HashSet<string> _badEncoders = [];
    private readonly HashSet<uint> _monitorOnly = [];
    private volatile bool _stopping;
    private volatile bool _restart;
    private volatile bool _paused;
    private volatile bool _displayChanged;
    private string _restartReason = "";

    private volatile CaptureSession? _session;
    private ReplayBuffer? _buffer;
    private Settings? _bufferSettings;
    private CaptureStatus _status = new(CaptureState.Idle, "", default, false);
    private SessionEnd? _ended;
    private bool _sessionReady;
    private long _endedAt = long.MinValue;
    private long _retryAt = long.MinValue;
    private long _readyAt;
    private int _failures;
    private int _resizeTicks;
    private bool _recordingWanted;
    private CaptureTargetInfo? _lastTarget;

    public CaptureController(SettingsStore settings, CaptureFolders folders, Func<string> desktopName)
    {
        _settings = settings;
        _folders = folders;
        _desktopName = desktopName;
        _settings.Changed += OnSettingsChanged;
        _thread = new Thread(Run) { Name = "ARX contrôle", IsBackground = true };
    }

    public event Action<CaptureStatus>? StatusChanged;
    public event Action<string, SessionReady>? CaptureStarted;
    public event Action? CaptureFailed;
    public event Action? BufferDegraded;
    public event Action<RecordingResult>? RecordingFinished;

    public CaptureStatus Status { get { lock (_gate) return _status; } }

    /// <summary>Dernier programme vu au premier plan qui n'est pas un jeu, pour pouvoir l'ajouter à la main.</summary>
    public string? LastUnknownExe { get; private set; }

    /// <summary>Fichier du jeu capturé en ce moment, ou nul.</summary>
    /// <summary>Processus du jeu filmé. Zéro pour le bureau ou entre deux captures.</summary>
    public uint CurrentGameProcess => _session?.Target.ProcessId ?? 0;

    public string? CurrentGameExe => _session?.Target.Exe is { Length: > 0 } exe ? exe : null;

    public ReplayBuffer? Buffer { get { lock (_gate) return _buffer; } }

    public bool IsLive => _session is not null && _sessionReady;

    public void Start() => _thread.Start();

    /// <summary>Suspend la capture, par exemple pendant l'installation d'une mise à jour.</summary>
    public void Pause()
    {
        _paused = true;
        _wake.Set();
    }

    /// <summary>Repart sur une capture neuve, par exemple au réveil du PC.</summary>
    public void Restart(string reason)
    {
        _restartReason = reason;
        _restart = true;
        _wake.Set();
    }

    /// <summary>Signale que Windows a changé un mode d'affichage, dont le HDR.</summary>
    public void OnDisplayChanged() => _displayChanged = true;

    public void Hurry() => _session?.Hurry();

    /// <summary>Démarre ou arrête l'enregistrement. Renvoie faux si aucun jeu n'est capturé.</summary>
    public bool ToggleRecording(out bool started)
    {
        lock (_gate)
        {
            started = false;
            if (_recordingWanted)
            {
                _recordingWanted = false;
                _session?.StopRecording();
                SetStatus(_status with { Recording = false });
                return true;
            }
            if (_session is not { } session || !_sessionReady) return false;
            _recordingWanted = started = true;
            session.StartRecording(RecordingPath(session.Target.Game));
            SetStatus(_status with { Recording = true });
            return true;
        }
    }

    private string RecordingPath(string game) =>
        ClipNaming.BuildPath(_folders.Clips(), game, DateTime.Now, CaptureKind.Recording);

    /// <summary>Demande l'image actuelle du jeu. Renvoie faux si aucun jeu n'est capturé.</summary>
    public bool RequestScreenshot(Action<Picture?, string> callback)
    {
        if (_session is not { } session || !_sessionReady) return false;
        string game = session.Target.Game;
        session.RequestScreenshot(picture => callback(picture, game));
        return true;
    }

    private void OnSettingsChanged(Settings before, Settings after)
    {
        bool video = before.Codec != after.Codec || before.Quality != after.Quality || before.Encoder != after.Encoder ||
                     before.Fps != after.Fps || before.MaxHeight != after.MaxHeight || before.Target != after.Target ||
                     before.CaptureCursor != after.CaptureCursor || before.BufferMode != after.BufferMode ||
                     before.GameAudio != after.GameAudio || before.MicrophoneAudio != after.MicrophoneAudio || before.ChatAudio != after.ChatAudio;
        lock (_gate)
        {
            if (video)
            {
                _badEncoders.Clear();
                _monitorOnly.Clear();
                _restartReason = "réglages modifiés";
                _restart = true;
            }
            else
            {
                _session?.UpdateAudio(after);
            }
            if (_buffer is not null) _buffer.Duration = TimeSpan.FromSeconds(after.KeptSeconds);
        }
        _wake.Set();
    }

    private void Run()
    {
        ScreenCapture.RequestBorderless();
        while (!_stopping)
        {
            try
            {
                Step();
            }
            catch (Exception e)
            {
                Log.Error("contrôle", "Erreur inattendue", e);
            }
            _wake.WaitOne(1000);
        }
        StopSession();
    }

    private void Step()
    {
        var settings = _settings.Current;
        HandleEnd();

        var session = _session;
        if (session is not null)
        {
            string? reason = ReasonToStop(session, settings);
            if (reason is null && FindTarget(settings) is { } other && IsBetter(other, session.Target)) reason = $"passage à {other.Game}";
            if (reason is null) return;
            Log.Info("contrôle", $"Arrêt de la capture : {reason}.");
            StopSession();
        }

        ExpireBuffer();
        if (_paused || Clock.Now < _retryAt) return;
        var target = FindTarget(settings);
        if (target is null)
        {
            EndRecordingIntent();
            Publish(CaptureState.Idle, null);
            return;
        }
        StartSession(target, settings);
    }

    private string? ReasonToStop(CaptureSession session, Settings settings)
    {
        if (_paused) return "pause";
        if (_restart)
        {
            _restart = false;
            return _restartReason;
        }
        var target = session.Target;
        if (target.ProcessId == 0) return settings.CaptureDesktop ? null : "capture du bureau désactivée";
        if (!ForegroundProbe.IsAlive(target.Window)) return "fenêtre du jeu fermée";
        if (IsIgnored(target, settings)) return "jeu exclu";
        if (!Win32IsIconic(target.Window) && ForegroundProbe.MonitorOf(target.Window) != target.Monitor) return "jeu déplacé sur un autre écran";

        if (_displayChanged && _sessionReady)
        {
            _displayChanged = false;
            if (Math.Abs(Displays.HdrScale(target.Monitor) - session.HdrScale) > 0.001f) return "HDR modifié";
        }

        // Le jeu a changé de résolution pour de bon : la vidéo suit, au lieu de garder des bandes noires.
        bool resized = _sessionReady && session.WantedSize != session.VideoSize;
        _resizeTicks = resized ? _resizeTicks + 1 : 0;
        return _resizeTicks >= ResizeConfirmations ? "changement de résolution" : null;
    }

    private static bool Win32IsIconic(HWND window) => Win32.IsIconic(window) != 0;

    private static bool IsIgnored(CaptureTargetInfo target, Settings settings) =>
        settings.IgnoredGames.Contains(target.Exe, StringComparer.OrdinalIgnoreCase);

    private static bool IsBetter(CaptureTargetInfo candidate, CaptureTargetInfo current) =>
        candidate.ProcessId != 0 && candidate.Window != current.Window &&
        (candidate.ProcessId != current.ProcessId || !ForegroundProbe.IsAlive(current.Window));

    private CaptureTargetInfo? FindTarget(Settings settings)
    {
        if (_probe.Read() is { } window)
        {
            if (_detector.Identify(window.ExePath, settings) is { } game)
            {
                if (window.Width >= MinGameWidth && window.Height >= MinGameHeight)
                    return new CaptureTargetInfo
                    {
                        Game = game.Name, Window = window.Window, Monitor = window.Monitor, ProcessId = window.ProcessId,
                        Exe = Path.GetFileName(window.ExePath),
                        WholeMonitor = settings.Target == CaptureTarget.Monitor ||
                                       (settings.Target == CaptureTarget.Auto && _monitorOnly.Contains(window.ProcessId)),
                    };
            }
            else
            {
                NoteUnknown(window.ExePath);
            }
        }

        // Le jeu précédent est toujours ouvert, en arrière-plan : la capture peut reprendre.
        if (_lastTarget is { ProcessId: not 0 } last && !IsIgnored(last, settings) && ForegroundProbe.IsAlive(last.Window) && !Win32IsIconic(last.Window))
            return last with
            {
                Monitor = ForegroundProbe.MonitorOf(last.Window),
                WholeMonitor = settings.Target == CaptureTarget.Monitor ||
                               (settings.Target == CaptureTarget.Auto && _monitorOnly.Contains(last.ProcessId)),
            };

        return settings.CaptureDesktop
            ? new CaptureTargetInfo { Game = _desktopName(), Window = default, Monitor = Displays.Primary, ProcessId = 0, WholeMonitor = true }
            : null;
    }

    private void NoteUnknown(string exePath)
    {
        string exe = Path.GetFileName(exePath);
        if (GameCatalog.NeverGames.Contains(exe) || exe.Equals("ShellExperienceHost.exe", StringComparison.OrdinalIgnoreCase) ||
            exe.Equals("SearchHost.exe", StringComparison.OrdinalIgnoreCase)) return;
        LastUnknownExe = exe;
    }

    private void StartSession(CaptureTargetInfo target, Settings settings)
    {
        var buffer = PrepareBuffer(settings);
        var session = new CaptureSession(target, settings, buffer, new HashSet<string>(_badEncoders));
        session.Ready += ready => OnReady(session, ready);
        session.Ended += (end, detail) => OnEnded(session, end, detail);
        session.RecordingFinished += OnRecordingFinished;
        lock (_gate)
        {
            _sessionReady = false;
            _ended = null;
            _resizeTicks = 0;
            _restart = false;
            _lastTarget = target;
            _session = session;
        }
        Publish(_failures > 0 ? CaptureState.Retrying : CaptureState.Starting, target);
        session.Start();
    }

    private void OnReady(CaptureSession session, SessionReady ready)
    {
        lock (_gate)
        {
            if (_session != session) return;
            _sessionReady = true;
            _readyAt = Clock.Now;
            if (_recordingWanted) session.StartRecording(RecordingPath(session.Target.Game));
        }
        Publish(CaptureState.Capturing, session.Target);
        CaptureStarted?.Invoke(session.Target.Game, ready);
    }

    private void OnEnded(CaptureSession session, SessionEnd end, string? detail)
    {
        lock (_gate)
        {
            if (_session != session) return;
            _ended = end;
        }
        if (detail is not null) Log.Debug("contrôle", $"Fin de capture ({end}) : {detail}");
        _wake.Set();
    }

    /// <summary>La capture s'est arrêtée seule : décide comment la relancer.</summary>
    private void HandleEnd()
    {
        CaptureSession? session;
        SessionEnd end;
        bool wasReady;
        lock (_gate)
        {
            if (_ended is not { } ended || _session is null) return;
            session = _session;
            end = ended;
            wasReady = _sessionReady;
        }

        var target = session.Target;
        string? encoder = session.EncoderName;
        StopSession();
        if (!ForegroundProbe.IsAlive(target.Window) && target.ProcessId != 0) return;

        switch (end)
        {
            case SessionEnd.NoFrames when !target.WholeMonitor:
                Log.Warn("contrôle", $"{target.Game} ne livre aucune image de fenêtre : passage à la capture de l'écran.");
                _monitorOnly.Add(target.ProcessId);
                return;
            case SessionEnd.NoFrames:
                // Jeu en arrière-plan en capture d'écran : rien d'anormal.
                _retryAt = Clock.Now + RetryDelays[0];
                return;
            case SessionEnd.EncoderFailed when encoder is not null:
                Log.Warn("contrôle", $"Encodeur mis de côté jusqu'au prochain lancement : {encoder}.");
                _badEncoders.Add(encoder);
                break;
        }

        if (wasReady && Clock.Now - _readyAt > StableAfter) _failures = 0;
        _retryAt = Clock.Now + RetryDelays[Math.Min(_failures, RetryDelays.Length - 1)];
        _failures++;
        Publish(CaptureState.Retrying, target);
        if (_failures == 1 || _failures == RetryDelays.Length) CaptureFailed?.Invoke();
    }

    private void StopSession()
    {
        var session = _session;
        if (session is null) return;
        session.Dispose();
        lock (_gate)
        {
            _session = null;
            _ended = null;
            _sessionReady = false;
            _endedAt = Clock.Now;
        }
    }

    private ReplayBuffer PrepareBuffer(Settings settings)
    {
        lock (_gate)
        {
            if (_buffer is not null && _bufferSettings!.BufferMode == settings.BufferMode && !_buffer.UsingFallback) return _buffer;
            // Une sauvegarde en cours garde l'ancien buffer en vie jusqu'à sa fin.
            _buffer?.Dispose();
            ISegmentStorage storage = CreateStorage(settings);
            _buffer = new ReplayBuffer(storage, TimeSpan.FromSeconds(settings.KeptSeconds));
            _buffer.StorageFailed += OnStorageFailed;
            _bufferSettings = settings;
            Log.Info("buffer", $"{settings.KeptSeconds} s sur {storage.Description}");
            return _buffer;
        }
    }

    private ISegmentStorage CreateStorage(Settings settings)
    {
        if (settings.BufferMode == BufferMode.Memory) return new MemorySegmentStorage();
        try
        {
            return new DiskSegmentStorage(_folders.Buffer);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("buffer", "Dossier du tampon inaccessible, mémoire utilisée", e);
            BufferDegraded?.Invoke();
            return new MemorySegmentStorage();
        }
    }

    private void OnStorageFailed(Exception error)
    {
        Log.Error("buffer", "Le disque du tampon a refusé une écriture, passage en mémoire", error);
        BufferDegraded?.Invoke();
    }

    private void ExpireBuffer()
    {
        lock (_gate)
        {
            if (_buffer is null || _session is not null || _endedAt == long.MinValue || Clock.Now - _endedAt < KeepAfterEnd) return;
            _buffer.Dispose();
            _buffer = null;
            _endedAt = long.MinValue;
            _failures = 0;
            Log.Info("buffer", "Tampon vidé : plus aucun jeu depuis 2 minutes.");
        }
    }

    private void OnRecordingFinished(RecordingResult result)
    {
        if (result.Error is not null) EndRecordingIntent();
        RecordingFinished?.Invoke(result);
    }

    private void EndRecordingIntent()
    {
        lock (_gate)
        {
            if (!_recordingWanted) return;
            _recordingWanted = false;
            SetStatus(_status with { Recording = false });
        }
    }

    private void Publish(CaptureState state, CaptureTargetInfo? target)
    {
        lock (_gate) SetStatus(new CaptureStatus(state, target?.Game ?? "", target?.Monitor ?? default, _recordingWanted));
    }

    private void SetStatus(CaptureStatus status)
    {
        if (status == _status) return;
        _status = status;
        StatusChanged?.Invoke(status);
    }

    public void Dispose()
    {
        _stopping = true;
        _wake.Set();
        if (_thread.IsAlive && !_thread.Join(TimeSpan.FromSeconds(30))) Log.Error("contrôle", "Arrêt trop long, abandonné.");
    }

    /// <summary>À appeler une fois toutes les sauvegardes terminées.</summary>
    public void ReleaseBuffer()
    {
        lock (_gate)
        {
            _buffer?.Dispose();
            _buffer = null;
        }
    }
}
