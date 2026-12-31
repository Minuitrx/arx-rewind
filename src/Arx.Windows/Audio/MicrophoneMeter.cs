using Arx.Core.Audio;
using Arx.Core.Config;
using Arx.Core.Util;
using TerraFX.Interop.Windows;

namespace Arx.Windows.Audio;

/// <summary>Mesure le micro avec les réglages en cours, sans rien enregistrer. N'existe que pendant un test.</summary>
public sealed class MicrophoneMeter : IDisposable
{
    private const int Block = 512;
    private readonly ManualResetEvent _stop = new(false);
    private readonly Thread _thread;
    private volatile Settings _settings;
    private double _level;

    public MicrophoneMeter(Settings settings)
    {
        _settings = settings;
        _thread = new Thread(Run) { IsBackground = true, Name = "Vumètre" };
        _thread.Start();
    }

    /// <summary>Crête la plus récente, après réduction de bruit et gain.</summary>
    public double Level => Volatile.Read(ref _level);
    public string? Problem { get; private set; }
    public void Update(Settings settings) => _settings = settings;

    private unsafe void Run()
    {
        Win32.CoInitializeEx(null, (uint)COINIT.COINIT_MULTITHREADED);
        try
        {
            while (!_stop.WaitOne(0)) Listen(_settings.MicrophoneDevice);
        }
        catch (Exception e) when (e is WindowsApiException or UnauthorizedAccessException)
        {
            Problem = e.Message;
            Volatile.Write(ref _level, 0);
            Log.Warn("vumètre", e.Message);
        }
        finally
        {
            Win32.CoUninitialize();
        }
    }

    private void Listen(string? device)
    {
        using var reader = AudioReader.OpenMicrophone(device);
        var timeline = new AudioTimeline();
        var reducer = new NoiseReducer();
        var samples = new float[Block * AudioFormat.Channels];
        long origin = Clock.Now, read = 0;
        while (!_stop.WaitOne(20))
        {
            var settings = _settings;
            if (settings.MicrophoneDevice != device || !reader.Drain(timeline, origin)) return;
            long ready = AudioFormat.FramesFromTicks(Clock.Now - origin - Clock.Seconds(0.08));
            float peak = 0;
            bool any = false;
            for (; read + Block <= ready; read += Block)
            {
                timeline.Read(read, samples);
                if (settings.NoiseReduction) reducer.Process(samples);
                foreach (float value in samples) peak = Math.Max(peak, Math.Abs(value));
                any = true;
            }
            if (any) Volatile.Write(ref _level, peak * AudioMath.FromDecibels(settings.MicrophoneGainDb));
        }
    }

    public void Dispose()
    {
        _stop.Set();
        _thread.Join(2000);
        _stop.Dispose();
    }
}
