using Arx.Core.Audio;
using Arx.Core.Replay;
using FFmpeg.AutoGen.Abstractions;

namespace Arx.Media;

/// <summary>Encode une piste en AAC, par blocs de 1024 échantillons stéréo.</summary>
public sealed unsafe class AudioEncoder : IDisposable
{
    private readonly byte _stream;
    private readonly EncodedPacketHandler _output;
    private AVCodecContext* _context;
    private AVPacket* _packet;
    private AVFrame* _frame;

    public AudioEncoder(byte stream, int bitrate, EncodedPacketHandler output)
    {
        _stream = stream;
        _output = output;
        try
        {
            var codec = FF.avcodec_find_encoder_by_name("aac");
            if (codec == null) throw new FFmpegException("aac absent de ce build", FF.Eof);
            _context = FF.avcodec_alloc_context3(codec);
            _packet = FF.av_packet_alloc();
            _frame = FF.av_frame_alloc();
            if (_context == null || _packet == null || _frame == null) throw new OutOfMemoryException();
            _context->sample_fmt = AVSampleFormat.AV_SAMPLE_FMT_FLTP;
            _context->sample_rate = AudioFormat.Rate;
            _context->time_base = new AVRational { num = 1, den = AudioFormat.Rate };
            _context->bit_rate = bitrate;
            _context->thread_count = 1;
            _context->flags |= FF.FlagGlobalHeader;
            FF.av_channel_layout_default(&_context->ch_layout, AudioFormat.Channels);
            FFmpegException.Check(FF.avcodec_open2(_context, codec, null), "Ouverture de l'encodeur AAC");

            _frame->format = (int)AVSampleFormat.AV_SAMPLE_FMT_FLTP;
            _frame->nb_samples = AudioFormat.BlockFrames;
            _frame->sample_rate = AudioFormat.Rate;
            FF.av_channel_layout_default(&_frame->ch_layout, AudioFormat.Channels);
            FFmpegException.Check(FF.av_frame_get_buffer(_frame, 0), "Allocation d'un bloc de son");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public byte[] ExtraData => new ReadOnlySpan<byte>(_context->extradata, _context->extradata_size).ToArray();

    /// <param name="samples">Un bloc entrelacé de <see cref="AudioFormat.BlockFrames"/> échantillons par voie.</param>
    /// <param name="startFrame">Position du premier échantillon depuis le début de l'époque.</param>
    public void Encode(ReadOnlySpan<float> samples, long startFrame)
    {
        FFmpegException.Check(FF.av_frame_make_writable(_frame), "Préparation d'un bloc de son");
        float* left = (float*)_frame->data[0], right = (float*)_frame->data[1];
        for (int i = 0; i < AudioFormat.BlockFrames; i++)
        {
            left[i] = samples[2 * i];
            right[i] = samples[2 * i + 1];
        }
        _frame->pts = startFrame;
        FFmpegException.Check(FF.avcodec_send_frame(_context, _frame), "Envoi d'un bloc de son");
        Receive();
    }

    public void Flush()
    {
        if (FF.avcodec_send_frame(_context, null) >= 0) Receive();
    }

    private void Receive()
    {
        while (true)
        {
            int result = FF.avcodec_receive_packet(_context, _packet);
            if (result == FF.EAgain || result == FF.Eof) return;
            FFmpegException.Check(result, "Réception d'un bloc de son");
            try
            {
                // Le premier paquet ne sert qu'à amorcer le décodeur : il précède le début de l'époque.
                if (_packet->pts < 0) continue;
                long pts = AudioFormat.MediaFromFrames(_packet->pts);
                var header = new PacketHeader(_stream, PacketFlags.None, pts, pts, (int)AudioFormat.MediaFromFrames(AudioFormat.BlockFrames), _packet->size);
                _output(header, new ReadOnlySpan<byte>(_packet->data, _packet->size));
            }
            finally
            {
                FF.av_packet_unref(_packet);
            }
        }
    }

    public void Dispose()
    {
        fixed (AVCodecContext** context = &_context) if (_context != null) FF.avcodec_free_context(context);
        fixed (AVPacket** packet = &_packet) if (_packet != null) FF.av_packet_free(packet);
        fixed (AVFrame** frame = &_frame) if (_frame != null) FF.av_frame_free(frame);
    }
}
