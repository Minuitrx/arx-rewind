using Arx.Core;
using Arx.Core.Capture;
using Arx.Core.Config;
using Arx.Core.Input;
using Arx.Core.Util;
using Arx.Windows.Capture;
using Arx.Windows.Shell;

namespace Arx.Agent;

/// <summary>Menu de l'icône. Les réglages courants y sont aussi, sans ouvrir l'interface.</summary>
internal sealed class AgentMenu(AgentApp app)
{
    private static readonly int[] Durations = [15, 30, 45, 60, 90, 120, 180, 300, 600];
    private static readonly int[] Heights = [720, 1080, 1440, 2160, 0];
    private static readonly int[] Rates = [30, 60, 120];
    private readonly Strings _text = app.Text;
    private readonly Settings _settings = app.Settings.Current;

    public PopupMenu Build()
    {
        var status = app.Capture.Status;
        var menu = new PopupMenu();
        if (app.UpdateVersion is { } version) menu.Item(_text.InstallUpdate(version), app.InstallUpdate).Separator();

        long opened = Clock.Now;
        menu.Item(_text.MenuClip(_settings.ClipHotkey), () => app.SaveClip(opened), isDefault: true)
            .Item(status.Recording ? _text.MenuStopRecording(_settings.RecordingHotkey) : _text.MenuStartRecording(_settings.RecordingHotkey), app.ToggleRecording)
            .Item(_text.MenuScreenshot(_settings.ScreenshotHotkey), app.TakeScreenshot)
            .Item(_text.MenuOpenInterface, app.OpenInterface)
            .Item(_text.MenuOpenFolder, OpenClips)
            .Separator()
            .Submenu(_text.MenuDuration, DurationMenu)
            .Submenu(_text.MenuVideo, VideoMenu)
            .Submenu(_text.MenuAudio, AudioMenu)
            .Submenu(_text.MenuGames, m => GamesMenu(m, status))
            .Submenu(_text.MenuShortcuts, ShortcutsMenu)
            .Submenu(_text.MenuFeedback, FeedbackMenu)
            .Submenu(_text.MenuGeneral, GeneralMenu)
            .Submenu(_text.MenuHelp, HelpMenu)
            .Separator()
            .Item(_text.MenuQuit, MessageWindow.Quit);
        return menu;
    }

    private void Change(Func<Settings, Settings> change) => app.Settings.Update(change);

    private void OpenClips()
    {
        string folder = app.ClipsFolder();
        try { Directory.CreateDirectory(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("dossier", e.Message); }
        FolderDialogs.Open(folder);
    }

    private void DurationMenu(PopupMenu menu)
    {
        foreach (int seconds in Durations)
            menu.Item(_text.Seconds(seconds), () => Change(s => s with { BufferSeconds = seconds }), _settings.BufferSeconds == seconds);
    }

    private void VideoMenu(PopupMenu menu)
    {
        var (width, height) = VideoFormat.OutputSize(app.LastSize.Width, app.LastSize.Height, _settings.MaxHeight, _settings.Codec);
        menu.Submenu(_text.MenuQuality, m =>
        {
            foreach (var quality in Enum.GetValues<VideoQuality>())
            {
                double megabits = VideoFormat.Bitrate(width, height, _settings.Fps, quality, _settings.Codec) / 1e6;
                m.Item(_text.QualityName(quality, megabits), () => Change(s => s with { Quality = quality }), _settings.Quality == quality);
            }
        });
        menu.Submenu(_text.MenuResolution, m =>
        {
            foreach (int limit in Heights)
                m.Item(_text.ResolutionName(limit), () => Change(s => s with { MaxHeight = limit }), _settings.MaxHeight == limit);
        });
        menu.Submenu(_text.MenuFps, m =>
        {
            foreach (int fps in Rates) m.Item(fps.ToString(), () => Change(s => s with { Fps = fps }), _settings.Fps == fps);
        });
        menu.Submenu(_text.MenuCodec, m => m
            .Item("H.264", () => Change(s => s with { Codec = VideoCodec.H264 }), _settings.Codec == VideoCodec.H264)
            .Item("HEVC (H.265)", () => Change(s => s with { Codec = VideoCodec.Hevc }), _settings.Codec == VideoCodec.Hevc)
            .Item("AV1", () => Change(s => s with { Codec = VideoCodec.Av1 }), _settings.Codec == VideoCodec.Av1));
        menu.Submenu(_text.MenuEncoder, m =>
        {
            foreach (var choice in Enum.GetValues<EncoderChoice>())
                m.Item(_text.EncoderName(choice), () => Change(s => s with { Encoder = choice }), _settings.Encoder == choice);
        });
        menu.Submenu(_text.MenuBuffer, m =>
        {
            foreach (var mode in Enum.GetValues<BufferMode>())
                m.Item(_text.BufferName(mode), () => Change(s => s with { BufferMode = mode }), _settings.BufferMode == mode);
        });
        menu.Submenu(_text.MenuTarget, m =>
        {
            foreach (var target in Enum.GetValues<CaptureTarget>())
                m.Item(_text.TargetName(target), () => Change(s => s with { Target = target }), _settings.Target == target);
        });
        menu.Item(_text.CaptureCursor, () => Change(s => s with { CaptureCursor = !s.CaptureCursor }), _settings.CaptureCursor);
    }

    private void AudioMenu(PopupMenu menu) => menu
        .Item(_text.AudioGame, () => Change(s => s with { GameAudio = !s.GameAudio }), _settings.GameAudio)
        .Item(_text.AudioMicrophone, () => Change(s => s with { MicrophoneAudio = !s.MicrophoneAudio }), _settings.MicrophoneAudio)
        .Item(_text.AudioChat, () => Change(s => s with { ChatAudio = !s.ChatAudio }), _settings.ChatAudio)
        .Separator()
        .Item(_text.AudioNoise, () => Change(s => s with { NoiseReduction = !s.NoiseReduction }), _settings.NoiseReduction, _settings.MicrophoneAudio)
        .Separator()
        .Item(_text.VoiceOption, () => Change(s => s with { VoiceEnabled = !s.VoiceEnabled }), _settings.VoiceEnabled);

    private void GamesMenu(PopupMenu menu, CaptureStatus status)
    {
        if (app.Capture.LastUnknownExe is { } exe)
            menu.Item(_text.AddGame(exe), () => Change(s => s with
            {
                CustomGames = [.. s.CustomGames.Where(g => !g.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)),
                    new CustomGame { Exe = exe, Name = Path.GetFileNameWithoutExtension(exe) }],
                IgnoredGames = [.. s.IgnoredGames.Where(g => !g.Equals(exe, StringComparison.OrdinalIgnoreCase))],
            }));
        else menu.Label(_text.NoRecentProgram);

        if (app.Capture.CurrentGameExe is { } playing && status.State != CaptureState.Idle)
            menu.Item(_text.IgnoreGame(status.Game), () => Change(s => s with
            {
                IgnoredGames = [.. s.IgnoredGames, playing],
                CustomGames = [.. s.CustomGames.Where(g => !g.Exe.Equals(playing, StringComparison.OrdinalIgnoreCase))],
            }));
        bool choices = _settings.CustomGames.Length + _settings.IgnoredGames.Length > 0;
        menu.Item(_text.ForgetGameChoices, () => Change(s => s with { CustomGames = [], IgnoredGames = [] }), enabled: choices)
            .Separator()
            .Item(_text.CaptureDesktop, () => Change(s => s with { CaptureDesktop = !s.CaptureDesktop }), _settings.CaptureDesktop);
    }

    private void ShortcutsMenu(PopupMenu menu) => menu
        .Item(_text.ChangeClipKey(_settings.ClipHotkey), () => Learn((s, key) => s with { ClipHotkey = key }))
        .Item(_text.ChangeRecordingKey(_settings.RecordingHotkey), () => Learn((s, key) => s with { RecordingHotkey = key }))
        .Item(_text.ChangeScreenshotKey(_settings.ScreenshotHotkey), () => Learn((s, key) => s with { ScreenshotHotkey = key }));

    private void Learn(Func<Settings, string, Settings> apply)
    {
        app.Notify(_text.PressNewKey, OverlayTone.Neutral, 10);
        app.Hotkeys.LearnKey(hotkey => app.Window.Post(() =>
        {
            if (hotkey is not { } key)
            {
                app.Notify(_text.KeyUnchanged, OverlayTone.Neutral, 2);
                return;
            }
            var current = app.Settings.Current;
            var candidate = apply(current, key.ToString());
            string[] keys = [candidate.ClipHotkey, candidate.RecordingHotkey, candidate.ScreenshotHotkey];
            if (keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() < keys.Length)
            {
                app.Notify(_text.KeyConflict, OverlayTone.Problem, 3);
                return;
            }
            Change(s => apply(s, key.ToString()));
            app.Notify(_text.KeyChanged(key.ToString()), OverlayTone.Success, 3);
        }));
    }

    private void FeedbackMenu(PopupMenu menu) => menu
        .Item(_text.SoundOption, () => Change(s => s with { Sound = !s.Sound }), _settings.Sound)
        .Item(_text.OverlayOption, () => Change(s => s with { Overlay = !s.Overlay }), _settings.Overlay);

    private void GeneralMenu(PopupMenu menu) => menu
        .Item(_text.ChooseFolder, ChooseFolder)
        .Submenu(_text.MenuLanguage, m => m
            .Item(_text.LanguageAuto, () => Change(s => s with { Language = UiLanguage.Auto }), _settings.Language == UiLanguage.Auto)
            .Item("Français", () => Change(s => s with { Language = UiLanguage.French }), _settings.Language == UiLanguage.French)
            .Item("English", () => Change(s => s with { Language = UiLanguage.English }), _settings.Language == UiLanguage.English))
        .Item(_text.StartWithWindows, () => Change(s => s with { StartWithWindows = !s.StartWithWindows }), _settings.StartWithWindows)
        .Item(_text.AutoUpdate, () => Change(s => s with { AutoUpdate = !s.AutoUpdate }), _settings.AutoUpdate);

    private void ChooseFolder()
    {
        if (FolderDialogs.Pick(app.Window.Handle, _text.ChooseFolderTitle) is not { } folder) return;
        string probe = Path.Combine(folder, $".arx-{Guid.NewGuid():N}");
        try
        {
            File.WriteAllText(probe, "");
            File.Delete(probe);
            Change(s => s with { ClipsFolder = folder });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warn("dossier", $"Dossier refusé : {folder} ({e.Message})");
            app.Notify(_text.FolderUnavailable, OverlayTone.Problem, 4);
        }
    }

    private void HelpMenu(PopupMenu menu) => menu
        .Item(_text.Measure, app.OpenMeasureTool)
        .Item(_text.ExportLogs, app.ExportLogs)
        .Item(_text.OpenLogs, () => FolderDialogs.Open(AppPaths.Logs))
        .Separator()
        .Item(_text.CheckUpdate, () => app.CheckForUpdate(announce: true))
        .Label(_text.MenuVersion(AgentApp.Version));
}
