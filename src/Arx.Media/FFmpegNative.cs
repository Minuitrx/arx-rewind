using System.Runtime.InteropServices;
using FFmpeg.AutoGen.Abstractions;

namespace Arx.Media;

/// <summary>Fonctions FFmpeg utilisées, déclarées à la main pour rester compatibles avec NativeAOT.</summary>
internal static unsafe partial class FF
{
    private const string Codec = "avcodec";
    private const string Format = "avformat";
    private const string Util = "avutil";

    public const int EAgain = -11;
    public const int Eof = -541478725; // -MKTAG('E','O','F',' ')
    public const long NoPts = unchecked((long)0x8000000000000000);
    public const int FlagLowDelay = 1 << 19;
    public const int FlagGlobalHeader = 1 << 22;
    public const int PacketKey = 1;
    public const int HwMapDirect = 1 << 4;

    [LibraryImport(Util)] public static partial uint avutil_version();
    [LibraryImport(Util)] public static partial void av_log_set_level(int level);
    [LibraryImport(Util)] public static partial void av_log_set_callback(delegate* unmanaged[Cdecl]<void*, int, byte*, void*, void> callback);
    [LibraryImport(Util)] public static partial int av_log_format_line2(void* source, int level, byte* format, void* arguments, byte* line, int size, int* printPrefix);
    [LibraryImport(Util)] public static partial int av_strerror(int error, byte* buffer, nuint size);
    [LibraryImport(Util)] public static partial void* av_mallocz(nuint size);
    [LibraryImport(Util)] public static partial void* av_memdup(void* data, nuint size);
    [LibraryImport(Util, StringMarshalling = StringMarshalling.Utf8)] public static partial int av_opt_set(void* target, string name, string value, int flags);
    [LibraryImport(Util, StringMarshalling = StringMarshalling.Utf8)] public static partial int av_dict_set(AVDictionary** dictionary, string key, string value, int flags);
    [LibraryImport(Util)] public static partial void av_dict_free(AVDictionary** dictionary);
    [LibraryImport(Util)] public static partial AVFrame* av_frame_alloc();
    [LibraryImport(Util)] public static partial void av_frame_free(AVFrame** frame);
    [LibraryImport(Util)] public static partial void av_frame_unref(AVFrame* frame);
    [LibraryImport(Util)] public static partial int av_frame_get_buffer(AVFrame* frame, int align);
    [LibraryImport(Util)] public static partial int av_frame_is_writable(AVFrame* frame);
    [LibraryImport(Util)] public static partial AVBufferRef* av_buffer_ref(AVBufferRef* buffer);
    [LibraryImport(Util)] public static partial void av_buffer_unref(AVBufferRef** buffer);
    [LibraryImport(Util)] public static partial AVBufferRef* av_hwdevice_ctx_alloc(AVHWDeviceType type);
    [LibraryImport(Util)] public static partial int av_hwdevice_ctx_init(AVBufferRef* context);
    [LibraryImport(Util)] public static partial int av_hwdevice_ctx_create_derived(AVBufferRef** target, AVHWDeviceType type, AVBufferRef* source, int flags);
    [LibraryImport(Util)] public static partial AVBufferRef* av_hwframe_ctx_alloc(AVBufferRef* device);
    [LibraryImport(Util)] public static partial int av_hwframe_ctx_init(AVBufferRef* context);
    [LibraryImport(Util)] public static partial int av_hwframe_ctx_create_derived(AVBufferRef** target, AVPixelFormat format, AVBufferRef* device, AVBufferRef* source, int flags);
    [LibraryImport(Util)] public static partial int av_hwframe_get_buffer(AVBufferRef* context, AVFrame* frame, int flags);
    [LibraryImport(Util)] public static partial int av_hwframe_map(AVFrame* target, AVFrame* source, int flags);

    [LibraryImport(Codec)] public static partial uint avcodec_version();
    [LibraryImport(Codec, StringMarshalling = StringMarshalling.Utf8)] public static partial AVCodec* avcodec_find_encoder_by_name(string name);
    [LibraryImport(Codec)] public static partial AVCodecContext* avcodec_alloc_context3(AVCodec* codec);
    [LibraryImport(Codec)] public static partial void avcodec_free_context(AVCodecContext** context);
    [LibraryImport(Codec)] public static partial int avcodec_open2(AVCodecContext* context, AVCodec* codec, AVDictionary** options);
    [LibraryImport(Codec)] public static partial int avcodec_send_frame(AVCodecContext* context, AVFrame* frame);
    [LibraryImport(Codec)] public static partial int avcodec_receive_packet(AVCodecContext* context, AVPacket* packet);
    [LibraryImport(Codec)] public static partial AVPacket* av_packet_alloc();
    [LibraryImport(Codec)] public static partial void av_packet_free(AVPacket** packet);
    [LibraryImport(Codec)] public static partial void av_packet_unref(AVPacket* packet);
    [LibraryImport(Codec)] public static partial int av_new_packet(AVPacket* packet, int size);

    [LibraryImport(Util)] public static partial void av_channel_layout_default(AVChannelLayout* layout, int channels);
    [LibraryImport(Util)] public static partial int av_frame_make_writable(AVFrame* frame);
    [LibraryImport(Format)] public static partial int av_interleaved_write_frame(AVFormatContext* context, AVPacket* packet);

    [LibraryImport(Format, StringMarshalling = StringMarshalling.Utf8)] public static partial int avformat_alloc_output_context2(AVFormatContext** context, void* format, string formatName, string? fileName);
    [LibraryImport(Format)] public static partial void avformat_free_context(AVFormatContext* context);
    [LibraryImport(Format)] public static partial AVStream* avformat_new_stream(AVFormatContext* context, AVCodec* codec);
    [LibraryImport(Format)] public static partial int avformat_write_header(AVFormatContext* context, AVDictionary** options);
    [LibraryImport(Format)] public static partial int av_write_frame(AVFormatContext* context, AVPacket* packet);
    [LibraryImport(Format)] public static partial int av_write_trailer(AVFormatContext* context);
    [LibraryImport(Format, StringMarshalling = StringMarshalling.Utf8)] public static partial int avio_open(AVIOContext** context, string url, int flags);
    [LibraryImport(Format)] public static partial int avio_closep(AVIOContext** context);
}

/// <summary>Miroir de AVD3D11VADeviceContext (libavutil/hwcontext_d3d11va.h, FFmpeg 8.1).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct D3D11DeviceContextMirror
{
    public nint Device;
    public nint DeviceContext;
    public nint VideoDevice;
    public nint VideoContext;
    public nint Lock;
    public nint Unlock;
    public nint LockContext;
    public uint BindFlags;
    public uint MiscFlags;
}

/// <summary>Miroir de AVD3D11VAFramesContext (libavutil/hwcontext_d3d11va.h, FFmpeg 8.1).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct D3D11FramesContextMirror
{
    public nint Texture;
    public uint BindFlags;
    public uint MiscFlags;
    public nint TextureInfos;
}

public sealed class FFmpegException(string operation, int code)
    : Exception($"{operation} : {FFmpegLibrary.Describe(code)} ({code})")
{
    public int Code { get; } = code;

    internal static int Check(int result, string operation) =>
        result >= 0 ? result : throw new FFmpegException(operation, result);
}
