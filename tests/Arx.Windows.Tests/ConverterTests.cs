using Arx.Core.Capture;
using Arx.Windows.Graphics;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;

namespace Arx.Windows.Tests;

/// <summary>Conversion de couleurs sur le moteur de rendu logiciel de Windows.</summary>
public sealed unsafe class ConverterTests : IDisposable
{
    private readonly GpuDevice _gpu = GpuDevice.CreateSoftware();

    public void Dispose() => _gpu.Dispose();

    private ComPtr<ID3D11Texture2D> Texture<T>(int width, int height, DXGI_FORMAT format, Func<int, int, T> pixel) where T : unmanaged
    {
        var pixels = new T[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++) pixels[y * width + x] = pixel(x, y);
        var description = new D3D11_TEXTURE2D_DESC
        {
            Width = (uint)width, Height = (uint)height, MipLevels = 1, ArraySize = 1, Format = format,
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 }, BindFlags = (uint)D3D11_BIND_FLAG.D3D11_BIND_SHADER_RESOURCE,
        };
        ComPtr<ID3D11Texture2D> texture = default;
        fixed (T* p = pixels)
        {
            var data = new D3D11_SUBRESOURCE_DATA { pSysMem = p, SysMemPitch = (uint)(width * sizeof(T)) };
            Assert.True(_gpu.Device->CreateTexture2D(&description, &data, texture.GetAddressOf()).Value >= 0);
        }
        return texture;
    }

    private static uint Bgra(byte r, byte g, byte b) => 0xFF000000 | (uint)r << 16 | (uint)g << 8 | b;

    private (byte[] Luma, byte[] Chroma) Convert(ID3D11Texture2D* source, PixelRect crop, int width, int height, float hdr = 0)
    {
        using var converter = new FrameConverter(_gpu, width, height, gpuOnly: false);
        converter.Convert(source, crop, hdr);
        var luma = new byte[width * height];
        var chroma = new byte[width * height / 2];
        fixed (byte* y = luma, uv = chroma) converter.CopyToMemory(y, width, uv, width);
        return (luma, chroma);
    }

    [Theory]
    [InlineData(255, 255, 255, 235, 128, 128)]
    [InlineData(0, 0, 0, 16, 128, 128)]
    [InlineData(255, 0, 0, 63, 102, 240)]
    [InlineData(0, 255, 0, 173, 42, 26)]
    [InlineData(0, 0, 255, 32, 240, 118)]
    [InlineData(255, 90, 31, 120, 86, 203)]
    public void Les_couleurs_suivent_la_norme_BT709(byte r, byte g, byte b, int y, int cb, int cr)
    {
        using var source = Texture(64, 64, DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, (_, _) => Bgra(r, g, b));
        var (luma, chroma) = Convert(source.Get(), new PixelRect(0, 0, 64, 64), 64, 64);
        Assert.InRange(luma[32 * 64 + 32], y - 1, y + 1);
        Assert.InRange(chroma[16 * 64 + 32], cb - 1, cb + 1);
        Assert.InRange(chroma[16 * 64 + 33], cr - 1, cr + 1);
    }

    [Fact]
    public void Le_recadrage_exclut_totalement_la_barre_de_titre()
    {
        // Bord rouge vif autour d'une zone noire : aucune trace de rouge ne doit déborder.
        using var source = Texture(200, 160, DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM,
            (x, y) => x is >= 8 and < 192 && y is >= 32 and < 152 ? Bgra(0, 0, 0) : Bgra(255, 0, 0));
        foreach (var (width, height) in new[] { (184, 120), (92, 60), (276, 180) })
        {
            var (luma, chroma) = Convert(source.Get(), new PixelRect(8, 32, 184, 120), width, height);
            Assert.All(luma, v => Assert.InRange(v, 15, 17));
            Assert.All(chroma, v => Assert.InRange(v, 127, 129));
        }
    }

    [Fact]
    public void Une_image_plus_etroite_garde_ses_proportions_avec_des_bandes_noires()
    {
        using var source = Texture(100, 100, DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, (_, _) => Bgra(255, 255, 255));
        var (luma, _) = Convert(source.Get(), new PixelRect(0, 0, 100, 100), 320, 160);
        Assert.InRange(luma[80 * 320 + 10], 15, 17);
        Assert.InRange(luma[80 * 320 + 160], 234, 236);
        Assert.InRange(luma[80 * 320 + 310], 15, 17);
    }

    [Fact]
    public void Un_ecran_HDR_garde_un_blanc_de_bureau_normal_sans_bruler_les_reflets()
    {
        const float sdrWhite = 2.5f; // bureau réglé à 200 nits, en unités de 80 nits
        float[] levels = [0f, sdrWhite * 0.2140f, sdrWhite, sdrWhite * 4];
        var results = levels.Select(level =>
        {
            using var source = Texture(32, 32, DXGI_FORMAT.DXGI_FORMAT_R32G32B32A32_FLOAT, (_, _) => new Rgba(level, level, level));
            return Convert(source.Get(), new PixelRect(0, 0, 32, 32), 128, 128, 1 / sdrWhite).Luma[64 * 128 + 64];
        }).ToArray();
        Assert.InRange(results[0], 15, 17);
        Assert.InRange(results[1], 124, 128); // gris moyen : 0,5 en sRGB
        Assert.InRange(results[2], 226, 235);
        Assert.InRange(results[3], results[2], 235);
    }

    private readonly record struct Rgba(float R, float G, float B, float A = 1);

    [Fact]
    public void La_capture_d_ecran_rend_les_pixels_a_l_identique()
    {
        static uint Pattern(int x, int y) => Bgra((byte)(x * 5), (byte)(y * 7), (byte)(x ^ y));
        using var source = Texture(50, 40, DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, Pattern);
        using var converter = new FrameConverter(_gpu, 128, 128, gpuOnly: false);
        using var picture = converter.ReadPicture(source.Get(), new PixelRect(10, 5, 30, 20), 0);
        Assert.Equal((30, 20), (picture.Width, picture.Height));
        for (int y = 0; y < 20; y++)
            for (int x = 0; x < 30; x++)
                Assert.Equal(Pattern(x + 10, y + 5), ((uint*)picture.Pixels)[y * 30 + x]);
    }

    [Fact]
    public void La_voie_GPU_donne_la_meme_image_que_la_voie_memoire()
    {
        using var source = Texture(64, 64, DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, (x, _) => x < 32 ? Bgra(255, 90, 31) : Bgra(20, 160, 220));
        var crop = new PixelRect(0, 0, 64, 64);
        var (expectedLuma, _) = Convert(source.Get(), crop, 128, 128);

        FrameConverter converter;
        try { converter = new FrameConverter(_gpu, 128, 128, gpuOnly: true); }
        catch (WindowsApiException e) { Assert.Skip($"NV12 indisponible sur cette machine : {e.Message}"); return; }
        using (converter)
        {
            converter.Convert(source.Get(), crop, 0);
            using var target = _gpu.CreateTexture(128, 128, DXGI_FORMAT.DXGI_FORMAT_NV12, 0, D3D11_USAGE.D3D11_USAGE_STAGING, (uint)D3D11_CPU_ACCESS_FLAG.D3D11_CPU_ACCESS_READ);
            converter.CopyToTexture((nint)target.Get(), 0);
            D3D11_MAPPED_SUBRESOURCE map;
            Assert.True(_gpu.Context->Map((ID3D11Resource*)target.Get(), 0, D3D11_MAP.D3D11_MAP_READ, 0, &map).Value >= 0);
            for (int y = 0; y < 128; y += 9)
                for (int x = 0; x < 128; x += 5)
                    Assert.InRange(((byte*)map.pData)[y * map.RowPitch + x], expectedLuma[y * 128 + x] - 1, expectedLuma[y * 128 + x] + 1);
            _gpu.Context->Unmap((ID3D11Resource*)target.Get(), 0);
        }
    }
}
