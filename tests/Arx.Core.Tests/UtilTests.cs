using Arx.Core.Util;

namespace Arx.Core.Tests;

public class UtilTests
{
    [Fact]
    public void L_export_des_journaux_ne_contient_plus_le_nom_de_la_personne()
    {
        const string text = """
            Clip enregistré : C:\Users\Jean Dupont\Videos\ARX REWIND\a.mp4
            "clipsFolder": "C:\\Users\\Jean Dupont\\Videos"
            Dossier : D:\Jeux\jean dupont\clips sur PC-JEAN
            """;
        string masked = LogPrivacy.Mask(text, @"C:\Users\Jean Dupont", "Jean Dupont", "PC-JEAN");
        Assert.DoesNotContain("dupont", masked, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PC-JEAN", masked);
        Assert.Contains(@"%PROFIL%\Videos\ARX REWIND\a.mp4", masked);
        Assert.Contains(@"""%PROFIL%\\Videos""", masked);
    }

    [Fact]
    public void Un_nom_trop_court_ne_rend_pas_le_journal_illisible()
    {
        Assert.Equal("Encodeur retenu", LogPrivacy.Mask("Encodeur retenu", "", "en", "co"));
    }

    [Fact]
    public void Le_resume_de_mesure_donne_moyenne_centile_et_maximum()
    {
        var summary = new MeasureSummary();
        for (int i = 1; i <= 100; i++) summary.Add(i);
        Assert.Equal(50.5, summary.Average);
        Assert.Equal(50, summary.Median);
        Assert.Equal(95, summary.Percentile(0.95));
        Assert.Equal(100, summary.Max);
        Assert.Equal(0, new MeasureSummary().Percentile(0.5));
    }
}
