using Arx.Core.Clips;
using Arx.Core.Library;

namespace Arx.Core.Tests;

public class LibraryTests
{
    private static string Create(string root, string game, string name, int size, DateTime modifiedUtc)
    {
        string folder = Path.Combine(root, game);
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, name);
        File.WriteAllBytes(path, new byte[size]);
        File.SetLastWriteTimeUtc(path, modifiedUtc);
        return path;
    }

    [Fact]
    public void Seuls_les_fichiers_d_ARX_REWIND_sont_reconnus()
    {
        using var folder = new TempFolder();
        var now = DateTime.UtcNow;
        Create(folder.Path, "Apex Legends", "Apex Legends 2026-12-30 21-04-11.mp4", 10, now);
        Create(folder.Path, "Apex Legends", "Apex Legends 2026-12-31 10-00-00 (enregistrement).mp4", 10, now);
        Create(folder.Path, "Apex Legends", "Apex Legends 2026-12-31 11-00-00 (montage).mp4", 10, now);
        Create(folder.Path, "Apex Legends", "Apex Legends 2026-12-29 11-00-00.png", 10, now);
        Create(folder.Path, "Apex Legends", "vacances.mp4", 10, now);
        Create(folder.Path, "Apex Legends", "Apex Legends 2026-12-30 21-04-11.mp4.partiel", 10, now);
        var files = ClipFile.Scan(folder.Path);
        Assert.Equal(4, files.Count);
        Assert.Equal([CaptureKind.Clip, CaptureKind.Recording, CaptureKind.Clip, CaptureKind.Screenshot], files.Select(f => f.Kind));
        Assert.True(files[0].Edited);
        Assert.All(files, f => Assert.Equal("Apex Legends", f.Game));
        Assert.Equal(new DateTime(2026, 12, 30, 21, 4, 11), files[2].Date);
    }

    [Fact]
    public void Les_noms_crees_par_l_agent_sont_reconnus_par_la_bibliotheque()
    {
        using var folder = new TempFolder();
        foreach (string game in new[] { "Counter-Strike 2", "Tom Clancy's : R6", "2048 2026-01-01" })
        {
            string path = ClipNaming.BuildPath(folder.Path, game, new DateTime(2026, 12, 31, 23, 59, 58), CaptureKind.Clip, 1, 2);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "x");
            var file = ClipFile.FromPath(path);
            Assert.NotNull(file);
            Assert.Equal(ClipNaming.Sanitize(game), file.Game);
            Assert.Equal(new DateTime(2026, 12, 31, 23, 59, 58), file.Date);
        }
    }

    [Fact]
    public void La_purge_garde_favoris_montages_et_fichiers_etrangers()
    {
        using var folder = new TempFolder();
        string root = folder.Sub("clips");
        var now = DateTime.UtcNow;
        string old = Create(root, "Jeu", "Jeu 2026-01-01 10-00-00.mp4", 1000, now.AddDays(-300));
        string favorite = Create(root, "Jeu", "Jeu 2026-01-02 10-00-00.mp4", 1000, now.AddDays(-299));
        string edited = Create(root, "Jeu", "Jeu 2026-01-03 10-00-00 (montage).mp4", 1000, now.AddDays(-298));
        string foreign = Create(root, "Jeu", "mariage.mp4", 1000, now.AddDays(-400));
        string middle = Create(root, "Jeu", "Jeu 2026-06-01 10-00-00.mp4", 1000, now.AddDays(-100));
        string recent = Create(root, "Jeu", "Jeu 2026-06-02 10-00-00.mp4", 1000, now.AddMinutes(-5));
        var library = new LibraryStore(folder.Sub("bibliotheque.json"));
        library.Set(ClipFile.FromPath(favorite)!.Key, new ClipNotes { Favorite = true });

        Assert.Equal(0, StoragePurge.Run(root, library, 0, now).Deleted);
        Assert.Equal(1, StoragePurge.Run(root, library, 4000, now).Deleted);
        Assert.False(File.Exists(old));
        var result = StoragePurge.Run(root, library, 100, now);
        Assert.Equal((1, true), (result.Deleted, result.OverLimit));
        Assert.False(File.Exists(middle));
        Assert.All([favorite, edited, foreign, recent], p => Assert.True(File.Exists(p), p));
    }

    [Fact]
    public void Sans_liste_de_favoris_lisible_rien_n_est_supprime()
    {
        using var folder = new TempFolder();
        string old = Create(folder.Path, "Jeu", "Jeu 2026-01-01 10-00-00.mp4", 1000, DateTime.UtcNow.AddDays(-300));
        File.WriteAllText(folder.Sub("bibliotheque.json"), "{ abîmé");
        Assert.Equal(0, StoragePurge.Run(folder.Path, new LibraryStore(folder.Sub("bibliotheque.json")), 1, DateTime.UtcNow).Deleted);
        Assert.True(File.Exists(old));
    }

    [Theory]
    [InlineData("clutch", true)]
    [InlineData("élite CLUTCH", true)]
    [InlineData("elite #ace", true)]
    [InlineData("31/12/2026", true)]
    [InlineData("clutch valorant", false)]
    public void La_recherche_ignore_accents_et_casse(string query, bool expected)
    {
        using var folder = new TempFolder();
        string path = Create(folder.Path, "Élite", "Élite 2026-12-31 10-00-00.mp4", 1, DateTime.UtcNow);
        var notes = new ClipNotes { Title = "Quel clutch !", Tags = ["Ace"] };
        Assert.Equal(expected, ClipSearch.Matches(ClipFile.FromPath(path)!, notes, query));
    }

    [Fact]
    public void Favoris_et_tags_survivent_a_un_redemarrage()
    {
        using var folder = new TempFolder();
        string path = folder.Sub("bibliotheque.json");
        new LibraryStore(path).Set("Jeu/a.mp4", new ClipNotes { Favorite = true, Tags = LibraryStore.ParseTags("ace, Clutch; #ace") });
        var again = new LibraryStore(path).Load();
        Assert.True(again.Get("Jeu/a.mp4").Favorite);
        Assert.Equal(["ace", "Clutch"], again.Get("Jeu/a.mp4").Tags);
        again.Forget("Jeu/a.mp4");
        Assert.True(new LibraryStore(path).Load().Get("Jeu/a.mp4").IsEmpty);
    }
}
