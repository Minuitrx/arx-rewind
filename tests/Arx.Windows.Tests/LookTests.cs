using Arx.Core;
using Arx.Core.Config;
using Arx.Windows.Shell;
using TerraFX.Interop.Gdiplus;
using static TerraFX.Interop.Gdiplus.Gdiplus;

namespace Arx.Windows.Tests;

/// <summary>Dessine icônes et messages dans des images, à relire avant chaque version.</summary>
public unsafe class LookTests
{
    private const int Argb = 0xE200B;

    private static void Save(string name, int width, int height, Action<Painter> draw)
    {
        string? folder = Environment.GetEnvironmentVariable("ARX_IMAGES");
        Painter.Start();
        var pixels = new uint[width * height];
        fixed (uint* p = pixels)
        {
            GpBitmap* bitmap;
            Assert.Equal(GpStatus.Ok, GdipCreateBitmapFromScan0(width, height, width * 4, Argb, (byte*)p, &bitmap));
            using (var painter = new Painter(bitmap)) draw(painter);
            GdipDisposeImage((GpImage*)bitmap);
        }
        Assert.Contains(pixels, v => v >> 24 > 100);
        if (folder is null) return;
        Directory.CreateDirectory(folder);
        using var file = File.Create(Path.Combine(folder, name + ".bmp"));
        using var writer = new BinaryWriter(file);
        writer.Write("BM"u8);
        writer.Write(54 + width * height * 4);
        writer.Write(0);
        writer.Write(54);
        writer.Write(40);
        writer.Write(width);
        writer.Write(-height);
        writer.Write((short)1);
        writer.Write((short)32);
        for (int i = 0; i < 6; i++) writer.Write(0);
        foreach (uint pixel in pixels) writer.Write(OnGrey(pixel));
    }

    /// <summary>Fond gris moyen, comme une image de jeu derrière le message.</summary>
    private static uint OnGrey(uint pixel)
    {
        uint left = 255 - (pixel >> 24), result = 0xFF000000;
        for (int shift = 0; shift < 24; shift += 8) result |= Math.Min(255, (pixel >> shift & 255) + 70 * left / 255) << shift;
        return result;
    }

    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(32)]
    public void Icones_de_la_barre_des_taches(int size)
    {
        foreach (var state in Enum.GetValues<TrayState>())
            foreach (var (name, ring) in new[] { ("sombre", Palette.OffWhite), ("clair", TrayIcon.DarkRing) })
                foreach (bool listening in new[] { false, true })
                    Save($"icone-{state}-{name}-{size}{(listening ? "-voix" : "")}", size, size, p =>
                    {
                        p.Clear(0);
                        TrayIcon.Paint(p, size, state, ring, listening);
                    });
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    [InlineData(2f)]
    public void Messages_a_l_ecran(float scale)
    {
        var text = Strings.For(UiLanguage.French, true);
        (string Name, string Text, OverlayTone Tone, double Time)[] cases =
        [
            ("pret", text.GameReady("F8"), OverlayTone.Neutral, 1),
            ("progression", text.ClipPressed, OverlayTone.Progress, 0.3),
            ("enregistre", text.ClipSaved(30), OverlayTone.Success, 1),
            ("probleme", text.NothingToClip, OverlayTone.Problem, 1),
        ];
        using var font = new Painter.TextFont(OverlayLook.FontSize * scale, semibold: true);
        foreach (var (name, message, tone, time) in cases)
        {
            int width = 0, height = 0;
            Save("mesure", 8, 8, p =>
            {
                p.Clear(0xFFFFFFFF);
                (width, height) = OverlayLook.Size(p, message, font, scale);
            });
            Save($"message-{name}-{scale * 100:0}", width, height, p => OverlayLook.Draw(p, message, font, tone, time, width, height, scale));
        }
    }

    [Fact]
    public void Le_menu_se_construit_avec_ses_sous_menus()
    {
        bool chosen = false;
        var menu = new PopupMenu().Label("a").Separator().Submenu("b", m => m.Item("c & d", () => chosen = true, isChecked: true));
        Assert.NotNull(menu);
        Assert.False(chosen);
    }
}
