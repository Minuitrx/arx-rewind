using System.Text;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.DirectX;

namespace Arx.Windows.Graphics;

internal static unsafe class Shaders
{
    /// <summary>
    /// Conversion vers NV12 BT.709 en plage limitée, avec mise à l'échelle. En HDR, l'image linéaire
    /// est ramenée en SDR avec une compression douce des hautes lumières.
    /// </summary>
    public const string Source = """
        Texture2D Image : register(t0);
        SamplerState Smooth : register(s0);

        cbuffer Settings : register(b0)
        {
            float2 Origin;    // coin de la zone utile, en coordonnées de texture
            float2 Extent;    // taille de la zone utile
            float2 Low;       // limites de lecture, pour ne pas déborder sur le cadre de la fenêtre
            float2 High;
            float2 Pixel;     // un pixel de sortie, en coordonnées de texture
            float HdrScale;   // 0 en SDR, sinon facteur ramenant le blanc du bureau à 1
            float Spread;     // 1 si l'image est réduite : lecture en quatre points
        };

        struct Vertex { float4 Position : SV_Position; float2 Uv : TEXCOORD0; };

        Vertex FullScreen(uint id : SV_VertexID)
        {
            float2 corner = float2((id << 1) & 2, id & 2);
            Vertex v;
            v.Position = float4(corner * float2(2, -2) + float2(-1, 1), 0, 1);
            v.Uv = Origin + corner * Extent;
            return v;
        }

        float3 ToSdr(float3 color)
        {
            color = max(color, 0) * HdrScale;
            float peak = max(color.r, max(color.g, color.b));
            const float knee = 0.9;
            if (peak > knee)
            {
                float compressed = knee + (1 - knee) * (1 - exp(-(peak - knee) / (1 - knee)));
                color *= compressed / peak;
            }
            float3 low = color * 12.92;
            float3 high = 1.055 * pow(max(color, 1e-6), 1 / 2.4) - 0.055;
            return lerp(high, low, step(color, 0.0031308));
        }

        float3 Read(float2 uv)
        {
            float3 color = Image.SampleLevel(Smooth, clamp(uv, Low, High), 0).rgb;
            return HdrScale > 0 ? ToSdr(color) : color;
        }

        float3 Fetch(float2 uv)
        {
            if (Spread < 0.5) return Read(uv);
            float2 q = Pixel * 0.25;
            return (Read(uv + float2(-q.x, -q.y)) + Read(uv + float2(q.x, -q.y)) +
                    Read(uv + float2(-q.x, q.y)) + Read(uv + float2(q.x, q.y))) * 0.25;
        }

        float Luma(Vertex v) : SV_Target
        {
            return 16.0 / 255 + dot(Fetch(v.Uv), float3(0.2126, 0.7152, 0.0722)) * 219.0 / 255;
        }

        float2 Chroma(Vertex v) : SV_Target
        {
            // Échantillon calé sur la colonne de gauche, comme le prévoit le 4:2:0 des vidéos.
            float3 c = (Fetch(v.Uv - float2(Pixel.x, 0)) + Fetch(v.Uv)) * 0.5;
            float y = dot(c, float3(0.2126, 0.7152, 0.0722));
            return 128.0 / 255 + float2((c.b - y) / 1.8556, (c.r - y) / 1.5748) * 224.0 / 255;
        }

        float4 Picture(Vertex v) : SV_Target
        {
            return float4(Fetch(v.Uv), 1);
        }
        """;

    public static ComPtr<ID3DBlob> Compile(string entry, string profile)
    {
        byte[] source = Encoding.UTF8.GetBytes(Source);
        byte[] entryName = Encoding.ASCII.GetBytes(entry + '\0');
        byte[] target = Encoding.ASCII.GetBytes(profile + '\0');
        ComPtr<ID3DBlob> code = default;
        using ComPtr<ID3DBlob> errors = default;
        fixed (byte* s = source, e = entryName, t = target)
        {
            const uint optimize = 1u << 15; // D3DCOMPILE_OPTIMIZATION_LEVEL3
            var result = D3DCompile(s, (nuint)source.Length, null, null, null, (sbyte*)e, (sbyte*)t, optimize, 0,
                code.GetAddressOf(), errors.GetAddressOf());
            if (result.Value < 0)
            {
                string detail = errors.Get() == null ? "" :
                    Encoding.UTF8.GetString((byte*)errors.Get()->GetBufferPointer(), (int)errors.Get()->GetBufferSize());
                throw new WindowsApiException($"Compilation du shader {entry} {detail}", result);
            }
        }
        return code;
    }
}
