using Arx.Core.Util;
using Arx.Windows;
using TerraFX.Interop.Windows;
using Win32 = TerraFX.Interop.Windows.Windows;

/// <summary>Joue un bip de 50 ms à un instant précis de chaque seconde, pour mesurer la synchro du son et de l'image.</summary>
internal sealed unsafe class TonePlayer : IDisposable
{
    private const int Rate = 48_000;
    private readonly double _hertz;
    private readonly double _offset;
    private readonly Thread _thread;
    private volatile bool _stop;

    public TonePlayer(double hertz, double offset)
    {
        _hertz = hertz;
        _offset = offset;
        _thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.Highest };
        _thread.Start();
    }

    private void Run()
    {
        try
        {
            Play();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Son du faux jeu indisponible : {e.Message}");
        }
    }

    private void Play()
    {
        Win32.CoInitializeEx(null, 0).Check("COM");
        var enumeratorClass = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        using ComPtr<IMMDeviceEnumerator> enumerator = default;
        Win32.CoCreateInstance(&enumeratorClass, null, 0x17, Win32.__uuidof<IMMDeviceEnumerator>(), (void**)enumerator.GetAddressOf()).Check("Audio");
        using ComPtr<IMMDevice> device = default;
        enumerator.Get()->GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eConsole, device.GetAddressOf()).Check("Sortie audio");
        using ComPtr<IAudioClient> client = default;
        device.Get()->Activate(Win32.__uuidof<IAudioClient>(), 0x17, null, (void**)client.GetAddressOf()).Check("Sortie audio");
        WAVEFORMATEX format = new() { wFormatTag = 3, nChannels = 2, nSamplesPerSec = Rate, wBitsPerSample = 32, nBlockAlign = 8, nAvgBytesPerSec = Rate * 8 };
        client.Get()->Initialize(AUDCLNT_SHAREMODE.AUDCLNT_SHAREMODE_SHARED, 0x88000000, Clock.Seconds(0.06), 0, &format, null).Check("Format audio");
        using ComPtr<IAudioRenderClient> render = default;
        client.Get()->GetService(Win32.__uuidof<IAudioRenderClient>(), (void**)render.GetAddressOf()).Check("Rendu audio");
        uint size;
        client.Get()->GetBufferSize(&size).Check("Tampon audio");
        client.Get()->Start().Check("Lecture");
        long next = long.MinValue;
        while (!_stop)
        {
            uint padding;
            client.Get()->GetCurrentPadding(&padding).Check("Tampon audio");
            uint free = size - padding;
            if (free > 0)
            {
                // L'échantillon écrit maintenant sera entendu après ceux qui attendent déjà.
                long expected = (long)((Int128)Clock.Now * Rate / Clock.TicksPerSecond) + padding;
                if (next == long.MinValue || Math.Abs(expected - next) > 240) next = expected;
                float* data;
                render.Get()->GetBuffer(free, (byte**)&data).Check("Rendu audio");
                for (uint i = 0; i < free; i++, next++)
                {
                    long inSecond = (next - (long)(_offset * Rate)) % Rate;
                    data[2 * i] = data[2 * i + 1] = inSecond < Rate / 20 ? (float)(0.5 * Math.Sin(2 * Math.PI * _hertz * inSecond / Rate)) : 0;
                }
                render.Get()->ReleaseBuffer(free, 0).Check("Rendu audio");
            }
            Thread.Sleep(8);
        }
    }

    public void Dispose()
    {
        _stop = true;
        _thread.Join(1000);
    }
}
