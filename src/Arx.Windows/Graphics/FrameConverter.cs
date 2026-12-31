using System.Runtime.InteropServices;
using Arx.Core.Capture;
using Arx.Media;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D11_BIND_FLAG;
using static TerraFX.Interop.DirectX.D3D11_CPU_ACCESS_FLAG;
using static TerraFX.Interop.DirectX.D3D11_USAGE;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;

namespace Arx.Windows.Graphics;

/// <summary>Image BGRA hors du tas .NET : une capture 4K ne laisse aucune trace en mémoire.</summary>
public sealed unsafe class Picture(int width, int height) : IDisposable
{
    public byte* Pixels { get; private set; } = (byte*)NativeMemory.Alloc((nuint)width * (nuint)height * 4);
    public int Width { get; } = width;
    public int Height { get; } = height;
    public int Stride => Width * 4;

    public void Dispose()
    {
        NativeMemory.Free(Pixels);
        Pixels = null;
    }
}

/// <summary>
/// Garde la dernière image du jeu en NV12, à la taille de la vidéo. Elle peut être encodée
/// plusieurs fois si le jeu n'a rien produit de nouveau.
/// </summary>
public sealed unsafe class FrameConverter : IFrameFiller, IDisposable
{
    private struct Constants
    {
        public float OriginX, OriginY, ExtentX, ExtentY;
        public float LowX, LowY, HighX, HighY;
        public float PixelX, PixelY, HdrScale, Spread;
    }

    private readonly GpuDevice _gpu;
    private readonly int _width;
    private readonly int _height;
    private readonly bool _gpuOnly;
    private ComPtr<ID3D11VertexShader> _vertex;
    private ComPtr<ID3D11PixelShader> _luma;
    private ComPtr<ID3D11PixelShader> _chroma;
    private ComPtr<ID3D11PixelShader> _picture;
    private ComPtr<ID3D11SamplerState> _sampler;
    private ComPtr<ID3D11Buffer> _constants;
    private ComPtr<ID3D11Texture2D> _lumaTexture;   // NV12 entier en mode GPU
    private ComPtr<ID3D11Texture2D> _chromaTexture; // vide en mode GPU
    private ComPtr<ID3D11RenderTargetView> _lumaView;
    private ComPtr<ID3D11RenderTargetView> _chromaView;
    private ComPtr<ID3D11Texture2D> _lumaStaging;
    private ComPtr<ID3D11Texture2D> _chromaStaging;

    /// <param name="gpuOnly">Vrai si l'encodeur lit une texture NV12, faux s'il lit la RAM.</param>
    public FrameConverter(GpuDevice gpu, int width, int height, bool gpuOnly)
    {
        _gpu = gpu;
        _width = width;
        _height = height;
        _gpuOnly = gpuOnly;
        try
        {
            CreatePipeline();
            CreateTargets();
            Clear();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void CreatePipeline()
    {
        var device = _gpu.Device;
        using (var code = Shaders.Compile("FullScreen", "vs_4_0"))
            device->CreateVertexShader(code.Get()->GetBufferPointer(), code.Get()->GetBufferSize(), null, _vertex.GetAddressOf()).Check("Shader de sommet");
        using (var code = Shaders.Compile("Luma", "ps_4_0"))
            device->CreatePixelShader(code.Get()->GetBufferPointer(), code.Get()->GetBufferSize(), null, _luma.GetAddressOf()).Check("Shader de luminance");
        using (var code = Shaders.Compile("Chroma", "ps_4_0"))
            device->CreatePixelShader(code.Get()->GetBufferPointer(), code.Get()->GetBufferSize(), null, _chroma.GetAddressOf()).Check("Shader de couleur");
        using (var code = Shaders.Compile("Picture", "ps_4_0"))
            device->CreatePixelShader(code.Get()->GetBufferPointer(), code.Get()->GetBufferSize(), null, _picture.GetAddressOf()).Check("Shader d'image");

        var sampler = new D3D11_SAMPLER_DESC
        {
            Filter = D3D11_FILTER.D3D11_FILTER_MIN_MAG_LINEAR_MIP_POINT,
            AddressU = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP,
            AddressV = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP,
            AddressW = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP,
            MaxLOD = float.MaxValue,
        };
        device->CreateSamplerState(&sampler, _sampler.GetAddressOf()).Check("Échantillonneur");

        var constants = new D3D11_BUFFER_DESC
        {
            ByteWidth = (uint)sizeof(Constants), Usage = D3D11_USAGE_DEFAULT, BindFlags = (uint)D3D11_BIND_CONSTANT_BUFFER,
        };
        device->CreateBuffer(&constants, null, _constants.GetAddressOf()).Check("Paramètres du shader");
    }

    private void CreateTargets()
    {
        const uint bind = (uint)(D3D11_BIND_RENDER_TARGET | D3D11_BIND_SHADER_RESOURCE);
        if (_gpuOnly)
        {
            _lumaTexture = _gpu.CreateTexture(_width, _height, DXGI_FORMAT_NV12, bind);
            _lumaView = CreateView(_lumaTexture.Get(), DXGI_FORMAT_R8_UNORM);
            _chromaView = CreateView(_lumaTexture.Get(), DXGI_FORMAT_R8G8_UNORM);
            return;
        }
        _lumaTexture = _gpu.CreateTexture(_width, _height, DXGI_FORMAT_R8_UNORM, bind);
        _chromaTexture = _gpu.CreateTexture(_width / 2, _height / 2, DXGI_FORMAT_R8G8_UNORM, bind);
        _lumaView = CreateView(_lumaTexture.Get(), DXGI_FORMAT_R8_UNORM);
        _chromaView = CreateView(_chromaTexture.Get(), DXGI_FORMAT_R8G8_UNORM);
        _lumaStaging = _gpu.CreateTexture(_width, _height, DXGI_FORMAT_R8_UNORM, 0, D3D11_USAGE_STAGING, (uint)D3D11_CPU_ACCESS_READ);
        _chromaStaging = _gpu.CreateTexture(_width / 2, _height / 2, DXGI_FORMAT_R8G8_UNORM, 0, D3D11_USAGE_STAGING, (uint)D3D11_CPU_ACCESS_READ);
    }

    private ComPtr<ID3D11RenderTargetView> CreateView(ID3D11Texture2D* texture, DXGI_FORMAT format)
    {
        var description = new D3D11_RENDER_TARGET_VIEW_DESC
        {
            Format = format, ViewDimension = D3D11_RTV_DIMENSION.D3D11_RTV_DIMENSION_TEXTURE2D,
        };
        ComPtr<ID3D11RenderTargetView> view = default;
        _gpu.Device->CreateRenderTargetView((ID3D11Resource*)texture, &description, view.GetAddressOf()).Check($"Cible {format}");
        return view;
    }

    private void Clear()
    {
        float* black = stackalloc float[4] { 16f / 255, 0, 0, 1 };
        float* neutral = stackalloc float[4] { 128f / 255, 128f / 255, 0, 1 };
        _gpu.Context->ClearRenderTargetView(_lumaView.Get(), black);
        _gpu.Context->ClearRenderTargetView(_chromaView.Get(), neutral);
    }

    /// <summary>Convertit la zone utile d'une texture source.</summary>
    /// <param name="hdrScale">0 pour une source SDR, sinon facteur appliqué aux valeurs linéaires.</param>
    public void Convert(ID3D11Texture2D* source, PixelRect crop, float hdrScale)
    {
        D3D11_TEXTURE2D_DESC description;
        source->GetDesc(&description);
        var fit = VideoFormat.Fit(crop.Width, crop.Height, _width, _height);
        if (fit.Width != _width || fit.Height != _height) Clear();

        using var view = CreateSourceView(source);
        Prepare(view.Get(), description, crop, fit.Width, fit.Height, hdrScale);
        Draw(_lumaView.Get(), _luma.Get(), fit.X, fit.Y, fit.Width, fit.Height);
        Draw(_chromaView.Get(), _chroma.Get(), fit.X / 2, fit.Y / 2, fit.Width / 2, fit.Height / 2);
        Unbind();
    }

    private ComPtr<ID3D11ShaderResourceView> CreateSourceView(ID3D11Texture2D* source)
    {
        ComPtr<ID3D11ShaderResourceView> view = default;
        _gpu.Device->CreateShaderResourceView((ID3D11Resource*)source, null, view.GetAddressOf()).Check("Lecture de l'image capturée");
        return view;
    }

    private void Prepare(ID3D11ShaderResourceView* view, in D3D11_TEXTURE2D_DESC source, PixelRect crop, int width, int height, float hdrScale)
    {
        float sw = source.Width, sh = source.Height;
        var constants = new Constants
        {
            OriginX = crop.X / sw, OriginY = crop.Y / sh,
            ExtentX = crop.Width / sw, ExtentY = crop.Height / sh,
            LowX = (crop.X + 0.5f) / sw, LowY = (crop.Y + 0.5f) / sh,
            HighX = (crop.X + crop.Width - 0.5f) / sw, HighY = (crop.Y + crop.Height - 0.5f) / sh,
            PixelX = crop.Width / sw / width, PixelY = crop.Height / sh / height,
            HdrScale = hdrScale,
            Spread = crop.Width > width * 1.01f ? 1 : 0,
        };
        var context = _gpu.Context;
        context->UpdateSubresource((ID3D11Resource*)_constants.Get(), 0, null, &constants, 0, 0);
        context->IASetInputLayout(null);
        context->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY.D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        context->VSSetShader(_vertex.Get(), null, 0);
        context->VSSetConstantBuffers(0, 1, _constants.GetAddressOf());
        context->PSSetConstantBuffers(0, 1, _constants.GetAddressOf());
        context->PSSetSamplers(0, 1, _sampler.GetAddressOf());
        context->PSSetShaderResources(0, 1, &view);
        context->RSSetState(null);
        context->OMSetBlendState(null, null, 0xFFFFFFFF);
        context->OMSetDepthStencilState(null, 0);
    }

    private void Draw(ID3D11RenderTargetView* target, ID3D11PixelShader* shader, int x, int y, int width, int height)
    {
        var context = _gpu.Context;
        var viewport = new D3D11_VIEWPORT { TopLeftX = x, TopLeftY = y, Width = width, Height = height, MaxDepth = 1 };
        context->OMSetRenderTargets(1, &target, null);
        context->RSSetViewports(1, &viewport);
        context->PSSetShader(shader, null, 0);
        context->Draw(3, 0);
    }

    private void Unbind()
    {
        ID3D11ShaderResourceView* none = null;
        ID3D11RenderTargetView* noTarget = null;
        _gpu.Context->PSSetShaderResources(0, 1, &none);
        _gpu.Context->OMSetRenderTargets(1, &noTarget, null);
    }

    /// <summary>Rend la zone utile en BGRA, à sa taille d'origine.</summary>
    public Picture ReadPicture(ID3D11Texture2D* source, PixelRect crop, float hdrScale)
    {
        D3D11_TEXTURE2D_DESC description;
        source->GetDesc(&description);
        using var target = _gpu.CreateTexture(crop.Width, crop.Height, DXGI_FORMAT_B8G8R8A8_UNORM, (uint)D3D11_BIND_RENDER_TARGET);
        using var staging = _gpu.CreateTexture(crop.Width, crop.Height, DXGI_FORMAT_B8G8R8A8_UNORM, 0, D3D11_USAGE_STAGING, (uint)D3D11_CPU_ACCESS_READ);
        using var targetView = CreateView(target.Get(), DXGI_FORMAT_B8G8R8A8_UNORM);
        using var sourceView = CreateSourceView(source);
        Prepare(sourceView.Get(), description, crop, crop.Width, crop.Height, hdrScale);
        Draw(targetView.Get(), _picture.Get(), 0, 0, crop.Width, crop.Height);
        Unbind();

        var picture = new Picture(crop.Width, crop.Height);
        try
        {
            ReadBack(target.Get(), staging.Get(), picture.Pixels, picture.Stride, picture.Stride, picture.Height);
            return picture;
        }
        catch
        {
            picture.Dispose();
            throw;
        }
    }

    public void CopyToTexture(nint texture, int arrayIndex) =>
        _gpu.Context->CopySubresourceRegion((ID3D11Resource*)texture, (uint)arrayIndex, 0, 0, 0,
            (ID3D11Resource*)_lumaTexture.Get(), 0, null);

    public void CopyToMemory(byte* luma, int lumaStride, byte* chroma, int chromaStride)
    {
        ReadBack(_lumaTexture.Get(), _lumaStaging.Get(), luma, lumaStride, _width, _height);
        ReadBack(_chromaTexture.Get(), _chromaStaging.Get(), chroma, chromaStride, _width, _height / 2);
    }

    private void ReadBack(ID3D11Texture2D* source, ID3D11Texture2D* staging, byte* target, int stride, int rowBytes, int rows)
    {
        var context = _gpu.Context;
        context->CopyResource((ID3D11Resource*)staging, (ID3D11Resource*)source);
        D3D11_MAPPED_SUBRESOURCE map;
        context->Map((ID3D11Resource*)staging, 0, D3D11_MAP.D3D11_MAP_READ, 0, &map).Check("Lecture d'une image du GPU");
        try
        {
            for (int y = 0; y < rows; y++)
                Buffer.MemoryCopy((byte*)map.pData + (long)y * map.RowPitch, target + (long)y * stride, rowBytes, rowBytes);
        }
        finally
        {
            context->Unmap((ID3D11Resource*)staging, 0);
        }
    }

    public void Dispose()
    {
        _chromaStaging.Dispose();
        _lumaStaging.Dispose();
        _chromaView.Dispose();
        _lumaView.Dispose();
        _chromaTexture.Dispose();
        _lumaTexture.Dispose();
        _constants.Dispose();
        _sampler.Dispose();
        _picture.Dispose();
        _chroma.Dispose();
        _luma.Dispose();
        _vertex.Dispose();
    }
}
