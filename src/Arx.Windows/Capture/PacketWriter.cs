using Arx.Core.Clips;
using Arx.Core.Replay;
using Arx.Core.Util;
using Arx.Media;

namespace Arx.Windows.Capture;

public sealed record RecordingResult(string Path, double Seconds, string? Error);

/// <summary>
/// Fil d'écriture : vide l'anneau vers le buffer et, si demandé, vers un enregistrement.
/// La capture n'attend jamais le disque.
/// </summary>
internal sealed class PacketWriter : IPacketSink, IDisposable
{
    private readonly PacketRing _ring;
    private readonly ReplayBuffer _buffer;
    private readonly Thread _thread;
    private readonly Lock _gate = new();
    private EpochInfo? _epoch;
    private string? _requestedPath;
    private bool _stopRequested;
    private Mp4File? _file;
    private string _path = "";
    private long _firstPts;
    private long _lastPts;

    public PacketWriter(PacketRing ring, ReplayBuffer buffer)
    {
        _ring = ring;
        _buffer = buffer;
        _thread = new Thread(Run) { Name = "ARX écriture", IsBackground = true };
        _thread.Start();
    }

    public event Action<RecordingResult>? RecordingFinished;

    /// <summary>À appeler avant le premier paquet.</summary>
    public void Begin(EpochInfo epoch)
    {
        lock (_gate) _epoch = epoch;
        _buffer.BeginEpoch(epoch);
    }

    public void StartRecording(string path)
    {
        lock (_gate)
        {
            _requestedPath = path;
            _stopRequested = false;
        }
    }

    public void StopRecording()
    {
        lock (_gate)
        {
            _requestedPath = null;
            _stopRequested = true;
        }
    }

    private void Run()
    {
        try
        {
            while (_ring.Drain(this, TimeSpan.FromMilliseconds(200)))
            {
                bool stop;
                lock (_gate)
                {
                    stop = _stopRequested;
                    _stopRequested = false;
                }
                if (stop) Finish(null);
            }
        }
        catch (Exception e)
        {
            Log.Error("écriture", "Le fil d'écriture s'est arrêté", e);
        }
        finally
        {
            Finish(null);
            _buffer.EndEpoch();
        }
    }

    public void OnPacket(in PacketHeader header, ReadOnlySpan<byte> payload)
    {
        _buffer.OnPacket(header, payload);
        Record(header, payload);
    }

    private void Record(in PacketHeader header, ReadOnlySpan<byte> payload)
    {
        if (_file is null)
        {
            string? path;
            EpochInfo? epoch;
            lock (_gate)
            {
                path = header.IsKey ? _requestedPath : null;
                epoch = _epoch;
                if (path is not null) _requestedPath = null;
            }
            if (path is null || epoch is null) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                _path = path;
                _firstPts = _lastPts = header.Pts;
                _file = new Mp4File(epoch, epoch.OriginUtc.AddTicks(MediaTime.ToTicks(header.Pts)), path, Mp4Mode.Live);
                Log.Info("enregistrement", $"Début : {path}");
            }
            catch (Exception e)
            {
                Log.Error("enregistrement", "Démarrage impossible", e);
                RecordingFinished?.Invoke(new RecordingResult(path, 0, e.Message));
                return;
            }
        }

        try
        {
            _file.Write(header with { Pts = header.Pts - _firstPts, Dts = header.Dts - _firstPts }, payload);
            _lastPts = header.Pts + header.Duration;
        }
        catch (Exception e)
        {
            Log.Error("enregistrement", "Écriture impossible", e);
            Finish(e.Message);
        }
    }

    private void Finish(string? error)
    {
        var file = _file;
        _file = null;
        if (file is null) return;
        try
        {
            file.Finish();
        }
        catch (Exception e)
        {
            Log.Error("enregistrement", "Finalisation impossible", e);
            error ??= e.Message;
        }
        finally
        {
            file.Dispose();
        }
        double seconds = MediaTime.ToSeconds(_lastPts - _firstPts);
        Log.Info("enregistrement", $"Fin : {_path} ({seconds:0.0} s)");
        RecordingFinished?.Invoke(new RecordingResult(_path, seconds, error));
    }

    /// <summary>Termine l'écriture de tout ce qui est déjà dans l'anneau.</summary>
    public void Dispose()
    {
        _ring.Complete();
        if (!_thread.Join(TimeSpan.FromSeconds(20))) Log.Error("écriture", "Le fil d'écriture ne s'est pas arrêté à temps.");
    }
}
