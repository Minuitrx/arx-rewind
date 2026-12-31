using Arx.Core.Audio;
using Arx.Core.Util;
using TerraFX.Interop.Windows;

namespace Arx.Windows.Audio;

/// <summary>
/// Lecture d'une source WASAPI en 48 kHz. Pour un processus, c'est le service audio de Windows qui
/// fournit le son : rien n'est ouvert ni modifié dans le jeu.
/// </summary>
public sealed unsafe class AudioReader : IDisposable
{
    private const uint Loopback = 0x00020000, EventCallback = 0x00040000, SourceQuality = 0x08000000, AutoConvert = 0x80000000;
    private const uint FlagGap = 1, FlagSilent = 2, FlagTimestampError = 4;
    private const int AccessDenied = unchecked((int)0x80070005);
    private ComPtr<IAudioClient> _client;
    private ComPtr<IAudioCaptureClient> _capture;
    private readonly int _channels;
    private HANDLE _event;
    private float[] _stereo = new float[9600];
    private bool _disposed;

    private AudioReader(int channels) => _channels = channels;

    /// <summary>Identifiant du périphérique, vide pour un processus.</summary>
    public string DeviceId { get; private init; } = "";

    /// <summary>Trous signalés par Windows lui-même : tampon plein ou service audio en retard.</summary>
    public int Gaps { get; private set; }

    /// <summary>Son d'un programme et de ses processus enfants, et de lui seul.</summary>
    public static AudioReader OpenProcess(uint processId)
    {
        var reader = new AudioReader(AudioFormat.Channels);
        try
        {
            ProcessLoopback.Activate(processId, reader._client.GetAddressOf());
            reader.Start(Loopback | EventCallback | AutoConvert | SourceQuality, Clock.Seconds(0.2));
            return reader;
        }
        catch
        {
            reader.Dispose();
            throw;
        }
    }

    /// <summary>Tout ce que joue le PC sur sa sortie par défaut.</summary>
    public static AudioReader OpenSystem() => OpenDevice(null, EDataFlow.eRender, AudioFormat.Channels, Loopback);

    /// <param name="deviceId">Nul pour le micro par défaut de Windows.</param>
    public static AudioReader OpenMicrophone(string? deviceId) => OpenDevice(deviceId, EDataFlow.eCapture, 1, 0);

    private static AudioReader OpenDevice(string? deviceId, EDataFlow flow, int channels, uint flags)
    {
        using var device = AudioDevices.Open(deviceId, flow);
        var reader = new AudioReader(channels) { DeviceId = AudioDevices.IdOf(device.Get()) };
        try
        {
            device.Get()->Activate(Win32.__uuidof<IAudioClient>(), 0x17, null, (void**)reader._client.GetAddressOf()).Check("Ouverture du périphérique audio");
            reader.Start(flags | AutoConvert | SourceQuality, Clock.Seconds(0.5));
            return reader;
        }
        catch
        {
            reader.Dispose();
            throw;
        }
    }

    private void Start(uint flags, long bufferTicks)
    {
        WAVEFORMATEX format = new()
        {
            wFormatTag = 3, // virgule flottante
            nChannels = (ushort)_channels,
            nSamplesPerSec = AudioFormat.Rate,
            wBitsPerSample = 32,
            nBlockAlign = (ushort)(4 * _channels),
            nAvgBytesPerSec = (uint)(AudioFormat.Rate * 4 * _channels),
        };
        HRESULT result = _client.Get()->Initialize(AUDCLNT_SHAREMODE.AUDCLNT_SHAREMODE_SHARED, flags, bufferTicks, 0, &format, null);
        if (result.Value == AccessDenied) throw new UnauthorizedAccessException("Windows bloque l'accès au micro (Paramètres › Confidentialité › Microphone).");
        result.Check("Préparation de la capture du son");
        if ((flags & EventCallback) != 0)
        {
            _event = Win32.CreateEventW(null, BOOL.FALSE, BOOL.FALSE, null);
            _client.Get()->SetEventHandle(_event).Check("Signal de la capture du son");
        }
        _client.Get()->GetService(Win32.__uuidof<IAudioCaptureClient>(), (void**)_capture.GetAddressOf()).Check("Lecture du son");
        _client.Get()->Start().Check("Démarrage de la capture du son");
    }

    /// <summary>
    /// Range tout ce que Windows a livré. Renvoie faux si la source a disparu : casque débranché,
    /// service audio redémarré.
    /// </summary>
    public bool Drain(AudioTimeline timeline, long originTicks)
    {
        while (true)
        {
            uint waiting;
            if (_capture.Get()->GetNextPacketSize(&waiting).Value < 0) return false;
            if (waiting == 0) return true;
            byte* data;
            uint frames, flags;
            ulong position, time;
            if (_capture.Get()->GetBuffer(&data, &frames, &flags, &position, &time).Value < 0) return false;
            if (frames > 0)
            {
                if ((flags & FlagGap) != 0) Gaps++;
                long? start = (flags & FlagTimestampError) != 0 ? null : AudioFormat.FramesFromTicks((long)time - originTicks);
                timeline.Write(start, ToStereo((float*)data, (int)frames, (flags & FlagSilent) != 0));
            }
            if (_capture.Get()->ReleaseBuffer(frames).Value < 0) return false;
        }
    }

    private ReadOnlySpan<float> ToStereo(float* data, int frames, bool silent)
    {
        int length = frames * AudioFormat.Channels;
        if (!silent && _channels == AudioFormat.Channels) return new ReadOnlySpan<float>(data, length);
        if (_stereo.Length < length) _stereo = new float[length];
        if (silent) _stereo.AsSpan(0, length).Clear();
        else for (int i = 0; i < frames; i++) _stereo[2 * i] = _stereo[2 * i + 1] = data[i];
        return _stereo.AsSpan(0, length);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_client.Get() != null) _client.Get()->Stop();
        _capture.Dispose();
        _client.Dispose();
        if (_event != HANDLE.NULL) Win32.CloseHandle(_event);
    }
}
