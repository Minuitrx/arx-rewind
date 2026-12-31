using Arx.Core.Config;

namespace Arx.Media;

/// <summary>Façon de remettre une image à l'encodeur.</summary>
public enum FrameTransfer
{
    /// <summary>Texture Direct3D 11, sans passer par la RAM.</summary>
    Direct3D11,
    /// <summary>Texture Direct3D 11 présentée à Quick Sync comme une surface Intel.</summary>
    QuickSync,
    /// <summary>Image NV12 en RAM. Plus coûteux.</summary>
    SystemMemory,
}

public sealed record EncoderCandidate(
    string Name, EncoderChoice Family, VideoCodec Codec, FrameTransfer Transfer,
    IReadOnlyList<(string Name, string Value)> Options)
{
    public bool IsHardware => Family != EncoderChoice.Software;

    public string Label => Family switch
    {
        EncoderChoice.Amf => "AMD AMF",
        EncoderChoice.Nvenc => "NVIDIA NVENC",
        EncoderChoice.Qsv => "Intel Quick Sync",
        _ => "processeur",
    } + $" ({Name}, {Transfer switch
    {
        FrameTransfer.SystemMemory => "via la RAM",
        _ => "sur le GPU",
    }})";
}

/// <summary>Encodeurs possibles, dans l'ordre où les essayer.</summary>
public static class EncoderCatalog
{
    public const uint VendorAmd = 0x1002;
    public const uint VendorNvidia = 0x10DE;
    public const uint VendorIntel = 0x8086;

    public static EncoderChoice FamilyOf(uint vendorId) => vendorId switch
    {
        VendorAmd => EncoderChoice.Amf,
        VendorNvidia => EncoderChoice.Nvenc,
        VendorIntel => EncoderChoice.Qsv,
        _ => EncoderChoice.Software,
    };

    /// <summary>
    /// Le GPU qui affiche le jeu d'abord, sans copie. Les autres GPU ensuite, via la RAM.
    /// Un format indisponible retombe sur H.264 avant de passer au processeur.
    /// </summary>
    public static IReadOnlyList<EncoderCandidate> Plan(VideoCodec codec, EncoderChoice choice, uint displayVendor)
    {
        var display = FamilyOf(displayVendor);
        EncoderChoice[] families = choice switch
        {
            EncoderChoice.Software => [],
            EncoderChoice.Auto => [display, EncoderChoice.Nvenc, EncoderChoice.Amf, EncoderChoice.Qsv],
            _ => [choice, display, EncoderChoice.Nvenc, EncoderChoice.Amf, EncoderChoice.Qsv],
        };

        var plan = new List<EncoderCandidate>();
        VideoCodec[] codecs = codec == VideoCodec.H264 ? [VideoCodec.H264] : [codec, VideoCodec.H264];
        foreach (var wanted in codecs)
        {
            foreach (var family in families.Distinct().Where(f => f != EncoderChoice.Software))
            {
                if (family == display) plan.Add(Hardware(family, wanted, onGpu: true));
                plan.Add(Hardware(family, wanted, onGpu: false));
            }
        }
        plan.Add(new EncoderCandidate("h264_mf", EncoderChoice.Software, VideoCodec.H264, FrameTransfer.SystemMemory,
            [("rate_control", "pc_vbr"), ("scenario", "display_remoting"), ("hw_encoding", "0")]));
        plan.Add(new EncoderCandidate("libopenh264", EncoderChoice.Software, VideoCodec.H264, FrameTransfer.SystemMemory,
            [("allow_skip_frames", "0"), ("rc_mode", "bitrate")]));
        return plan;
    }

    private static EncoderCandidate Hardware(EncoderChoice family, VideoCodec codec, bool onGpu)
    {
        string prefix = codec switch { VideoCodec.H264 => "h264", VideoCodec.Hevc => "hevc", _ => "av1" };
        return family switch
        {
            EncoderChoice.Amf => new EncoderCandidate($"{prefix}_amf", family, codec,
                onGpu ? FrameTransfer.Direct3D11 : FrameTransfer.SystemMemory, Amf(codec)),
            EncoderChoice.Nvenc => new EncoderCandidate($"{prefix}_nvenc", family, codec,
                onGpu ? FrameTransfer.Direct3D11 : FrameTransfer.SystemMemory, Nvenc(codec)),
            _ => new EncoderCandidate($"{prefix}_qsv", family, codec,
                onGpu ? FrameTransfer.QuickSync : FrameTransfer.SystemMemory, Qsv(codec)),
        };
    }

    // Partout : pas d'images B ni d'analyse préalable, qui utiliseraient les unités de calcul du jeu.

    private static (string, string)[] Amf(VideoCodec codec)
    {
        var options = new List<(string, string)>
        {
            ("usage", "transcoding"), ("quality", "balanced"), ("rc", "vbr_peak"),
            ("preanalysis", "0"), ("forced_idr", "1"), ("async_depth", "8"),
        };
        if (codec != VideoCodec.Av1) options.Add(("preencode", "0"));
        if (codec == VideoCodec.H264) options.Add(("profile", "high"));
        if (codec == VideoCodec.Hevc) options.Add(("gops_per_idr", "1"));
        return [.. options];
    }

    private static (string, string)[] Nvenc(VideoCodec codec)
    {
        var options = new List<(string, string)>
        {
            ("preset", "p4"), ("tune", "hq"), ("rc", "vbr"), ("multipass", "disabled"),
            ("rc-lookahead", "0"), ("spatial-aq", "1"), ("forced-idr", "1"), ("delay", "3"), ("surfaces", "8"),
        };
        if (codec == VideoCodec.H264) options.Add(("profile", "high"));
        return [.. options];
    }

    private static (string, string)[] Qsv(VideoCodec codec)
    {
        var options = new List<(string, string)>
        {
            ("preset", "medium"), ("async_depth", "4"), ("forced_idr", "1"),
        };
        if (codec != VideoCodec.Av1) options.Add(("scenario", "gamestreaming"));
        if (codec == VideoCodec.H264) options.Add(("profile", "high"));
        return [.. options];
    }
}
