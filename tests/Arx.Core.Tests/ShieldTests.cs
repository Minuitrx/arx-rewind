using Arx.Core.Editing;
using Arx.Core.Library;
using Arx.Core.Shield;

namespace Arx.Core.Tests;

public class ShieldTests
{
    /// <summary>Une ligne de texte posée en (x, y), chaque lettre large de 1 % de l'image.</summary>
    private static TextLine Line(string text, double x = 0.1, double y = 0.2)
    {
        var words = new List<TextWord>();
        foreach (string word in text.Split(' '))
        {
            words.Add(new TextWord(word, new Box(x, y, word.Length * 0.01, 0.02)));
            x += (word.Length + 1) * 0.01;
        }
        return new TextLine(words);
    }

    private static List<Secret> Find(string text, params string[] names) => SensitiveText.Find([Line(text)], names);

    [Theory]
    [InlineData("adam.test@gmail.com")]
    [InlineData("Connecté : jean-paul_12@orange.fr (actif)")]
    [InlineData("adam.test©gmail.com")]
    [InlineData("adam.test @ gmail . com")]
    [InlineData("adam.test@gmail,com")]
    [InlineData("adam.testQgmail.com")]
    [InlineData("contact(at)example.org")]
    public void Une_adresse_mail_est_reperee_meme_mal_lue(string text) => Assert.Equal(SecretKind.Email, Assert.Single(Find(text)).Kind);

    [Theory]
    [InlineData("192.168.1.24")]
    [InlineData("connect 82.64.120.7:27015")]
    [InlineData("82.64,120.7")]
    [InlineData("IP : 82 . 64 . 120 . 7")]
    [InlineData("2a01:e0a:12:3450::1")]
    [InlineData("fe80:0:0:0:1ff:fe23:4567:890a")]
    public void Une_adresse_IP_est_reperee(string text) => Assert.Equal(SecretKind.IpAddress, Assert.Single(Find(text)).Kind);

    [Theory]
    [InlineData("12:34:56")]
    [InlineData("Score 16 - 14")]
    [InlineData("version 1.2.3.4")]
    [InlineData("v10.0.19.45")]
    [InlineData("300.400.500.600")]
    [InlineData("1,2,3,4")]
    [InlineData("salut @Max, viens vite")]
    [InlineData("K/D 1.25 HS 48.2 %")]
    [InlineData("::")]
    [InlineData("")]
    public void Le_texte_ordinaire_d_un_jeu_est_laisse(string text) => Assert.Empty(Find(text, "Minuitrx"));

    [Theory]
    [InlineData("Minuitrx a éliminé Bob")]
    [InlineData("M1nuitrx")]
    [InlineData("[TAG]Minuitrx:")]
    [InlineData("MINUlTRX")]
    [InlineData("Minuit rx")]
    [InlineData("Minuitrz")]
    public void Un_pseudo_est_repere_malgre_les_erreurs_de_lecture(string text) => Assert.Equal(SecretKind.Name, Assert.Single(Find(text, "Minuitrx")).Kind);

    [Fact]
    public void Un_pseudo_court_doit_etre_exact()
    {
        Assert.Empty(Find("Maximum", "Max"));
        Assert.Empty(Find("Mix", "Max"));
        Assert.Single(Find("Max", "Max"));
    }

    [Fact]
    public void La_zone_couvre_les_mots_concernes_et_eux_seuls()
    {
        var box = Assert.Single(Find("Mail : a.b@gmail.com ok")).Box;
        Assert.Equal(0.17, box.X, 6);
        Assert.Equal(0.13, box.Width, 6);
    }

    [Fact]
    public void Une_notification_Discord_cache_toute_la_carte()
    {
        var zone = Assert.Single(SensitiveText.Find([Line("Discord", 0.82, 0.8), Line("Bob : tu viens ?", 0.82, 0.85)], []));
        Assert.Equal(SecretKind.Notification, zone.Kind);
        Assert.Equal(1, zone.Box.Right, 6);
        Assert.Equal(1, zone.Box.Bottom, 6);
        // Le mot au milieu d'un menu n'est pas une notification.
        Assert.Empty(SensitiveText.Find([Line("Discord", 0.3, 0.3)], []));
    }

    private static Secret At(double x, double y = 0.2, double width = 0.2) => new(SecretKind.Email, "a@b.fr", new Box(x, y, width, 0.03));

    [Fact]
    public void Une_lecture_ratee_ne_troue_pas_la_zone()
    {
        var tracker = new ShieldTracker(0.5);
        foreach (double time in new[] { 2, 2.5, 5, 5.5 }) tracker.Add(time, [At(0.1)]);
        var zone = Assert.Single(tracker.Finish(0, 30, 16.0 / 9));
        Assert.Equal((1.5, 6.0), (zone.Start, zone.End));
        Assert.True(zone.Box.X < 0.1 && zone.Box.Right > 0.3);
    }

    [Fact]
    public void Deux_apparitions_eloignees_font_deux_zones()
    {
        var tracker = new ShieldTracker(0.5);
        tracker.Add(1, [At(0.1)]);
        tracker.Add(20, [At(0.1)]);
        tracker.Add(20, [At(0.7)]);
        Assert.Equal(3, tracker.Finish(0, 20.2, 16.0 / 9).Count);
        Assert.Equal(20.2, tracker.Finish(0, 20.2, 16.0 / 9)[^1].End);
    }

    [Fact]
    public void Un_texte_qui_traverse_l_ecran_reste_couvert_sans_tout_cacher()
    {
        var tracker = new ShieldTracker(0.5);
        for (int i = 0; i < 9; i++) tracker.Add(i * 0.5, [At(0.05 + i * 0.09)]);
        var zones = tracker.Finish(0, 10, 16.0 / 9);
        Assert.All(zones, z => Assert.True(z.Box.Width < 0.6));
        for (int i = 0; i < 9; i++)
        {
            var box = At(0.05 + i * 0.09).Box;
            Assert.Contains(zones, z => z.Start <= i * 0.5 && z.End >= i * 0.5 && z.Box.Intersect(box).Area >= box.Area * 0.999);
        }
    }

    [Fact]
    public void Une_zone_cachee_interdit_la_recopie_sauf_si_elle_est_coupee()
    {
        var media = new MediaInfo { Seconds = 20, Width = 1920, Height = 1080, Fps = 60, VideoCodec = "h264", Audio = [] };
        var part = new EditPart { Path = "a.mp4", Media = media, In = 0, Out = 20, Masks = [new EditMask(new Box(0.1, 0.1, 0.2, 0.05), 15, 18)] };
        Assert.False(new EditProject { Parts = [part] }.CanCopy);
        Assert.True(new EditProject { Parts = [part with { Out = 10 }] }.CanCopy);
    }
}
