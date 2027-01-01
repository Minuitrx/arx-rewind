using Arx.Core.Editing;
using Arx.Core.Shield;
using Arx.Core.Util;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia;

namespace Arx.Studio;

/// <summary>Le bouclier de partage : chercher, montrer et cacher les informations privées.</summary>
internal sealed partial class EditorPage
{
    private readonly ContentControl _shieldHost = new();
    private readonly ShieldView _shieldView = new();
    private readonly List<ZoneChoice> _zones = [];
    private bool _scanning;

    internal IReadOnlyList<ZoneChoice> Zones => _zones;

    private EditPart WithMasks(EditPart part) =>
        part with { Masks = [.. _zones.Where(z => z.Blur == true && z.Path == part.Path).Select(z => new EditMask(z.Zone.Box, z.Zone.Start, z.Zone.End))] };

    /// <summary>Les zones qui tombent dans ce qui sera partagé. Une partie coupée n'intéresse personne.</summary>
    private List<ZoneChoice> UsedZones => [.. _zones.Where(z => _parts.Any(p => p.Path == z.Path && z.Zone.Start < p.Out && z.Zone.End > p.In))];

    private void ShowZones()
    {
        var part = _parts[_selected];
        // Recadrée, l'image n'a plus les mêmes repères : les contours seraient faux.
        _shieldView.Show(_shape == FrameShape.Original ? [.. _zones.Where(z => z.Path == part.Path)] : [], SourcePosition, (double)part.Media.Width / part.Media.Height);
    }

    private void BuildShield()
    {
        var column = Look.Column(8);
        var used = UsedZones;
        foreach (var choice in used)
        {
            var zone = choice.Zone;
            string label = _text.SecretName(zone.Kind);
            var detail = new TextBlock { Text = zone.Kind == SecretKind.Manual ? _text.WholeClip : zone.Text, FontSize = 12, Foreground = Look.Quiet, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 220 };
            var go = Look.Button(Look.Column(0, Look.Text(label, 13), detail), () => GoTo(choice), hint: $"{label} {zone.Text}");
            go.Padding = new Thickness(0, 2);
            go.HorizontalAlignment = HorizontalAlignment.Left;
            var decide = Look.Choice<int>([(1, _text.BlurZone), (0, _text.LeaveZone)], choice.Blur switch { true => 1, false => 0, _ => -1 }, value =>
            {
                choice.Blur = value == 1;
                GoTo(choice);
            });
            column.Children.Add(Look.Column(4, go, decide));
        }
        if (used.Count(z => z.Blur is null) > 1) column.Children.Add(Look.Button(_text.BlurAll, () => Decide(true), "raised"));
        column.Children.Add(Look.Button(_text.FindSecrets, Scan, "raised"));
        column.Children.Add(Look.Button(_text.DrawZone, DrawZone));
        column.Children.Add(Look.Wrapped(_text.ShieldNote));
        foreach (var child in column.Children) child.HorizontalAlignment = HorizontalAlignment.Left;
        _shieldHost.Content = column;
    }

    private void Decide(bool blur)
    {
        foreach (var zone in UsedZones.Where(z => z.Blur is null)) zone.Blur = blur;
        BuildShield();
        Changed();
    }

    private void GoTo(ZoneChoice choice)
    {
        int index = _parts.FindIndex(p => p.Path == choice.Path && choice.Zone.Start < p.Out && choice.Zone.End > p.In);
        if (index < 0) return;
        var part = _parts[index];
        // Une zone à la main dure tout le clip : inutile de bouger. Les autres débordent un peu de
        // l'information : leur milieu la montre à coup sûr.
        if (choice.Zone.Kind == SecretKind.Manual && index == _selected)
        {
            Changed();
            return;
        }
        double at = (Math.Max(choice.Zone.Start, part.In) + Math.Min(choice.Zone.End, part.Out)) / 2;
        SeekTo(StartOf(index) + (at - part.In) / part.Speed);
    }

    private void DrawZone()
    {
        if (_shape != FrameShape.Original)
        {
            _window.Toast(_text.DrawNeedsOriginal);
            return;
        }
        _player.Stop();
        UpdateLabels();
        _shieldView.StartDrawing();
        _window.Toast(_text.DrawHint);
    }

    private void AddZone(Box box)
    {
        var part = _parts[_selected];
        _zones.Add(new ZoneChoice(part.Path, new ShieldZone(SecretKind.Manual, "", box, 0, part.Media.Seconds)) { Blur = true });
        BuildShield();
        Changed();
    }

    internal async void Scan()
    {
        if (_scanning || _exporting) return;
        if (_studio.Services.GameRunning)
        {
            _window.Toast(_text.GameFirst);
            return;
        }
        using var reader = _studio.Services.OpenTextReader();
        if (reader is null)
        {
            _window.Toast(_text.NoTextReader);
            return;
        }
        _scanning = true;
        _player.Stop();
        UpdateLabels();
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var scanner = new ShieldScanner(_studio.Tool);
            var clips = _parts.GroupBy(p => p.Path).Select(g => (Path: g.Key, g.First().Media, From: g.Min(p => p.In), To: g.Max(p => p.Out))).ToList();
            double total = clips.Sum(c => c.To - c.From), done = 0;
            var found = new List<ZoneChoice>();
            _window.Progress(_text.Scanning(0));
            foreach (var clip in clips)
            {
                double before = done, length = clip.To - clip.From;
                var progress = new Progress<double>(p => { if (_scanning) _window.Progress(_text.Scanning((int)((before + p * length) / total * 100))); });
                var zones = await Task.Run(() => scanner.RunAsync(clip.Path, clip.Media, clip.From, clip.To, _studio.Current.PrivateNames, reader, progress, _closed.Token));
                // Une réponse déjà donnée au même endroit est gardée.
                found.AddRange(zones.Select(z => new ZoneChoice(clip.Path, z)
                {
                    Blur = _zones.Find(o => o.Path == clip.Path && o.Zone.Kind == z.Kind && o.Zone.Box.Overlap(z.Box) > 0.5 && o.Zone.Start < z.End && o.Zone.End > z.Start)?.Blur,
                }));
                done += length;
            }
            _scanning = false;
            _zones.RemoveAll(z => z.Zone.Kind != SecretKind.Manual && clips.Any(c => c.Path == z.Path));
            _zones.AddRange(found);
            Log.Info("bouclier", $"{found.Count} zone(s) sur {total:0} s de vidéo, en {clock.Elapsed.TotalSeconds:0.0} s");
            _window.Toast(_text.SecretsFound(found.Count));
            BuildShield();
            if (found.Count > 0) GoTo(found[0]);
            Avalonia.Threading.Dispatcher.UIThread.Post(() => _shieldHost.BringIntoView(), Avalonia.Threading.DispatcherPriority.Background);
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Log.Error("bouclier", "Analyse impossible", e);
            _window.Toast(_text.Failed(_text.Unreadable));
        }
        finally
        {
            _scanning = false;
        }
    }

    /// <summary>Rien ne part tant qu'une zone proposée attend une réponse.</summary>
    private bool AskAboutZones(Action go)
    {
        int open = UsedZones.Count(z => z.Blur is null);
        if (open == 0) return false;
        void Answer(bool blur)
        {
            _window.CloseSheet();
            Decide(blur);
            go();
        }
        var buttons = Look.Row(8, Look.Button(_text.Cancel, _window.CloseSheet), Look.Button(_text.LeaveAll, () => Answer(false), "raised"), Look.Button(_text.BlurAll, () => Answer(true), "primary"));
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        _window.ShowSheet(Look.Column(22, Look.Wrapped(_text.OpenZones(open), 15, Look.Ink), buttons), 480);
        return true;
    }
}
