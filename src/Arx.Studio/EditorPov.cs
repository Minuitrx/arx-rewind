using Arx.Core.Clips;
using Arx.Core.Config;
using Arx.Core.Editing;
using Arx.Core.Library;
using Arx.Core.Pov;
using Arx.Core.Util;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace Arx.Studio;

/// <summary>Multi-POV : ajouter la vue d'un ami, la caler, choisir qui l'on voit, envoyer la sienne.</summary>
internal sealed partial class EditorPage
{
    private const int MostFriends = 3, SplitView = 100, InsetView = 101;

    private sealed class Friend(string path, MediaInfo media, string name, SyncResult sync)
    {
        public string Path { get; } = path;
        public MediaInfo Media { get; } = media;
        public string Name { get; } = name;
        public SyncMethod Method { get; } = sync.Method;
        public double Offset { get; set; } = sync.Offset;
        public bool Moved { get; set; }
    }

    private readonly ContentControl _povHost = new();
    private readonly Dictionary<string, List<Friend>> _friends = [];
    private bool _syncing;

    private List<Friend> FriendsOf(string path) => _friends.GetValueOrDefault(path) ?? [];

    private EditPart WithAngles(EditPart part) => part with
    {
        Angles = [.. FriendsOf(part.Path).Select(f => new EditAngle { Path = f.Path, Media = f.Media, Offset = f.Offset, Masks = MasksOf(f.Path) })],
    };

    /// <summary>Tout ce que le montage montre : quel fichier, de quand à quand, et son décalage avec le morceau.</summary>
    private IEnumerable<(int Part, int Camera, string Path, MediaInfo Media, double From, double To, double Offset)> Seen()
    {
        for (int i = 0; i < _parts.Count; i++)
        {
            var part = WithAngles(_parts[i]);
            foreach (int camera in part.Visible)
            {
                if (camera == 0) { yield return (i, 0, part.Path, part.Media, part.In, part.Out, 0); continue; }
                var angle = part.Angles[camera - 1];
                yield return (i, camera, angle.Path, angle.Media, Math.Max(0, part.In + angle.Offset), Math.Min(angle.Media.Seconds, part.Out + angle.Offset), angle.Offset);
            }
        }
    }

    private void BuildPov()
    {
        var part = _parts[_selected];
        var friends = FriendsOf(part.Path);
        var column = Look.Column(8);
        if (friends.Count > 0)
        {
            var options = new List<(int, string)> { (0, _text.You) };
            options.AddRange(friends.Select((f, i) => (i + 1, f.Name)));
            options.Add((SplitView, _text.SplitScreen));
            options.Add((InsetView, _text.Inset));
            int now = part.View.Layout switch { ViewLayout.Split => SplitView, ViewLayout.Inset => InsetView, _ => part.View.Main };
            column.Children.Add(Look.Choice(options, now, value => SetView(value switch
            {
                SplitView => new EditView(ViewLayout.Split),
                InsetView => new EditView(ViewLayout.Inset, part.View.Main),
                _ => new EditView(ViewLayout.Single, value),
            })));
            if (part.View.Layout == ViewLayout.Inset)
                column.Children.Add(Look.Column(4, Look.Text(_text.BigView, 12, Look.Quiet), Look.Choice(options.Take(friends.Count + 1), part.View.Main, value => SetView(new EditView(ViewLayout.Inset, value)))));
            if (!WithAngles(part).Cameras.Skip(1).Any()) column.Children.Add(Look.Wrapped(_text.NotFilmedHere, 12, Look.Accent));
            if (_parts.Count(p => p.Path == part.Path) > 1 && _parts.Any(p => p.Path == part.Path && p.View != part.View)) column.Children.Add(Look.Button(_text.ViewEverywhere, () => SetViewEverywhere(part.View)));
            column.Children.Add(Look.Button(_text.AutoCamera, AutoCamera, "raised", _text.AutoCameraHint));
            foreach (var friend in friends) column.Children.Add(FriendRow(friend));
        }
        else column.Children.Add(Look.Wrapped(_text.PovWhat));
        if (friends.Count < MostFriends) column.Children.Add(Look.Button(_text.AddFriend, PickFriend, friends.Count == 0 ? "raised" : ""));
        column.Children.Add(Look.Button(_text.SendMyView, SendMyView, hint: _text.SendHint(_studio.Current.ShareTargetMb)));
        foreach (var child in column.Children) child.HorizontalAlignment = HorizontalAlignment.Left;
        _povHost.Content = column;
    }

    private Control FriendRow(Friend friend)
    {
        string state = friend.Moved ? _text.SyncedByHand : friend.Method switch
        {
            SyncMethod.Voices or SyncMethod.Game => _text.SyncedBySound,
            SyncMethod.OneVoice or SyncMethod.Mix => _text.SyncedRoughly,
            SyncMethod.Clock => _text.SyncedByClock,
            _ => _text.NotSynced,
        };
        bool sure = friend.Moved || friend.Method is SyncMethod.Voices or SyncMethod.Game;
        var title = Look.Text(friend.Name, 13);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.MaxWidth = 220;
        void Nudge(double by)
        {
            friend.Offset += by;
            friend.Moved = true;
            BuildPov();
            Changed();
        }
        // Montrer un instant plus tardif de son clip fait arriver l'action plus tôt à l'écran.
        var adjust = Look.Row(0,
            Look.Button(_text.Earlier, () => Nudge(0.05), hint: _text.EarlierHint(friend.Name)),
            Look.Button(_text.Later, () => Nudge(-0.05), hint: _text.LaterHint(friend.Name)),
            Look.Button(_text.Remove, () => RemoveFriend(friend), hint: $"{_text.Remove} : {friend.Name}"));
        foreach (var button in adjust.Children.OfType<Button>()) button.Padding = new Avalonia.Thickness(0, 4, 14, 4);
        return Look.Column(1, title, Look.Wrapped(state, 12, sure ? Look.Quiet : Look.Accent), adjust);
    }

    private void SetView(EditView view)
    {
        _parts[_selected] = _parts[_selected] with { View = view };
        BuildPov();
        BuildShield();
        Changed();
    }

    private void SetViewEverywhere(EditView view)
    {
        string path = _parts[_selected].Path;
        for (int i = 0; i < _parts.Count; i++) if (_parts[i].Path == path) _parts[i] = _parts[i] with { View = view };
        BuildPov();
        BuildShield();
        Changed();
    }

    private async void PickFriend()
    {
        var picked = await _window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = _text.AddFriend, FileTypeFilter = [new FilePickerFileType("Vidéo") { Patterns = ["*.mp4", "*.mov", "*.mkv"] }],
        });
        if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } path) await AddFriendAsync(path);
    }

    internal async Task AddFriendAsync(string path)
    {
        if (_syncing || _exporting || _scanning) return;
        if (_studio.Services.GameRunning)
        {
            _window.Toast(_text.GameFirst);
            return;
        }
        var part = _parts[_selected];
        var friends = FriendsOf(part.Path);
        if (friends.Count >= MostFriends || path == part.Path || friends.Any(f => f.Path == path))
        {
            _window.Toast(_text.AlreadyThere);
            return;
        }
        _syncing = true;
        _player.Stop();
        UpdateLabels();
        try
        {
            _window.Progress(_text.Syncing);
            var media = await _studio.Tool.ProbeAsync(path, _closed.Token);
            double from = _parts.Where(p => p.Path == part.Path).Min(p => p.In), to = _parts.Where(p => p.Path == part.Path).Max(p => p.Out);
            var sync = await new PovSync(_studio.Tool).RunAsync(part.Path, part.Media, from, to, path, media, _closed.Token);
            string name = media.Player ?? _text.Friend(friends.Count(f => f.Media.Player is null) + 1);
            _friends[part.Path] = [.. friends, new Friend(path, media, name, sync)];
            // Le résultat se voit tout de suite : les deux vues côte à côte.
            for (int i = 0; i < _parts.Count; i++) if (_parts[i].Path == part.Path && _parts[i].View == new EditView()) _parts[i] = _parts[i] with { View = new EditView(ViewLayout.Split) };
            _syncing = false;
            _window.Toast(sync.IsSure ? _text.SyncDone : sync.Method == SyncMethod.None ? _text.SyncFailed : _text.SyncToCheck);
            Refresh();
            Changed();
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Log.Error("multi-pov", $"Vue illisible : {path}", e);
            _window.Toast(_text.Unreadable);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void RemoveFriend(Friend friend)
    {
        string path = _parts[_selected].Path;
        int gone = _friends[path].IndexOf(friend) + 1;
        _friends[path].Remove(friend);
        for (int i = 0; i < _parts.Count; i++)
        {
            var view = _parts[i].View;
            if (_parts[i].Path != path) continue;
            if (_friends[path].Count == 0 || (view.Main == gone && view.Layout == ViewLayout.Single)) view = new EditView();
            else if (view.Main >= gone) view = view with { Main = view.Main == gone ? 0 : view.Main - 1 };
            _parts[i] = _parts[i] with { View = view };
        }
        Refresh();
        Changed();
    }

    /// <summary>Un changement de caméra là où l'action passe de l'un à l'autre. Chaque plan reste un morceau à modifier.</summary>
    internal async void AutoCamera()
    {
        if (_syncing || _exporting || _scanning) return;
        if (_studio.Services.GameRunning)
        {
            _window.Toast(_text.GameFirst);
            return;
        }
        _syncing = true;
        _player.Stop();
        try
        {
            _window.Progress(_text.ChoosingCameras);
            string path = _parts[_selected].Path;
            var friends = FriendsOf(path).ToList();
            var sync = new PovSync(_studio.Tool);
            var result = new List<EditPart>();
            foreach (var part in Joined(_parts))
            {
                if (part.Path != path) { result.Add(part); continue; }
                var levels = await Task.WhenAll(friends.Select(f => sync.ActivityAsync(f.Path, f.Media, f.Offset, part.In, part.Out, _closed.Token))
                    .Prepend(sync.ActivityAsync(part.Path, part.Media, 0, part.In, part.Out, _closed.Token)));
                result.AddRange(PovDirector.Cut(levels, part.In, part.Out).Select(shot => part with { In = shot.Start, Out = shot.End, View = new EditView(ViewLayout.Single, shot.Camera) }));
            }
            int cameras = result.Where(p => p.Path == path).Count();
            _parts.Clear();
            _parts.AddRange(result);
            _syncing = false;
            _window.Toast(_text.CamerasChosen(cameras));
            Select(0);
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Log.Error("multi-pov", "Choix des caméras impossible", e);
            _window.Toast(_text.Failed(_text.Unreadable));
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>Recolle les morceaux qui se suivent : relancer le choix des caméras repart du clip entier.</summary>
    private static List<EditPart> Joined(IEnumerable<EditPart> parts)
    {
        var joined = new List<EditPart>();
        foreach (var part in parts)
            if (joined.Count > 0 && joined[^1] is var last && last.Path == part.Path && last.Speed == part.Speed && Math.Abs(last.Out - part.In) < 0.01) joined[^1] = last with { Out = part.Out };
            else joined.Add(part);
        return joined;
    }

    /// <summary>Le morceau choisi, avec ses pistes séparées et son heure exacte, prêt à coller dans Discord.</summary>
    private async void SendMyView()
    {
        if (_syncing || _exporting || _scanning || AskAboutZones(SendMyView)) return;
        _exporting = true;
        _player.Stop();
        UpdateLabels();
        string player = _studio.Current.PlayerName ?? "";
        string name = ClipNaming.Sanitize(player.Length > 0 ? $"{_file.Game} - {_text.ViewOf(player)}" : $"{_file.Game} - {_text.MyView}");
        await _window.CopySmallAsync(Project with { Parts = [Project.Parts[_selected]] }, name, forFriend: true);
        _exporting = false;
    }
}
