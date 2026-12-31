using FFmpeg.AutoGen.Abstractions;

namespace Arx.Media;

/// <summary>Enregistre une image BGRA en PNG sans perte, sans la couche alpha.</summary>
public static unsafe class PngFile
{
    public static void Write(string path, byte* bgra, int stride, int width, int height)
    {
        var codec = FF.avcodec_find_encoder_by_name("png");
        if (codec == null) throw new FFmpegException("Encodeur PNG absent", FF.Eof);
        var context = FF.avcodec_alloc_context3(codec);
        var frame = FF.av_frame_alloc();
        var packet = FF.av_packet_alloc();
        try
        {
            if (context == null || frame == null || packet == null) throw new OutOfMemoryException();
            context->width = width;
            context->height = height;
            context->pix_fmt = AVPixelFormat.AV_PIX_FMT_RGB24;
            context->time_base = new AVRational { num = 1, den = 1 };
            context->compression_level = 3;
            FFmpegException.Check(FF.avcodec_open2(context, codec, null), "Ouverture de l'encodeur PNG");

            frame->format = (int)AVPixelFormat.AV_PIX_FMT_RGB24;
            frame->width = width;
            frame->height = height;
            FFmpegException.Check(FF.av_frame_get_buffer(frame, 0), "Allocation de l'image PNG");
            for (int y = 0; y < height; y++)
            {
                byte* source = bgra + (long)y * stride;
                byte* target = frame->data[0] + (long)y * frame->linesize[0];
                for (int x = 0; x < width; x++, source += 4, target += 3)
                {
                    target[0] = source[2];
                    target[1] = source[1];
                    target[2] = source[0];
                }
            }

            FFmpegException.Check(FF.avcodec_send_frame(context, frame), "Compression PNG");
            FF.avcodec_send_frame(context, null);
            FFmpegException.Check(FF.avcodec_receive_packet(context, packet), "Compression PNG");
            using var file = File.Create(path);
            file.Write(new ReadOnlySpan<byte>(packet->data, packet->size));
        }
        finally
        {
            if (packet != null) FF.av_packet_free(&packet);
            if (frame != null) FF.av_frame_free(&frame);
            if (context != null) FF.avcodec_free_context(&context);
        }
    }
}
