using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Arx.Core.Clips;
using Arx.Core.Replay;
using Arx.Core.Util;
using FFmpeg.AutoGen.Abstractions;

namespace Arx.Media;

/// <summary>Informations glissées dans le commentaire du MP4, relues plus tard par la bibliothèque et le Multi-POV.</summary>
public sealed record ClipStamp
{
    public required int Arx { get; init; }
    public required string Game { get; init; }

    /// <summary>Heure UTC de la première image, à la précision de l'horloge de Windows.</summary>
    public required DateTime StartUtc { get; init; }
    public required string Encoder { get; init; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ClipStamp))]
internal sealed partial class MediaJson : JsonSerializerContext;

public enum Mp4Mode
{
    /// <summary>Clip écrit d'un trait, index placé au début pour une lecture immédiate en ligne.</summary>
    Clip,
    /// <summary>Enregistrement long : reste lisible même si l'agent est arrêté brutalement.</summary>
    Live,
}

/// <summary>Écrit des paquets déjà encodés dans un MP4, sans les modifier.</summary>
public sealed unsafe class Mp4File : IDisposable
{
    private const int WriteFlag = 2;
    private const int FlushPackets = 0x200;
    private const int DefaultTrack = 1;
    private bool _hasAudio;
    private AVFormatContext* _context;
    private AVPacket* _packet;
    private readonly AVRational[] _timeBases;
    private readonly bool[] _isAudio;
    private bool _headerWritten;

    public Mp4File(EpochInfo epoch, DateTime startUtc, string path, Mp4Mode mode)
    {
        _timeBases = new AVRational[epoch.Streams.Length];
        _isAudio = [.. epoch.Streams.Select(s => s.Kind == StreamKind.Audio)];
        try
        {
            Open(epoch, startUtc, path, mode);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public long Bytes { get; private set; }

    private void Open(EpochInfo epoch, DateTime startUtc, string path, Mp4Mode mode)
    {
        fixed (AVFormatContext** context = &_context)
            FFmpegException.Check(FF.avformat_alloc_output_context2(context, null, "mp4", path), "Préparation du MP4");
        _packet = FF.av_packet_alloc();
        if (_packet == null) throw new OutOfMemoryException();

        foreach (var info in epoch.Streams) AddStream(info);

        var stamp = new ClipStamp { Arx = 1, Game = epoch.Game, StartUtc = startUtc, Encoder = epoch.Encoder };
        SetMetadata("title", epoch.Game);
        SetMetadata("comment", JsonSerializer.Serialize(stamp, MediaJson.Default.ClipStamp));
        SetMetadata("creation_time", startUtc.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture));

        FFmpegException.Check(FF.avio_open(&_context->pb, path, WriteFlag), $"Création de {path}");

        // Chaque fragment part aussitôt vers le disque : c'est ce qui survit à un arrêt brutal.
        if (mode == Mp4Mode.Live) _context->flags |= FlushPackets;

        AVDictionary* options = null;
        FF.av_dict_set(&options, "movflags", mode == Mp4Mode.Clip ? "+faststart" : "+hybrid_fragmented+frag_keyframe", 0);
        int result = FF.avformat_write_header(_context, &options);
        FF.av_dict_free(&options);
        FFmpegException.Check(result, "Écriture de l'en-tête MP4");
        _headerWritten = true;
        for (int i = 0; i < _timeBases.Length; i++) _timeBases[i] = _context->streams[i]->time_base;
    }

    private void AddStream(StreamInfo info)
    {
        var stream = FF.avformat_new_stream(_context, null);
        if (stream == null) throw new OutOfMemoryException();
        if (info.Kind == StreamKind.Audio)
        {
            AddAudio(stream, info);
            return;
        }
        stream->time_base = new AVRational { num = 1, den = MediaTime.Rate };
        stream->avg_frame_rate = new AVRational { num = info.Fps, den = 1 };

        var parameters = stream->codecpar;
        parameters->codec_type = AVMediaType.AVMEDIA_TYPE_VIDEO;
        parameters->codec_id = info.Codec switch
        {
            "h264" => AVCodecID.AV_CODEC_ID_H264,
            "hevc" => AVCodecID.AV_CODEC_ID_HEVC,
            "av1" => AVCodecID.AV_CODEC_ID_AV1,
            _ => throw new NotSupportedException($"Codec inconnu : {info.Codec}"),
        };
        // « hvc1 » plutôt que « hev1 » : seule forme lue par les appareils Apple.
        if (info.Codec == "hevc") parameters->codec_tag = 'h' | 'v' << 8 | 'c' << 16 | '1' << 24;
        parameters->width = info.Width;
        parameters->height = info.Height;
        parameters->format = (int)AVPixelFormat.AV_PIX_FMT_YUV420P;
        parameters->color_range = AVColorRange.AVCOL_RANGE_MPEG;
        parameters->color_space = AVColorSpace.AVCOL_SPC_BT709;
        parameters->color_primaries = AVColorPrimaries.AVCOL_PRI_BT709;
        parameters->color_trc = AVColorTransferCharacteristic.AVCOL_TRC_BT709;
        parameters->chroma_location = AVChromaLocation.AVCHROMA_LOC_LEFT;

        SetExtraData(parameters, info.ExtraData);
        if (_context->nb_streams == 1) stream->disposition |= DefaultTrack;
    }

    private void AddAudio(AVStream* stream, StreamInfo info)
    {
        stream->time_base = new AVRational { num = 1, den = info.SampleRate };
        var parameters = stream->codecpar;
        parameters->codec_type = AVMediaType.AVMEDIA_TYPE_AUDIO;
        parameters->codec_id = info.Codec == "aac" ? AVCodecID.AV_CODEC_ID_AAC : throw new NotSupportedException($"Codec inconnu : {info.Codec}");
        parameters->sample_rate = info.SampleRate;
        parameters->frame_size = 1024;
        parameters->format = (int)AVSampleFormat.AV_SAMPLE_FMT_FLTP;
        FF.av_channel_layout_default(&parameters->ch_layout, info.Channels);
        SetExtraData(parameters, info.ExtraData);

        // Une seule piste active : un lecteur ordinaire joue le mixage, sans empiler les autres.
        if (!_hasAudio) stream->disposition |= DefaultTrack;
        _hasAudio = true;
        FF.av_dict_set(&stream->metadata, "handler_name", "arx-" + (info.Role ?? AudioRole.Mix).ToString().ToLowerInvariant(), 0);
        FF.av_dict_set(&stream->metadata, "title", (info.Role ?? AudioRole.Mix).ToString(), 0);
    }

    private static void SetExtraData(AVCodecParameters* parameters, byte[] data)
    {
        const int padding = 64;
        parameters->extradata = (byte*)FF.av_mallocz((nuint)(data.Length + padding));
        if (parameters->extradata == null) throw new OutOfMemoryException();
        data.CopyTo(new Span<byte>(parameters->extradata, data.Length));
        parameters->extradata_size = data.Length;
    }

    private void SetMetadata(string key, string value) => FF.av_dict_set(&_context->metadata, key, value, 0);

    public void Write(in PacketHeader header, ReadOnlySpan<byte> payload)
    {
        FFmpegException.Check(FF.av_new_packet(_packet, payload.Length), "Allocation d'un paquet");
        try
        {
            payload.CopyTo(new Span<byte>(_packet->data, payload.Length));
            var target = _timeBases[header.Stream];
            _packet->stream_index = header.Stream;
            _packet->pts = Rescale(header.Pts, target);
            _packet->dts = Rescale(header.Dts, target);
            _packet->duration = Rescale(header.Duration, target);
            _packet->flags = header.IsKey || _isAudio[header.Stream] ? FF.PacketKey : 0;
            // Le son arrive un peu après l'image : FFmpeg remet les deux dans l'ordre du temps.
            FFmpegException.Check(FF.av_interleaved_write_frame(_context, _packet), "Écriture d'une image dans le MP4");
            Bytes += payload.Length;
        }
        finally
        {
            FF.av_packet_unref(_packet);
        }
    }

    private static long Rescale(long value, AVRational target) =>
        (long)((Int128)value * target.den / ((long)target.num * MediaTime.Rate));

    /// <summary>Finalise le fichier. Sans cet appel, un clip est inutilisable.</summary>
    public void Finish()
    {
        if (!_headerWritten) return;
        _headerWritten = false;
        FFmpegException.Check(FF.av_write_trailer(_context), "Finalisation du MP4");
        // Les erreurs d'écriture différées (disque plein) ne sont visibles qu'ici.
        FFmpegException.Check(_context->pb->error, "Écriture du MP4 sur le disque");
        FFmpegException.Check(FF.avio_closep(&_context->pb), "Fermeture du MP4");
    }

    public void Dispose()
    {
        fixed (AVPacket** packet = &_packet) if (_packet != null) FF.av_packet_free(packet);
        if (_context == null) return;
        if (_context->pb != null) FF.avio_closep(&_context->pb);
        FF.avformat_free_context(_context);
        _context = null;
    }
}

/// <summary>Assemble un clip à partir des segments du buffer.</summary>
public sealed class Mp4ClipWriter : IClipWriter
{
    public void Write(ClipContent content, string path)
    {
        using var file = new Mp4File(content.Epoch, content.StartUtc, path, Mp4Mode.Clip);
        foreach (var packet in content.Packets) file.Write(packet.Header, packet.Payload.Span);
        file.Finish();
    }
}
