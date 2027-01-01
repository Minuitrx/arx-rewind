namespace Arx.Core.Games;

/// <summary>Jeux connus par leur exécutable, et programmes à ne jamais prendre pour un jeu.</summary>
public static class GameCatalog
{
    public static readonly IReadOnlyDictionary<string, string> Known =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["VALORANT-Win64-Shipping.exe"] = "VALORANT",
            ["League of Legends.exe"] = "League of Legends",
            ["LoR.exe"] = "Legends of Runeterra",
            ["cs2.exe"] = "Counter-Strike 2",
            ["csgo.exe"] = "Counter-Strike: Global Offensive",
            ["dota2.exe"] = "Dota 2",
            ["FortniteClient-Win64-Shipping.exe"] = "Fortnite",
            ["RocketLeague.exe"] = "Rocket League",
            ["r5apex.exe"] = "Apex Legends",
            ["r5apex_dx12.exe"] = "Apex Legends",
            ["Overwatch.exe"] = "Overwatch",
            ["RainbowSix.exe"] = "Rainbow Six Siege",
            ["RainbowSix_Vulkan.exe"] = "Rainbow Six Siege",
            ["RainbowSix_DX11.exe"] = "Rainbow Six Siege",
            ["cod.exe"] = "Call of Duty",
            ["GTA5.exe"] = "Grand Theft Auto V",
            ["GTA5_Enhanced.exe"] = "Grand Theft Auto V",
            ["RDR2.exe"] = "Red Dead Redemption 2",
            ["TslGame.exe"] = "PUBG: BATTLEGROUNDS",
            ["EscapeFromTarkov.exe"] = "Escape from Tarkov",
            ["RustClient.exe"] = "Rust",
            ["DeadByDaylight-Win64-Shipping.exe"] = "Dead by Daylight",
            ["DeadByDaylight-WinGDK-Shipping.exe"] = "Dead by Daylight",
            ["Minecraft.Windows.exe"] = "Minecraft",
            ["RobloxPlayerBeta.exe"] = "Roblox",
            ["Wow.exe"] = "World of Warcraft",
            ["WowClassic.exe"] = "World of Warcraft Classic",
            ["Diablo IV.exe"] = "Diablo IV",
            ["Hearthstone.exe"] = "Hearthstone",
            ["SC2_x64.exe"] = "StarCraft II",
            ["GenshinImpact.exe"] = "Genshin Impact",
            ["StarRail.exe"] = "Honkai: Star Rail",
            ["ZenlessZoneZero.exe"] = "Zenless Zone Zero",
            ["Marvel-Win64-Shipping.exe"] = "Marvel Rivals",
            ["Discovery.exe"] = "THE FINALS",
            ["PathOfExile.exe"] = "Path of Exile",
            ["PathOfExileSteam.exe"] = "Path of Exile",
            ["destiny2.exe"] = "Destiny 2",
            ["Warframe.x64.exe"] = "Warframe",
            ["osu!.exe"] = "osu!",
            ["FIFA23.exe"] = "FIFA 23",
            ["FC24.exe"] = "EA SPORTS FC 24",
            ["FC25.exe"] = "EA SPORTS FC 25",
            ["FC26.exe"] = "EA SPORTS FC 26",
            ["bf6.exe"] = "Battlefield 6",
            ["bf2042.exe"] = "Battlefield 2042",
            ["deadlock.exe"] = "Deadlock",
            ["project8.exe"] = "Deadlock",
        };

    /// <summary>Lanceurs, outils et anti-cheats installés dans les mêmes dossiers que les jeux.</summary>
    public static readonly IReadOnlySet<string> NeverGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "steam.exe", "steamwebhelper.exe", "steamservice.exe", "gameoverlayui.exe", "steamvr.exe", "vrmonitor.exe",
        "EpicGamesLauncher.exe", "EpicWebHelper.exe", "EADesktop.exe", "EALauncher.exe", "Origin.exe",
        "RiotClientServices.exe", "RiotClientUx.exe", "RiotClientUxRender.exe", "Riot Client.exe",
        "LeagueClient.exe", "LeagueClientUx.exe", "LeagueClientUxRender.exe", "vgtray.exe", "vgc.exe",
        "Battle.net.exe", "Battle.net Launcher.exe", "Agent.exe", "BlizzardError.exe",
        "UbisoftConnect.exe", "upc.exe", "UplayWebCore.exe", "GalaxyClient.exe", "GalaxyClient Helper.exe",
        "Launcher.exe", "PlayGTAV.exe", "GTAVLauncher.exe", "RockstarService.exe", "SocialClubHelper.exe",
        "BsgLauncher.exe", "FortniteLauncher.exe", "FortniteClient-Win64-Shipping_BE.exe",
        "FortniteClient-Win64-Shipping_EAC.exe", "EasyAntiCheat.exe", "EasyAntiCheat_EOS.exe", "start_protected_game.exe",
        "BEService.exe", "UnityCrashHandler64.exe", "UnityCrashHandler32.exe", "CrashReportClient.exe", "crashpad_handler.exe",
        "wallpaper32.exe", "wallpaper64.exe", "ui32.exe", "obs64.exe", "Medal.exe", "Overwolf.exe", "Discord.exe",
        "explorer.exe", "GameBar.exe", "XboxPcApp.exe", "ApplicationFrameHost.exe", "RobloxPlayerLauncher.exe",
        "blender.exe", "aseprite.exe", "RPG_RT_Launcher.exe", "ArxRewind.exe", "ArxRewind.App.exe", "ArxMesure.exe", "ArxVoix.exe",
    };

    /// <summary>Morceaux de chemin propres aux dossiers d'installation de jeux.</summary>
    public static readonly string[] LibraryMarkers =
    [
        @"\steamapps\common\",
        @"\Epic Games\",
        @"\Riot Games\",
        @"\XboxGames\",
        @"\GOG Galaxy\Games\",
        @"\GOG Games\",
        @"\Ubisoft Game Launcher\games\",
        @"\EA Games\",
        @"\Origin Games\",
        @"\Battle.net\Games\",
    ];
}
