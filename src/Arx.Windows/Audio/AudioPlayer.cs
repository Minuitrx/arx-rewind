using Arx.Core.Audio;
using Arx.Core.Util;
using TerraFX.Interop.Windows;

namespace Arx.Windows.Audio;

/// <summary>Joue du son en 48 kHz stéréo sur la sortie par défaut. Tout appel sauf la position vient du même fil.</summary>
public sealed unsafe class AudioPlayer : IDisposable
{
    private readonly Lock _gate = new();
    private ComPtr<IAudioClient> _client;
    private ComPtr<IAudioRenderClient> _render;
    private ComPtr<IAudioClock> _clock;
    private readonly uint _size;
    private readonly ulong _frequency;
    private double _heard;
    private long _heardAt;
    private double _written;
    private bool _started;

    public AudioPlayer()
    {
        try
        {
            using var device = AudioDevices.Open(null, EDataFlow.eRender);
            device.Get()->Activate(Win32.__uuidof<IAudioClient>(), 0x17, null, (void**)_client.GetAddressOf()).Check("Sortie audio");
            WAVEFORMATEX format = new()
            {
                wFormatTag = 3, nChannels = 2, nSamplesPerSec = AudioFormat.Rate, wBitsPerSample = 32, nBlockAlign = 8, nAvgBytesPerSec = AudioFormat.Rate * 8,
            };
            _client.Get()->Initialize(AUDCLNT_SHAREMODE.AUDCLNT_SHAREMODE_SHARED, 0x88000000, Clock.Seconds(0.12), 0, &format, null).Check("Format de la sortie audio");
            _client.Get()->GetService(Win32.__uuidof<IAudioRenderClient>(), (void**)_render.GetAddressOf()).Check("Sortie audio");
            _client.Get()->GetService(Win32.__uuidof<IAudioClock>(), (void**)_clock.GetAddressOf()).Check("Horloge audio");
            uint size;
            _client.Get()->GetBufferSize(&size).Check("Tampon audio");
            _size = size;
            ulong frequency;
            _clock.Get()->GetFrequency(&frequency).Check("Horloge audio");
            _frequency = Math.Max(1, frequency);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Secondes réellement entendues, estimées entre deux relevés de la carte son.</summary>
    public double PlayedSeconds
    {
        get
        {
            lock (_gate)
                return _started ? Math.Min(_written, _heard + (Clock.Now - _heardAt) / (double)Clock.TicksPerSecond) : 0;
        }
    }

    public void Write(ReadOnlySpan<float> stereo, CancellationToken cancel)
    {
        while (stereo.Length > 0 && !cancel.IsCancellationRequested)
        {
            uint waiting;
            _client.Get()->GetCurrentPadding(&waiting).Check("Tampon audio");
            uint frames = Math.Min(_size - waiting, (uint)stereo.Length / 2);
            if (frames > 0)
            {
                float* data;
                _render.Get()->GetBuffer(frames, (byte**)&data).Check("Sortie audio");
                stereo[..((int)frames * 2)].CopyTo(new Span<float>(data, (int)frames * 2));
                _render.Get()->ReleaseBuffer(frames, 0).Check("Sortie audio");
                stereo = stereo[((int)frames * 2)..];
            }
            ulong position = 0;
            if (_started) _clock.Get()->GetPosition(&position, null).Check("Horloge audio");
            else _client.Get()->Start().Check("Lecture du son");
            lock (_gate)
            {
                _started = true;
                _written += frames / (double)AudioFormat.Rate;
                _heard = position / (double)_frequency;
                _heardAt = Clock.Now;
            }
            if (stereo.Length > 0) Thread.Sleep(6);
        }
    }

    public void Dispose()
    {
        if (_client.Get() != null) _client.Get()->Stop();
        _clock.Dispose();
        _render.Dispose();
        _client.Dispose();
    }
}
