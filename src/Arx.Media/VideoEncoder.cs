using System.Runtime.InteropServices;
using Arx.Core.Config;
using Arx.Core.Replay;
using Arx.Core.Util;
using FFmpeg.AutoGen.Abstractions;

namespace Arx.Media;

public sealed record EncoderSettings
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required int Fps { get; init; }
    public required long Bitrate { get; init; }

    /// <summary>Écart entre deux images clés, donc précision du début des clips.</summary>
    public int KeyframeSeconds { get; init; } = 2;
}

/// <summary>Remplit une image de l'encodeur.</summary>
public interface IFrameFiller
{
    /// <summary>Copie l'image NV12 courante dans une texture Direct3D 11 de l'encodeur.</summary>
    void CopyToTexture(nint texture, int arrayIndex);

    /// <summary>Copie l'image NV12 courante en mémoire.</summary>
    unsafe void CopyToMemory(byte* luma, int lumaStride, byte* chroma, int chromaStride);
}

/// <summary>Reçoit chaque paquet encodé, sur le fil de capture.</summary>
public delegate void EncodedPacketHandler(in PacketHeader header, ReadOnlySpan<byte> payload);

/// <summary>Un encodeur FFmpeg ouvert. Utilisable depuis un seul fil.</summary>
public sealed unsafe class VideoEncoder : IDisposable
{
    private const uint BindRenderTarget = 0x20;
    private const uint BindDecoder = 0x200;
    private const uint BindVideoEncoder = 0x400;
    private const int QuickSyncPoolSize = 12;
    private const int MemoryPoolSize = 6;

    private readonly EncodedPacketHandler _output;
    private readonly int _frameDuration;
    private AVCodecContext* _context;
    private AVBufferRef* _device;
    private AVBufferRef* _frames;
    private AVBufferRef* _quickSyncDevice;
    private AVBufferRef* _quickSyncFrames;
    private AVPacket* _packet;
    private AVFrame* _frame;
    private AVFrame* _mapped;
    private readonly AVFrame*[] _memoryFrames = new AVFrame*[MemoryPoolSize];

    private VideoEncoder(EncoderCandidate candidate, EncoderSettings settings, EncodedPacketHandler output)
    {
        Candidate = candidate;
        Settings = settings;
        _output = output;
        _frameDuration = MediaTime.Rate / settings.Fps;
    }

    public EncoderCandidate Candidate { get; }
    public EncoderSettings Settings { get; }

    /// <summary>En-têtes de décodage. Vide tant que certains encodeurs n'ont pas produit d'image.</summary>
    public byte[] ExtraData => _context->extradata_size > 0
        ? new ReadOnlySpan<byte>(_context->extradata, _context->extradata_size).ToArray()
        : [];

    public string CodecName => Candidate.Codec switch
    {
        VideoCodec.H264 => "h264",
        VideoCodec.Hevc => "hevc",
        _ => "av1",
    };

    /// <summary>Ouvre un encodeur précis. Lève <see cref="FFmpegException"/> s'il n'est pas utilisable ici.</summary>
    public static VideoEncoder Open(EncoderCandidate candidate, EncoderSettings settings, nint d3d11Device, EncodedPacketHandler output)
    {
        var encoder = new VideoEncoder(candidate, settings, output);
        FFmpegLibrary.Probing = true;
        try
        {
            encoder.Initialize(d3d11Device);
            return encoder;
        }
        catch
        {
            encoder.Dispose();
            throw;
        }
        finally
        {
            FFmpegLibrary.Probing = false;
        }
    }

    private void Initialize(nint d3d11Device)
    {
        var codec = FF.avcodec_find_encoder_by_name(Candidate.Name);
        if (codec == null) throw new FFmpegException($"{Candidate.Name} absent de ce build", FF.Eof);

        _context = FF.avcodec_alloc_context3(codec);
        _packet = FF.av_packet_alloc();
        _frame = FF.av_frame_alloc();
        _mapped = FF.av_frame_alloc();
        if (_context == null || _packet == null || _frame == null || _mapped == null) throw new OutOfMemoryException();

        int peak = (int)Math.Min(Settings.Bitrate * 3 / 2, int.MaxValue);
        _context->width = Settings.Width;
        _context->height = Settings.Height;
        _context->time_base = new AVRational { num = 1, den = MediaTime.Rate };
        _context->framerate = new AVRational { num = Settings.Fps, den = 1 };
        _context->sample_aspect_ratio = new AVRational { num = 1, den = 1 };
        _context->bit_rate = Settings.Bitrate;
        _context->rc_max_rate = peak;
        _context->rc_buffer_size = peak;
        _context->gop_size = Settings.Fps * Settings.KeyframeSeconds;
        _context->max_b_frames = 0;
        _context->flags |= FF.FlagLowDelay | FF.FlagGlobalHeader;
        _context->color_range = AVColorRange.AVCOL_RANGE_MPEG;
        _context->colorspace = AVColorSpace.AVCOL_SPC_BT709;
        _context->color_primaries = AVColorPrimaries.AVCOL_PRI_BT709;
        _context->color_trc = AVColorTransferCharacteristic.AVCOL_TRC_BT709;
        _context->chroma_sample_location = AVChromaLocation.AVCHROMA_LOC_LEFT;
        if (!Candidate.IsHardware) _context->thread_count = Math.Clamp(Environment.ProcessorCount / 4, 1, 4);

        foreach (var (name, value) in Candidate.Options)
        {
            int result = FF.av_opt_set(_context->priv_data, name, value, 0);
            if (result < 0) Log.Warn("encodeur", $"{Candidate.Name} ignore l'option {name}={value} : {FFmpegLibrary.Describe(result)}");
        }

        switch (Candidate.Transfer)
        {
            case FrameTransfer.Direct3D11:
                CreateDirect3DFrames(d3d11Device, BindRenderTarget, poolSize: 0);
                _context->pix_fmt = AVPixelFormat.AV_PIX_FMT_D3D11;
                _context->hw_frames_ctx = FF.av_buffer_ref(_frames);
                break;
            case FrameTransfer.QuickSync:
                CreateDirect3DFrames(d3d11Device, BindDecoder | BindVideoEncoder, QuickSyncPoolSize);
                CreateQuickSyncFrames();
                _context->pix_fmt = AVPixelFormat.AV_PIX_FMT_QSV;
                _context->hw_frames_ctx = FF.av_buffer_ref(_quickSyncFrames);
                break;
            default:
                _context->pix_fmt = Candidate.Name == "libopenh264" ? AVPixelFormat.AV_PIX_FMT_YUV420P : AVPixelFormat.AV_PIX_FMT_NV12;
                CreateMemoryFrames();
                break;
        }

        FFmpegException.Check(FF.avcodec_open2(_context, codec, null), $"Ouverture de {Candidate.Name}");
    }

    private void CreateDirect3DFrames(nint device, uint bindFlags, int poolSize)
    {
        if (device == 0) throw new ArgumentException("Un périphérique Direct3D 11 est nécessaire.", nameof(device));
        _device = FF.av_hwdevice_ctx_alloc(AVHWDeviceType.AV_HWDEVICE_TYPE_D3D11VA);
        if (_device == null) throw new OutOfMemoryException();
        var hardware = (D3D11DeviceContextMirror*)((AVHWDeviceContext*)_device->data)->hwctx;
        Marshal.AddRef(device); // FFmpeg libère sa référence
        hardware->Device = device;
        FFmpegException.Check(FF.av_hwdevice_ctx_init(_device), "Partage du périphérique Direct3D 11");

        _frames = FF.av_hwframe_ctx_alloc(_device);
        if (_frames == null) throw new OutOfMemoryException();
        var frames = (AVHWFramesContext*)_frames->data;
        frames->format = AVPixelFormat.AV_PIX_FMT_D3D11;
        frames->sw_format = AVPixelFormat.AV_PIX_FMT_NV12;
        frames->width = Settings.Width;
        frames->height = Settings.Height;
        frames->initial_pool_size = poolSize;
        ((D3D11FramesContextMirror*)frames->hwctx)->BindFlags = bindFlags;
        FFmpegException.Check(FF.av_hwframe_ctx_init(_frames), "Création des textures d'encodage");
    }

    private void CreateQuickSyncFrames()
    {
        fixed (AVBufferRef** device = &_quickSyncDevice)
            FFmpegException.Check(FF.av_hwdevice_ctx_create_derived(device, AVHWDeviceType.AV_HWDEVICE_TYPE_QSV, _device, 0),
                "Ouverture de Quick Sync");
        fixed (AVBufferRef** frames = &_quickSyncFrames)
            FFmpegException.Check(FF.av_hwframe_ctx_create_derived(frames, AVPixelFormat.AV_PIX_FMT_QSV, _quickSyncDevice, _frames, FF.HwMapDirect),
                "Partage des textures avec Quick Sync");
    }

    private void CreateMemoryFrames()
    {
        for (int i = 0; i < _memoryFrames.Length; i++)
        {
            var frame = FF.av_frame_alloc();
            if (frame == null) throw new OutOfMemoryException();
            _memoryFrames[i] = frame;
            frame->format = (int)_context->pix_fmt;
            frame->width = Settings.Width;
            frame->height = Settings.Height;
            FFmpegException.Check(FF.av_frame_get_buffer(frame, 0), "Allocation d'une image");
        }
    }

    /// <summary>
    /// Encode l'image courante, puis transmet tout ce que l'encodeur a terminé. Renvoie faux si
    /// l'encodeur est saturé : l'image est abandonnée, sans erreur.
    /// </summary>
    public bool Encode(IFrameFiller filler, long pts, bool keyframe)
    {
        AVFrame* frame = Candidate.Transfer switch
        {
            FrameTransfer.Direct3D11 => PrepareTexture(filler),
            FrameTransfer.QuickSync => PrepareQuickSync(filler),
            _ => PrepareMemory(filler),
        };
        if (frame == null)
        {
            ReceivePackets();
            return false;
        }

        frame->pts = pts;
        frame->duration = _frameDuration;
        frame->pict_type = keyframe ? AVPictureType.AV_PICTURE_TYPE_I : AVPictureType.AV_PICTURE_TYPE_NONE;
        frame->color_range = AVColorRange.AVCOL_RANGE_MPEG;
        frame->colorspace = AVColorSpace.AVCOL_SPC_BT709;
        frame->color_primaries = AVColorPrimaries.AVCOL_PRI_BT709;
        frame->color_trc = AVColorTransferCharacteristic.AVCOL_TRC_BT709;
        frame->chroma_location = AVChromaLocation.AVCHROMA_LOC_LEFT;

        int result = FF.avcodec_send_frame(_context, frame);
        if (result == FF.EAgain)
        {
            ReceivePackets();
            result = FF.avcodec_send_frame(_context, frame);
        }
        if (Candidate.Transfer != FrameTransfer.SystemMemory)
        {
            FF.av_frame_unref(_mapped);
            FF.av_frame_unref(_frame);
        }
        ReceivePackets();
        if (result == FF.EAgain) return false;
        FFmpegException.Check(result, "Envoi d'une image à l'encodeur");
        return true;
    }

    private AVFrame* PrepareTexture(IFrameFiller filler)
    {
        FFmpegException.Check(FF.av_hwframe_get_buffer(_frames, _frame, 0), "Réservation d'une texture d'encodage");
        filler.CopyToTexture((nint)_frame->data[0], (int)_frame->data[1]);
        return _frame;
    }

    private AVFrame* PrepareQuickSync(IFrameFiller filler)
    {
        if (FF.av_hwframe_get_buffer(_frames, _frame, 0) < 0) return null; // toutes les textures sont occupées
        filler.CopyToTexture((nint)_frame->data[0], (int)_frame->data[1]);
        _mapped->format = (int)AVPixelFormat.AV_PIX_FMT_QSV;
        _mapped->hw_frames_ctx = FF.av_buffer_ref(_quickSyncFrames);
        FFmpegException.Check(FF.av_hwframe_map(_mapped, _frame, FF.HwMapDirect), "Remise d'une texture à Quick Sync");
        return _mapped;
    }

    private AVFrame* PrepareMemory(IFrameFiller filler)
    {
        AVFrame* frame = null;
        for (int i = 0; i < _memoryFrames.Length && frame == null; i++)
            if (FF.av_frame_is_writable(_memoryFrames[i]) == 1) frame = _memoryFrames[i];
        if (frame == null) return null;

        if (_context->pix_fmt == AVPixelFormat.AV_PIX_FMT_NV12)
        {
            filler.CopyToMemory(frame->data[0], frame->linesize[0], frame->data[1], frame->linesize[1]);
            return frame;
        }

        // Encodeur en trois plans : U et V sont séparés après coup.
        int chromaWidth = Settings.Width / 2, chromaHeight = Settings.Height / 2;
        _interleaved ??= new byte[Settings.Width * chromaHeight];
        fixed (byte* chroma = _interleaved)
        {
            filler.CopyToMemory(frame->data[0], frame->linesize[0], chroma, Settings.Width);
            for (int y = 0; y < chromaHeight; y++)
            {
                byte* source = chroma + y * Settings.Width;
                byte* u = frame->data[1] + y * frame->linesize[1];
                byte* v = frame->data[2] + y * frame->linesize[2];
                for (int x = 0; x < chromaWidth; x++)
                {
                    u[x] = source[2 * x];
                    v[x] = source[2 * x + 1];
                }
            }
        }
        return frame;
    }

    private byte[]? _interleaved;

    /// <summary>Transmet les paquets terminés, sans envoyer de nouvelle image.</summary>
    public void ReceivePackets()
    {
        while (true)
        {
            int result = FF.avcodec_receive_packet(_context, _packet);
            if (result == FF.EAgain || result == FF.Eof) return;
            FFmpegException.Check(result, "Réception d'une image encodée");
            try
            {
                long dts = _packet->dts == FF.NoPts ? _packet->pts : _packet->dts;
                bool key = (_packet->flags & FF.PacketKey) != 0;
                var header = new PacketHeader(0, key ? PacketFlags.Key : PacketFlags.None, _packet->pts, dts, _frameDuration, _packet->size);
                _output(header, new ReadOnlySpan<byte>(_packet->data, _packet->size));
            }
            finally
            {
                FF.av_packet_unref(_packet);
            }
        }
    }

    /// <summary>Vide l'encodeur. Il n'accepte plus d'image ensuite.</summary>
    public void Flush()
    {
        if (FF.avcodec_send_frame(_context, null) >= 0) ReceivePackets();
    }

    public void Dispose()
    {
        fixed (AVCodecContext** context = &_context) if (_context != null) FF.avcodec_free_context(context);
        fixed (AVPacket** packet = &_packet) if (_packet != null) FF.av_packet_free(packet);
        fixed (AVFrame** frame = &_mapped) if (_mapped != null) FF.av_frame_free(frame);
        fixed (AVFrame** frame = &_frame) if (_frame != null) FF.av_frame_free(frame);
        for (int i = 0; i < _memoryFrames.Length; i++)
        {
            AVFrame* frame = _memoryFrames[i];
            if (frame != null) FF.av_frame_free(&frame);
            _memoryFrames[i] = null;
        }
        fixed (AVBufferRef** buffer = &_quickSyncFrames) if (_quickSyncFrames != null) FF.av_buffer_unref(buffer);
        fixed (AVBufferRef** buffer = &_quickSyncDevice) if (_quickSyncDevice != null) FF.av_buffer_unref(buffer);
        fixed (AVBufferRef** buffer = &_frames) if (_frames != null) FF.av_buffer_unref(buffer);
        fixed (AVBufferRef** buffer = &_device) if (_device != null) FF.av_buffer_unref(buffer);
    }
}
