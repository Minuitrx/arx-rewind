using System.Diagnostics;
using System.Reflection;
using Arx.Core;
using Arx.Core.Clips;
using Arx.Core.Config;
using Arx.Core.Input;
using Arx.Core.Frames;
using Arx.Core.Library;
using Arx.Core.Replay;
using Arx.Core.Util;
using Arx.Core.Voice;
using Arx.Media;
using Arx.Windows.Capture;
using Arx.Windows.Diagnostics;
using Arx.Windows.Graphics;
using Arx.Windows.Shell;
using TerraFX.Interop.Windows;

namespace Arx.Agent;

/// <summary>Assemble les pièces de l'agent et traduit les événements en icône, sons et messages.</summary>
internal sealed class AgentApp : IDisposable
{
    private const uint TickMs = 30_000;
    private const int TicksPerReport = 2;
    private static readonly TimeSpan FirstUpdateCheck = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan UpdateInterval = TimeSpan.FromHours(6);
    private static readonly TimeSpan IdleBeforeUpdate = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan ReadyMessageInterval = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan DeleteAnswerTime = TimeSpan.FromSeconds(10);

    private readonly SettingsStore _settings;
    private readonly bool _firstRun;
    private readonly bool _quiet;
    private readonly bool _afterUpdate;
    private readonly AgentWindow _window;
    private readonly CaptureController _capture;
    private readonly ClipService _clips;
    private readonly HotkeyListener _hotkeys;
    private readonly ProcessMeter _meter;
    private readonly LibraryStore _library = new(AppPaths.Library);
    private readonly MarkStore _marks = new(AppPaths.Marks);
    private readonly VoiceProcess _voice = new();
    private readonly Stopwatch _uptime = Stopwatch.StartNew();
    private readonly HashSet<string> _warnedSoftware = [];
    private string _lastReadyGame = "";
    private long _lastReadyAt = long.MinValue / 2;
    private long _idleSince = Clock.Now;
    private TimeSpan _nextUpdateCheck = FirstUpdateCheck;
    private string? _updateVersion;
    private bool _checkingUpdate;
    private bool _warnedStorage;
    private int _ticks;
    private bool _closed;
    private readonly FrameProcess _frames = new(new FrameStore(AppPaths.Frames), AppPaths.LiveFrames);
    private VoiceStatus _voiceStatus;
    private bool _warnedVoice;
    private volatile string? _lastFile;
    private string? _toDelete;
    private long _deleteAskedAt;

    public AgentApp(SettingsStore settings, bool firstRun, bool quiet, bool afterUpdate)
    {
        _settings = settings;
        _firstRun = firstRun;
        _quiet = quiet;
        _afterUpdate = afterUpdate;
        Log.Info("agent", $"ARX REWIND {Version}, processus {Environment.ProcessId}");
        FFmpegLibrary.Initialize(AppContext.BaseDirectory);
        Log.Info("agent", $"FFmpeg chargé : {FFmpegLibrary.Version}");

        WindowsIntegration.InitializeUiThread();
        WindowsIntegration.DisablePowerThrottling();
        WindowsIntegration.RestartAfterCrash(StartArguments.Quiet);

        var journal = new ClipJournal(AppPaths.Pending);
        RemoveOldSegments(journal);
        RemoveOldFrames();

        _window = new AgentWindow { BuildMenu = () => new AgentMenu(this).Build() };
        _capture = new CaptureController(settings, new CaptureFolders(AppPaths.Buffer, ClipsFolder), () => Text.DesktopName);
        _clips = new ClipService(_capture, new Mp4ClipWriter(), journal, ClipsFolder, AppPaths.RescueClips);
        _hotkeys = new HotkeyListener(settings.Current.BuildHotkeys());
        _meter = new ProcessMeter((uint)Environment.ProcessId, withGpu: false);
        Connect();
    }

    public static string Version { get; } =
        typeof(AgentApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    public SettingsStore Settings => _settings;
    public CaptureController Capture => _capture;
    public HotkeyListener Hotkeys => _hotkeys;
    public AgentWindow Window => _window;
    public Strings Text => Strings.For(_settings.Current.Language, WindowsIntegration.SystemIsFrench);
    public string? UpdateVersion => _updateVersion;
    public EncoderCandidate? LastEncoder { get; private set; }
    public (int Width, int Height) LastSize { get; private set; } = (2560, 1440);

    public string ClipsFolder() => _settings.Current.ClipsFolder ?? AppPaths.DefaultClips;

    private static void RemoveOldSegments(ClipJournal journal)
    {
        try
        {
            var keep = journal.ReadAll().SelectMany(p => p.Segments).ToHashSet(StringComparer.OrdinalIgnoreCase);
            int removed = new DiskSegmentStorage(AppPaths.Buffer).DeleteOrphans(keep);
            if (removed > 0) Log.Info("buffer", $"{removed} segments d'une session précédente supprimés.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warn("buffer", $"Nettoyage du tampon impossible : {e.Message}");
        }
    }

    private static void RemoveOldFrames()
    {
        try { if (Directory.Exists(AppPaths.LiveFrames)) Directory.Delete(AppPaths.LiveFrames, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("fluidité", e.Message); }
    }

    private void Connect()
    {
        _hotkeys.Pressed += OnHotkey;
        _clips.Saved += OnClipSaved;
        _clips.Failed += (_, retry) => Notify(retry ? Text.ClipFailedRetry : Text.ClipFailed, OverlayTone.Problem, 5, Cue.Problem);
        _capture.StatusChanged += status => _window.Post(() => OnStatus(status));
        _capture.CaptureStarted += (game, ready) => _window.Post(() => OnCaptureStarted(game, ready));
        _capture.CaptureFailed += () => Notify(Text.CaptureProblem, OverlayTone.Problem, 4, Cue.Problem);
        _capture.BufferDegraded += () => Notify(Text.BufferFallback, OverlayTone.Problem, 6, Cue.Problem);
        _capture.RecordingFinished += OnRecordingFinished;
        _settings.Changed += OnSettingsChanged;
        _window.CommandReceived += OnCommand;
        _window.VoiceReceived += OnVoice;
        _window.Playing = () => _capture.Status.State != CaptureState.Idle && _capture.CurrentGameExe is not null;
        _window.VoiceStatusReceived += OnVoiceStatus;
        _window.TrayClicked += OpenInterface;
        _window.Tick += OnTick;
        _window.Resumed += () => _capture.Restart("réveil du PC");
        _window.DisplayChanged += _capture.OnDisplayChanged;
        _window.SessionEnding += Close;
    }

    public void Run()
    {
        WindowsIntegration.SetAutostart(_settings.Current.StartWithWindows, StartArguments.Quiet);
        _settings.SaveIfMissing();
        _window.SetTray(TrayState.Idle, Text.TipIdle, listening: false);
        _window.ShowTray();
        _hotkeys.Start();
        _capture.Start();
        _window.StartTicking(TickMs);
        new Thread(StartInBackground) { Name = "ARX démarrage", IsBackground = true }.Start();

        if (_afterUpdate) Notify(Text.UpdateInstalled(Version), OverlayTone.Success, 4);
        else if (_firstRun || !_quiet) Notify(Text.Welcome(_settings.Current.ClipHotkey), OverlayTone.Neutral, 6);
        // Lancé à la main : la personne veut voir l'application, pas une icône.
        if (!_quiet && !_afterUpdate) OpenInterface();
        MessageWindow.RunLoop();
        Close();
    }

    private void StartInBackground()
    {
        try
        {
            foreach (string line in SystemReport.Lines()) Log.Info("système", line);
            _clips.RecoverPending();
        }
        catch (Exception e)
        {
            Log.Error("agent", "Tâches de démarrage interrompues", e);
        }
    }

    // Raccourcis et actions

    private void OnHotkey(HotkeyAction action, long pressedAt)
    {
        switch (action)
        {
            case HotkeyAction.Clip: SaveClip(pressedAt); break;
            case HotkeyAction.ToggleRecording: ToggleRecording(); break;
            case HotkeyAction.Screenshot: TakeScreenshot(); break;
        }
    }

    public void SaveClip(long pressedAt, int seconds = 0)
    {
        var settings = _settings.Current;
        if (seconds > settings.KeptSeconds) Log.Warn("clip", $"{seconds} s demandées, mais le tampon n'en garde que {settings.KeptSeconds}.");
        var result = _clips.RequestClip(pressedAt, TimeSpan.FromSeconds(seconds == 0 ? settings.BufferSeconds : Math.Min(seconds, settings.KeptSeconds)));
        if (result == ClipRequestResult.NothingToClip) Notify(Text.NothingToClip, OverlayTone.Problem, 3, Cue.Problem);
        else Notify(Text.ClipPressed, OverlayTone.Progress, 6, Cue.Pressed);
    }

    // Voix

    private void OnVoice(VoiceCommand command, long startTicks)
    {
        // Un instant absurde viendrait d'un autre programme, ou d'une mise en veille.
        long now = Clock.Now, said = startTicks > now || now - startTicks > Clock.Seconds(15) ? now : startTicks;
        bool answering = _toDelete is not null && now - _deleteAskedAt < DeleteAnswerTime.Ticks;
        switch (command.Action)
        {
            // Le clip s'arrête où la phrase commence : on n'y entend pas l'ordre.
            case VoiceAction.Clip: SaveClip(said, command.Seconds); break;
            case VoiceAction.Mark: AddMark(said); break;
            case VoiceAction.DeleteLast: AskDelete(now); break;
            case VoiceAction.Yes when answering: DeleteLast(); break;
            case VoiceAction.No when answering:
                _toDelete = null;
                Notify(Text.DeleteCancelled, OverlayTone.Neutral, 2);
                break;
        }
    }

    private void AddMark(long ticks)
    {
        var status = _capture.Status;
        if (status.State != CaptureState.Capturing)
        {
            Notify(Text.NothingToClip, OverlayTone.Problem, 3, Cue.Problem);
            return;
        }
        var utc = Clock.ToUtc(ticks);
        ThreadPool.UnsafeQueueUserWorkItem(_ =>
        {
            try
            {
                _marks.Add(utc, status.Game);
                Notify(Text.MarkAdded, OverlayTone.Success, 2, Cue.Saved);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Warn("repères", e.Message);
                Notify(Text.MarkFailed, OverlayTone.Problem, 3, Cue.Problem);
            }
        }, null);
    }

    private void AskDelete(long now)
    {
        _toDelete = _lastFile is { } file && File.Exists(file) ? file : null;
        _deleteAskedAt = now;
        if (_toDelete is null) Notify(Text.NothingToDelete, OverlayTone.Problem, 3, Cue.Problem);
        else Notify(Text.DeleteQuestion, OverlayTone.Neutral, DeleteAnswerTime.TotalSeconds, Cue.Pressed);
    }

    private void DeleteLast()
    {
        string file = _toDelete!;
        _toDelete = null;
        bool done = FolderDialogs.Recycle(file);
        Log.Info("voix", $"{(done ? "Mis à la corbeille" : "Suppression refusée")} : {file}");
        if (done) _lastFile = null;
        Notify(done ? Text.Deleted : Text.DeleteFailed, done ? OverlayTone.Success : OverlayTone.Problem, 3, done ? Cue.Saved : Cue.Problem);
    }

    private void OnVoiceStatus(VoiceStatus status)
    {
        if (!_voice.IsRunning) return;
        if (status == VoiceStatus.Listening) _warnedVoice = false;
        else WarnVoice();
        _voiceStatus = status;
        UpdateTray(_capture.Status);
    }

    private void WarnVoice()
    {
        if (_warnedVoice) return;
        _warnedVoice = true;
        Notify(Text.VoiceProblem, OverlayTone.Problem, 5);
    }

    private void UpdateHelpers()
    {
        if (_closed) return;
        UpdateVoice();
        _frames.Keep(_settings.Current.MeasureFrames && _capture.Status.State != CaptureState.Idle, _capture.CurrentGameProcess);
    }

    /// <summary>Écoute seulement pendant une partie.</summary>
    private void UpdateVoice()
    {
        var settings = _settings.Current;
        bool wanted = settings.VoiceEnabled && !_closed && _capture.Status.State != CaptureState.Idle;
        if (!_voice.Keep(wanted, settings)) WarnVoice();
        if (!_voice.IsRunning) _voiceStatus = VoiceStatus.Off;
        if (!settings.VoiceEnabled) _warnedVoice = false;
        UpdateTray(_capture.Status);
    }

    public void ToggleRecording()
    {
        if (!_capture.ToggleRecording(out bool started)) Notify(Text.RecordingNeedsGame, OverlayTone.Problem, 3, Cue.Problem);
        else if (started) Notify(Text.RecordingStarted, OverlayTone.Success, 2, Cue.Pressed);
    }

    public void TakeScreenshot()
    {
        bool accepted = _capture.RequestScreenshot((picture, game) =>
        {
            if (picture is null) Notify(Text.ScreenshotFailed, OverlayTone.Problem, 3, Cue.Problem);
            else ThreadPool.UnsafeQueueUserWorkItem(_ => SaveScreenshot(picture, game), null);
        });
        if (!accepted) Notify(Text.NothingToClip, OverlayTone.Problem, 3, Cue.Problem);
    }

    private unsafe void SaveScreenshot(Picture picture, string game)
    {
        using (picture)
        {
            foreach (string root in new[] { ClipsFolder(), AppPaths.RescueClips })
            {
                try
                {
                    string path = ClipNaming.BuildPath(root, game, DateTime.Now, CaptureKind.Screenshot);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    PngFile.Write(path, picture.Pixels, picture.Stride, picture.Width, picture.Height);
                    Log.Info("capture d'écran", path);
                    Notify(Text.ScreenshotSaved, OverlayTone.Success, 2, Cue.Saved);
                    return;
                }
                catch (Exception e)
                {
                    Log.Error("capture d'écran", $"Écriture impossible dans {root}", e);
                }
            }
        }
        Notify(Text.ScreenshotFailed, OverlayTone.Problem, 3, Cue.Problem);
    }

    // Événements

    private void OnClipSaved(ClipSaved clip)
    {
        string text = clip.Recovered ? Text.ClipRecovered : clip.FallbackFolder ? Text.ClipFallbackFolder : Text.ClipSaved((int)Math.Round(clip.Seconds));
        Notify(text, OverlayTone.Success, clip.FallbackFolder ? 6 : 2.5, Cue.Saved);
        Remember(clip.Path, clip.Game, clip.StartUtc, clip.Seconds);
        FreeSpace();
    }

    private void Remember(string path, string game, DateTime startUtc, double seconds)
    {
        _lastFile = path;
        if (ClipFile.FromPath(path) is not { } file) return;
        _frames.Attach(file.Key, startUtc, seconds);
        try
        {
            int count = _marks.Attach(file.Key, game, startUtc, seconds);
            if (count > 0) Log.Info("repères", $"{count} repère(s) dans {path}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warn("repères", e.Message);
        }
    }

    private void OnRecordingFinished(RecordingResult result)
    {
        if (result.Error is null) Remember(result.Path, result.Game, result.StartUtc, result.Seconds);
        if (result.Error is null) Notify(Text.RecordingStopped((int)Math.Round(result.Seconds)), OverlayTone.Success, 3, Cue.Saved);
        else Notify(Text.RecordingFailed, OverlayTone.Problem, 5, Cue.Problem);
        FreeSpace();
    }

    private void OnStatus(CaptureStatus status)
    {
        if (status.State != CaptureState.Idle) _idleSince = long.MaxValue;
        else if (_idleSince == long.MaxValue) _idleSince = Clock.Now;
        UpdateHelpers();
    }

    private void UpdateTray(CaptureStatus status)
    {
        var text = Text;
        var (state, tip) = status switch
        {
            { State: CaptureState.Idle } => (TrayState.Idle, text.TipIdle),
            { State: CaptureState.Retrying } => (TrayState.Problem, text.TipProblem),
            { Recording: true } => (TrayState.Recording, text.TipRecording(status.Game)),
            { State: CaptureState.Capturing } => (TrayState.Ready, text.TipCapturing(status.Game)),
            _ => (TrayState.Idle, text.TipIdle),
        };
        bool listening = _voiceStatus == VoiceStatus.Listening;
        _window.SetTray(state, listening ? text.TipListening(tip) : tip, listening);
    }

    private void OnCaptureStarted(string game, SessionReady ready)
    {
        LastEncoder = ready.Encoder;
        LastSize = (ready.Width, ready.Height);
        bool recently = game == _lastReadyGame && Clock.Now - _lastReadyAt < ReadyMessageInterval.Ticks;
        _lastReadyGame = game;
        _lastReadyAt = Clock.Now;

        var wanted = _settings.Current;
        if (!ready.Encoder.IsHardware && wanted.Encoder != EncoderChoice.Software)
        {
            if (_warnedSoftware.Add(game)) Notify(Text.SoftwareEncoder, OverlayTone.Problem, 7, Cue.Problem);
        }
        else if (ready.Encoder.Codec != wanted.Codec)
        {
            Notify(Text.CodecFallback(wanted.Codec == VideoCodec.Hevc ? "HEVC" : "AV1"), OverlayTone.Problem, 6);
        }
        else if (!recently)
        {
            Notify(wanted.VoiceEnabled ? Text.GameReadyVoice(wanted.ClipHotkey, wanted.VoiceIsFrench(WindowsIntegration.SystemIsFrench)) : Text.GameReady(wanted.ClipHotkey), OverlayTone.Neutral, 4);
        }
    }

    private void OnSettingsChanged(Settings before, Settings after)
    {
        if (before.ClipHotkey != after.ClipHotkey || before.RecordingHotkey != after.RecordingHotkey || before.ScreenshotHotkey != after.ScreenshotHotkey)
            _hotkeys.SetMap(after.BuildHotkeys());
        if (before.StartWithWindows != after.StartWithWindows)
            WindowsIntegration.SetAutostart(after.StartWithWindows, StartArguments.Quiet);
        if (after.StorageLimitGb > 0 && before.StorageLimitGb != after.StorageLimitGb) FreeSpace();
        _window.Post(UpdateHelpers);
        Log.Info("réglages", $"{after}");
    }

    private void OnCommand(AgentCommand command)
    {
        switch (command)
        {
            case AgentCommand.Show: OpenInterface(); break;
            case AgentCommand.Quit: MessageWindow.Quit(); break;
            case AgentCommand.Clip: SaveClip(Clock.Now); break;
            case AgentCommand.Reload: _settings.Reload(); break;
            case AgentCommand.ExportLogs: ExportLogs(); break;
            case AgentCommand.Measure: OpenMeasureTool(); break;
        }
    }

    /// <summary>Affiche un message et joue un son selon les réglages. Utilisable depuis tout fil.</summary>
    public void Notify(string message, OverlayTone tone, double seconds, Cue? cue = null)
    {
        var settings = _settings.Current;
        if (cue is { } sound && settings.Sound) Sounds.Play(sound);
        if (!settings.Overlay) return;
        _window.Post(() => _window.ShowMessage(message, tone, _capture.Status.Monitor, seconds));
    }

    // Entretien

    private void OnTick()
    {
        if (++_ticks % TicksPerReport == 0)
        {
            var sample = _meter.Read();
            Log.Info("mesure", $"RAM privée {sample.PrivateWorkingSetMb:0.0} Mo, engagée {sample.CommittedMb:0.0} Mo, " +
                               $"objets .NET {GC.GetTotalMemory(false) / 1048576.0:0.0} Mo, CPU {sample.CpuPercent:0.00} %");
        }
        UpdateHelpers();
        MaintainUpdates();
    }

    /// <summary>Supprime les plus vieux clips si la limite choisie est dépassée.</summary>
    private void FreeSpace()
    {
        int limit = _settings.Current.StorageLimitGb;
        if (limit <= 0) return;
        ThreadPool.UnsafeQueueUserWorkItem(_ =>
        {
            try
            {
                lock (_library)
                {
                    var result = StoragePurge.Run(ClipsFolder(), _library, limit * (1L << 30), DateTime.UtcNow);
                    if (result.Deleted > 0) Log.Info("purge", $"{result.Deleted} clips supprimés, {result.FreedBytes / 1048576.0:0} Mo libérés.");
                    if (!result.OverLimit) _warnedStorage = false;
                    else if (!_warnedStorage)
                    {
                        _warnedStorage = true;
                        Notify(Text.StorageFull, OverlayTone.Problem, 6);
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Warn("purge", $"Interrompue : {e.Message}");
            }
        }, null);
    }

    public void OpenInterface()
    {
        if (!InterfaceWindow.Open()) Notify(Text.InterfaceFailed, OverlayTone.Problem, 4);
    }

    private bool IsIdle => !InterfaceWindow.IsOpen && _idleSince != long.MaxValue && Clock.Now - _idleSince > IdleBeforeUpdate.Ticks && _clips.WaitIdle(TimeSpan.Zero);

    private void MaintainUpdates()
    {
        if (!_settings.Current.AutoUpdate || !IsIdle) return;
        if (_updateVersion is { } version)
        {
            if (Updates.WasAttempted(version)) return;
            Updates.MarkAttempted(version);
            InstallUpdate();
        }
        else if (_uptime.Elapsed >= _nextUpdateCheck)
        {
            CheckForUpdate(announce: false);
        }
    }

    public void CheckForUpdate(bool announce)
    {
        if (_checkingUpdate) return;
        _checkingUpdate = true;
        _nextUpdateCheck = _uptime.Elapsed + UpdateInterval;
        ThreadPool.UnsafeQueueUserWorkItem(_ =>
        {
            var (result, version) = Updates.Check();
            _window.Post(() =>
            {
                _checkingUpdate = false;
                if (result == UpdateCheck.Ready) _updateVersion = version;
                if (!announce) return;
                switch (result)
                {
                    case UpdateCheck.Ready: Notify(Text.UpdateReady(version), OverlayTone.Success, 5); break;
                    case UpdateCheck.None: Notify(Text.UpdateNone, OverlayTone.Neutral, 3); break;
                    case UpdateCheck.NotInstalled: Notify(Text.UpdateNotInstalled, OverlayTone.Problem, 4); break;
                    default: Notify(Text.UpdateFailed, OverlayTone.Problem, 4); break;
                }
            });
        }, null);
    }

    public void InstallUpdate()
    {
        if (Updates.StartInstall()) MessageWindow.Quit();
        else Notify(Text.UpdateFailed, OverlayTone.Problem, 4);
    }

    public void ExportLogs() => ThreadPool.UnsafeQueueUserWorkItem(_ =>
    {
        try
        {
            string path = LogExport.Create();
            Notify(Text.LogsExported, OverlayTone.Success, 3);
            FolderDialogs.Reveal(path);
        }
        catch (Exception e)
        {
            Log.Error("journaux", "Export impossible", e);
            Notify(Text.LogsExportFailed, OverlayTone.Problem, 4);
        }
    }, null);

    public void OpenMeasureTool()
    {
        try
        {
            string tool = Path.Combine(AppContext.BaseDirectory, "ArxMesure.exe");
            using var process = Process.Start(new ProcessStartInfo(tool) { UseShellExecute = true });
        }
        catch (Exception e)
        {
            Log.Error("mesure", "Outil de mesure non lancé", e);
        }
    }

    /// <summary>
    /// Ferme dans l'ordre : les clips demandés d'abord, pendant que la capture tourne encore, puis la
    /// capture et l'enregistrement, et le tampon en dernier.
    /// </summary>
    private void Close()
    {
        if (_closed) return;
        _closed = true;
        Log.Info("agent", "Fermeture.");
        _hotkeys.Dispose();
        _voice.Dispose();
        if (!_clips.WaitIdle(TimeSpan.FromSeconds(60))) Log.Warn("agent", "Sauvegardes inachevées : reprise au prochain lancement.");
        _capture.Dispose();
        _clips.Dispose();
        _frames.Dispose();
        _capture.ReleaseBuffer();
        _meter.Dispose();
        _window.Dispose();
        Log.Info("agent", $"Fermé après {_uptime.Elapsed.TotalMinutes:0} min.");
    }

    public void Dispose() => Close();
}
