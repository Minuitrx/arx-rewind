using Arx.Core.Config;
using Arx.Core.Input;

namespace Arx.Core.Tests;

public class InputTests
{
    [Theory]
    [InlineData("F8", Modifiers.None, 0x77)]
    [InlineData("ctrl + shift + g", Modifiers.Ctrl | Modifiers.Shift, 'G')]
    [InlineData("Maj+F13", Modifiers.Shift, 0x7C)]
    [InlineData("Alt+NumPlus", Modifiers.Alt, 0x6B)]
    [InlineData("VKDE", Modifiers.None, 0xDE)]
    public void Un_raccourci_se_lit_et_se_reecrit(string text, Modifiers modifiers, int key)
    {
        Assert.True(Hotkey.TryParse(text, out var hotkey));
        Assert.Equal(new Hotkey(modifiers, key), hotkey);
        Assert.True(Hotkey.TryParse(hotkey.ToString(), out var again));
        Assert.Equal(hotkey, again);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl")]
    [InlineData("F8+F9")]
    [InlineData("Bidule")]
    [InlineData("VK10")]
    public void Un_raccourci_invalide_est_refuse(string text) => Assert.False(Hotkey.TryParse(text, out _));

    [Fact]
    public void F8_fonctionne_avec_tous_les_modificateurs()
    {
        var map = new Settings().BuildHotkeys();
        for (int m = 0; m < 16; m++) Assert.Equal(HotkeyAction.Clip, map.Match((Modifiers)m, 0x77));
        Assert.Equal(HotkeyAction.ToggleRecording, map.Match(Modifiers.Alt, 0x78));
        Assert.Null(map.Match(Modifiers.None, 0x78));
    }

    [Fact]
    public void Une_autre_action_garde_sa_combinaison_exacte()
    {
        var map = (new Settings() with { RecordingHotkey = "Ctrl+F8" }).BuildHotkeys();
        Assert.Equal(HotkeyAction.ToggleRecording, map.Match(Modifiers.Ctrl, 0x77));
        Assert.Equal(HotkeyAction.Clip, map.Match(Modifiers.Ctrl | Modifiers.Shift, 0x77));
    }

    [Fact]
    public void Les_combinaisons_vitales_de_Windows_ne_sont_pas_confisquees()
    {
        var f4 = (new Settings() with { ClipHotkey = "F4" }).BuildHotkeys();
        Assert.Null(f4.Match(Modifiers.Alt, 0x73));
        Assert.Equal(HotkeyAction.Clip, f4.Match(Modifiers.Shift, 0x73));
        var letter = (new Settings() with { ClipHotkey = "C" }).BuildHotkeys();
        Assert.Null(letter.Match(Modifiers.Ctrl, 'C'));
    }

    [Fact]
    public void Chaque_appui_compte_une_seule_fois_quand_les_deux_ecoutes_repondent()
    {
        var filter = new PressFilter();
        int accepted = 0;
        for (int press = 0; press < 100; press++)
        {
            long t = press * 90;
            if (filter.Accept(HotkeyAction.Clip, PressSource.Raw, t)) accepted++;
            if (filter.Accept(HotkeyAction.Clip, PressSource.Registered, t + 3)) accepted++;
        }
        Assert.Equal(100, accepted);
    }

    [Theory]
    [InlineData(PressSource.Raw)]
    [InlineData(PressSource.Registered)]
    public void Une_seule_ecoute_suffit(PressSource source)
    {
        var filter = new PressFilter();
        Assert.All(Enumerable.Range(0, 20), i => Assert.True(filter.Accept(HotkeyAction.Clip, source, i * 60)));
    }

    [Fact]
    public void La_repetition_automatique_est_ignoree_mais_pas_un_relachement_manque()
    {
        var keys = new KeyTracker();
        Assert.True(keys.OnDown(0x77, 1000));
        for (int t = 1500; t < 4000; t += 33) Assert.False(keys.OnDown(0x77, t));
        keys.OnUp(0x77);
        Assert.True(keys.OnDown(0x77, 4100));
        Assert.True(keys.OnDown(0x77, 9000)); // relâchement jamais reçu
    }
}
