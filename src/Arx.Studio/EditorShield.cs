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

    private EditMask[] MasksOf(string path) => [.. _zones.Where(z => z.Blur == true && z.Path == path).Select(z => new EditMask(z.Zone.Box, z.Zone.Start, z.Zone.End))];

    private EditPart WithMasks(EditPart part) => part with { Masks = MasksOf(part.Path) };

    /// <summary>Les zones qui tombent dans ce qui sera partagé. Une partie coupée n'intéresse personne.</summary>
    private List<ZoneChoice> UsedZones
    {
        get
        {
            var seen = Seen().ToList();
            return [.. _zones.Where(z => seen.Any(s => s.Path == z.Path && z.Zone.Start < s.To && z.Zone.End > s.From))];
        }
    }

    private void ShowZones()
    {
        var (width, height) = Project.OutputSize;
        var shown = new List<ShownZone>();
        // Recadrée, l'image n'a plus les mêmes repères : les contours seraient faux.
        if (_shape == FrameShape.Original && _zones.Count > 0)
        {
            var cells = CellsNow();
            foreach (var seen in Seen().Where(s => s.Part == _selected))
            {
                double at = SourcePosition + seen.Offset;
                var cell = cells.First(c => c.Camera == seen.Camera);
                shown.AddRange(_zones.Where(z => z.Path == seen.Path && at >= z.Zone.Start && at <= z.Zone.End).Select(z => new ShownZone(z, ViewCells.Place(z.Zone.Box, seen.Media, cell, width, height))));
            }
        }
        _shieldView.Show(shown, (double)width / height);
    }

    private IReadOnlyList<ViewCell> CellsNow()
    {
        var part = WithAngles(_parts[_selected]);
        var (width, height) = Project.OutputSize;
        return ViewCells.Of(part.View, part.Visible, width, height);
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
        var places = Seen().Where(s => s.Path == choice.Path && choice.Zone.Start < s.To && choice.Zone.End > s.From).ToList();
        if (places.Count == 0) return;
        var place = places.Find(p => p.Part == _selected) is { Path: not null } here ? here : places[0];
        int index = place.Part;
        var part = _parts[index];
        // Une zone à la main dure tout le clip : inutile de bouger. Les autres débordent un peu de
        // l'information : leur milieu la montre à coup sûr.
        if (choice.Zone.Kind == SecretKind.Manual && index == _selected)
        {
            Changed();
            return;
        }
        double at = (Math.Max(choice.Zone.Start, place.From) + Math.Min(choice.Zone.End, place.To)) / 2 - place.Offset;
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

    internal void AddZone(Box box)
    {
        // La zone appartient à la vue sur laquelle elle est tracée, la plus au-dessus d'abord.
        var (width, height) = Project.OutputSize;
        double x = (box.X + box.Width / 2) * width, y = (box.Y + box.Height / 2) * height;
        var cell = CellsNow().Last(c => c.Camera == CellsNow()[0].Camera || (x >= c.X && x <= c.X + c.Width && y >= c.Y && y <= c.Y + c.Height));
        var seen = Seen().First(s => s.Part == _selected && s.Camera == cell.Camera);
        _zones.Add(new ZoneChoice(seen.Path, new ShieldZone(SecretKind.Manual, "", ViewCells.Unplace(box, seen.Media, cell, width, height), 0, seen.Media.Seconds)) { Blur = true });
        BuildShield();
        Changed();
    }

    internal async void Scan()
    {
        if (_scanning || _exporting || _syncing) return;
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
            var clips = Seen().GroupBy(p => p.Path).Select(g => (Path: g.Key, g.First().Media, From: g.Min(p => p.From), To: g.Max(p => p.To))).ToList();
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
