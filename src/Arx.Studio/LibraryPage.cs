using Arx.Core.Clips;
using Arx.Core.Editing;
using Arx.Core.BestOf;
using Arx.Core.Library;
using Arx.Core.Speech;
using Arx.Core.Util;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Arx.Studio;

/// <summary>Tous les clips, par jour. Survoler une vignette parcourt le clip.</summary>
internal sealed class LibraryPage : DockPanel, IDisposable
{
    private const double CardWidth = 268, Gap = 16, Side = 32;
    private sealed record Row(string? Day, ClipFile[] Files);

    private readonly MainWindow _window;
    private readonly Studio _studio;
    private readonly Thumbnails _thumbnails;
    private readonly TextBox _search;
    private readonly TextBlock _summary = Look.Text("", 13, Look.Quiet);
    private readonly WrapPanel _filters = new() { ItemSpacing = 4, LineSpacing = 4 };
    private readonly ItemsControl _list;
    private readonly ContentControl _empty = new() { IsVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private FileSystemWatcher? _watcher;
    private List<ClipFile> _files = [];
    private List<Row> _rows = [];
    private string _filter = "";
    private int _columns = 4;
    private readonly Dictionary<string, SpokenMatch> _spoken = [];
    private readonly ContentControl _proposal = new() { IsVisible = false };
    private readonly Button _bestOf;

    public LibraryPage(MainWindow window)
    {
        _window = window;
        _studio = window.Studio;
        _studio.Library.Load();
        _thumbnails = new Thumbnails(_studio.Tool, Arx.Core.Config.AppPaths.Thumbnails);
        var text = _studio.Text;
        _search = new TextBox { PlaceholderText = _studio.Speech.IsReady ? text.SearchSpoken : text.Search, Width = 300, FontSize = 13, CornerRadius = new CornerRadius(17), Padding = new Thickness(14, 7), MinHeight = 34, VerticalAlignment = VerticalAlignment.Center };
        _search.TextChanged += (_, _) => Build();

        var head = new DockPanel { Margin = new Thickness(Side, 18, Side, 14) };
        _bestOf = Look.Button(text.BestOf, () => { if (Session.Last(_files) is { } session) BestOfSheet.Show(_window, session); }, "raised", text.BestOfHint);
        var actions = Look.Row(10, _bestOf, _search);
        SetDock(actions, Dock.Right);
        head.Children.Add(actions);
        var title = Look.Text(text.Clips, 26, weight: FontWeight.SemiBold);
        title.LetterSpacing = -0.5;
        _summary.Margin = new Thickness(0, 7, 0, 0);
        head.Children.Add(Look.Row(14, title, _summary));
        SetDock(head, Dock.Top);
        Children.Add(head);
        _proposal.Margin = new Thickness(Side, 0, Side, 12);
        SetDock(_proposal, Dock.Top);
        Children.Add(_proposal);
        _filters.Margin = new Thickness(Side - 6, 0, Side, 8);
        SetDock(_filters, Dock.Top);
        Children.Add(_filters);

        _list = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            ItemTemplate = new FuncDataTemplate<Row>((row, _) => row is null ? null : BuildRow(row)),
            Margin = new Thickness(Side, 0, Side, 24),
        };
        Children.Add(new Panel { Children = { new ScrollViewer { Content = _list }, _empty } });
        SizeChanged += (_, e) =>
        {
            int columns = Math.Max(2, (int)((e.NewSize.Width - 2 * Side + Gap) / (CardWidth + Gap)));
            if (columns == _columns) return;
            _columns = columns;
            Build();
        };
        _refresh.Tick += (_, _) => { _refresh.Stop(); Reload(); };
        _studio.Speech.Changed += Summarize;
        _studio.Speech.Transcribed += OnTranscribed;
        Watch();
        Reload();
    }

    public int Count => _files.Count;
    public void FocusSearch() => _search.Focus();
    public void SearchFor(string text) => _search.Text = text;

    private void Watch()
    {
        try
        {
            Directory.CreateDirectory(_studio.ClipsFolder);
            _watcher = new FileSystemWatcher(_studio.ClipsFolder) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size, EnableRaisingEvents = true };
            void Later(object _, FileSystemEventArgs e) => Dispatcher.UIThread.Post(() => { _refresh.Stop(); _refresh.Start(); });
            _watcher.Created += Later;
            _watcher.Deleted += Later;
            _watcher.Renamed += Later;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Log.Warn("bibliothèque", $"Surveillance du dossier impossible : {e.Message}");
        }
    }

    public void Reload()
    {
        _files = ClipFile.Scan(_studio.ClipsFolder);
        if (_files.Count > 0) _studio.Speech.Transcripts.Keep(_files.Select(f => f.Key));
        if (_files.Count > 0) new Arx.Core.Frames.FrameStore(Core.Config.AppPaths.Frames).Keep(_files.Select(f => f.Key));
        _studio.Speech.Queue(_files);
        Summarize();
        Propose();
        BuildFilters();
        Build();
    }

    /// <summary>Fin de session : un best-of est proposé une fois, sur une seule ligne. Rien n'est calculé avant le clic.</summary>
    private void Propose()
    {
        var session = Session.Last(_files);
        _bestOf.IsVisible = session is not null;
        _proposal.IsVisible = session is { Clips.Count: >= 3 } && !_studio.Services.GameRunning && _studio.Current.BestOfSeen is var seen && (seen is null || session.End > seen);
        if (!_proposal.IsVisible) return;
        var text = _studio.Text;
        var line = new DockPanel();
        var answer = Look.Row(4, Look.Button(text.NotNow, () => { _studio.Change(s => s with { BestOfSeen = session!.End }); _proposal.IsVisible = false; }), Look.Button(text.SeeBestOf, () => BestOfSheet.Show(_window, session!), "raised"));
        SetDock(answer, Dock.Right);
        line.Children.Add(answer);
        var words = Look.Text(text.SessionReady(session!.Clips.Count), 13);
        words.VerticalAlignment = VerticalAlignment.Center;
        line.Children.Add(Look.Row(12, new OrbitMark { Width = 20, Height = 20 }, words));
        _proposal.Content = new Border { Child = line, Padding = new Thickness(0, 9), BorderBrush = Look.Line, BorderThickness = new Thickness(0, 1) };
    }

    private void Summarize()
    {
        var text = _studio.Text;
        string summary = _files.Count == 0 ? "" : text.Summary(_files.Count, text.Size(_files.Sum(f => f.Bytes)));
        if (_studio.Speech.State == SpeechState.Working && _studio.Speech.Pending > 0) summary += " · " + text.ListeningTo(_studio.Speech.Pending);
        _summary.Text = summary;
    }

    /// <summary>Une recherche en cours peut gagner un résultat.</summary>
    private void OnTranscribed(string key)
    {
        if (!string.IsNullOrWhiteSpace(_search.Text)) Build();
    }

    private void BuildFilters()
    {
        var text = _studio.Text;
        _filters.Children.Clear();
        if (_files.Count == 0) return;
        var options = new List<(string Value, string Label)> { ("", text.All), ("*", text.Favorites) };
        options.AddRange(_files.GroupBy(f => f.Game).OrderByDescending(g => g.Count()).Take(12).Select(g => ("g:" + g.Key, g.Key)));
        options.AddRange(_studio.Library.AllTags().Take(12).Select(t => ("t:" + t, "#" + t)));
        if (options.All(o => o.Value != _filter)) _filter = "";
        var choice = Look.Choice(options, _filter, value => { _filter = value; Build(); });
        while (choice.Children.Count > 0)
        {
            var child = choice.Children[0];
            choice.Children.RemoveAt(0);
            _filters.Children.Add(child);
        }
        foreach (var child in _filters.Children)
            ((Button)child).Click += (sender, _) => { foreach (var other in _filters.Children) other.Classes.Set("on", other == sender); };
    }

    private bool Passes(ClipFile file)
    {
        var notes = _studio.Library.Get(file.Key);
        bool kept = _filter.Length == 0 || (_filter == "*" ? notes.Favorite :
            _filter[0] == 'g' ? file.Game == _filter[2..] : notes.Tags.Contains(_filter[2..], StringComparer.CurrentCultureIgnoreCase));
        if (!kept) return false;
        string query = _search.Text ?? "";
        if (!string.IsNullOrWhiteSpace(query) && _studio.Speech.Transcripts.Get(file.Key) is { } said && SpeechSearch.Find(said, query) is [var first, ..]) _spoken[file.Key] = first;
        return _spoken.ContainsKey(file.Key) || ClipSearch.Matches(file, notes, query);
    }

    private void Build()
    {
        var rows = new List<Row>();
        _spoken.Clear();
        foreach (var day in _files.Where(Passes).GroupBy(f => f.Date.Date))
        {
            bool first = true;
            foreach (var chunk in day.Chunk(_columns))
            {
                rows.Add(new Row(first ? _studio.Text.Day(day.Key, DateTime.Now) : null, chunk));
                first = false;
            }
        }
        _rows = rows;
        _list.ItemsSource = rows;
        _empty.IsVisible = rows.Count == 0;
        if (rows.Count > 0) return;
        var text = _studio.Text;
        _empty.Content = _files.Count > 0 ? Look.Text(text.NoResult, 15, Look.Quiet) : EmptyState(text);
    }

    private Control EmptyState(UiText text)
    {
        var mark = new OrbitMark { Width = 92, Height = 92, HorizontalAlignment = HorizontalAlignment.Center };
        // Un tour à rebours à l'arrivée, puis plus rien ne bouge.
        mark.Animate(1400);
        mark.AttachedToVisualTree += (_, _) => mark.Angle = -135;
        var title = Look.Text(text.EmptyTitle, 20, weight: FontWeight.SemiBold);
        var hint = Look.Wrapped(text.EmptyText(_studio.Current.ClipHotkey), 14);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        hint.TextAlignment = TextAlignment.Center;
        hint.MaxWidth = 380;
        return Look.Column(12, mark, title, hint);
    }

    private Control BuildRow(Row row)
    {
        var cards = new UniformGrid { Columns = _columns, ColumnSpacing = Gap };
        foreach (var file in row.Files) cards.Children.Add(new ClipCard(this, file));
        var content = new StackPanel { Margin = new Thickness(0, 0, 0, 20) };
        if (row.Day is not null)
        {
            var day = Look.Text(row.Day, 13, Look.Quiet, FontWeight.Medium);
            day.Margin = new Thickness(0, 6, 0, 10);
            content.Children.Add(day);
        }
        content.Children.Add(cards);
        return content;
    }

    /// <summary>Flèches du clavier : la vignette voisine, même si elle n'est pas encore à l'écran.</summary>
    private void MoveFocus(ClipFile from, int across, int down)
    {
        int row = _rows.FindIndex(r => r.Files.Contains(from));
        if (row < 0) return;
        int column = Array.IndexOf(_rows[row].Files, from) + across;
        if (column < 0) { row--; column = int.MaxValue; }
        else if (column >= _rows[row].Files.Length && across > 0) { row++; column = 0; }
        row += down;
        if (row < 0 || row >= _rows.Count) return;
        var target = _rows[row].Files[Math.Min(column, _rows[row].Files.Length - 1)];
        _list.ScrollIntoView(row);
        Dispatcher.UIThread.Post(() => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(_list).OfType<ClipCard>().FirstOrDefault(c => c.File == target)?.FocusFrame(), DispatcherPriority.Background);
    }

    // Actions sur un clip

    private void Update(ClipFile file, Func<ClipNotes, ClipNotes> change)
    {
        try
        {
            _studio.Library.Set(file.Key, change(_studio.Library.Get(file.Key)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("bibliothèque", "Enregistrement impossible", e);
            _window.Toast(_studio.Text.Failed(e.Message));
        }
    }

    internal void ToggleFavorite(ClipFile file) => Update(file, n => n with { Favorite = !n.Favorite });

    internal void Open(ClipFile file)
    {
        if (file.Kind == CaptureKind.Screenshot) _ = OpenImageAsync(file.Path);
        else _window.OpenEditor(file, _spoken.GetValueOrDefault(file.Key)?.Start ?? 0);
    }

    private async Task OpenImageAsync(string path)
    {
        if (await _window.StorageProvider.TryGetFileFromPathAsync(new Uri(path)) is { } image) await _window.Launcher.LaunchFileAsync(image);
    }

    private void EditNotes(ClipFile file)
    {
        var text = _studio.Text;
        var notes = _studio.Library.Get(file.Key);
        var title = new TextBox { Text = notes.Title, PlaceholderText = file.Name };
        var tags = new TextBox { Text = string.Join(", ", notes.Tags) };
        void Save()
        {
            Update(file, n => n with { Title = string.IsNullOrWhiteSpace(title.Text) ? null : title.Text.Trim(), Tags = LibraryStore.ParseTags(tags.Text ?? "") });
            _window.CloseSheet();
            Reload();
        }
        var buttons = Look.Row(8, Look.Button(text.Cancel, _window.CloseSheet, "raised"), Look.Button(text.Save, Save, "primary"));
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        tags.KeyDown += (_, e) => { if (e.Key == Key.Enter) Save(); };
        _window.ShowSheet(Look.Column(8, Look.Text(text.Title, 12, Look.Quiet), title, new Border { Height = 4 }, Look.Text(text.Tags, 12, Look.Quiet), tags, new Border { Height = 10 }, buttons));
        title.Focus();
    }

    private void Delete(ClipFile file) => _window.Confirm(_studio.Text.DeleteQuestion(_studio.Library.Get(file.Key).Title ?? file.Name), _studio.Text.Delete, () =>
    {
        if (!_studio.Services.Recycle(file.Path)) return;
        _studio.Library.Forget(file.Key);
        _studio.Speech.Transcripts.Forget(file.Key);
        new Arx.Core.Frames.FrameStore(Core.Config.AppPaths.Frames).Forget(file.Key);
        Reload();
    });

    private async void CopySmall(ClipFile file)
    {
        try
        {
            var media = await _studio.Tool.ProbeAsync(file.Path);
            if (file.Bytes <= _studio.Current.ShareTargetMb * 1_000_000L && media.VideoCodec == "h264")
            {
                await _window.CopyFileAsync(file.Path);
                return;
            }
            await _window.CopySmallAsync(new EditProject { Parts = [new EditPart { Path = file.Path, Media = media, In = 0, Out = media.Seconds }] }, file.Name);
        }
        catch (Exception e)
        {
            Log.Error("partage", $"Lecture impossible : {file.Path}", e);
            _window.Toast(_studio.Text.Unreadable);
        }
    }

    internal ContextMenu MenuFor(ClipFile file)
    {
        var text = _studio.Text;
        var menu = new ContextMenu();
        void Item(string label, Action action)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        if (file.Kind != CaptureKind.Screenshot)
        {
            Item(text.Edit, () => Open(file));
            Item(text.CopyForDiscord(_studio.Current.ShareTargetMb), () => CopySmall(file));
        }
        Item(text.CopyFile, () => _ = _window.CopyFileAsync(file.Path));
        menu.Items.Add(new Separator());
        Item(_studio.Library.Get(file.Key).Favorite ? text.RemoveFavorite : text.AddFavorite, () => { ToggleFavorite(file); Build(); });
        Item(text.TitleAndTags, () => EditNotes(file));
        Item(text.ShowInFolder, () => _studio.Services.Reveal(file.Path));
        menu.Items.Add(new Separator());
        Item(text.Delete, () => Delete(file));
        return menu;
    }

    public void Dispose()
    {
        _studio.Speech.Changed -= Summarize;
        _studio.Speech.Transcribed -= OnTranscribed;
        _refresh.Stop();
        _watcher?.Dispose();
        _list.ItemsSource = null;
    }

    /// <summary>Vignette annoncée comme un bouton par les lecteurs d'écran.</summary>
    private sealed class CardFrame : Border
    {
        protected override Avalonia.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        private sealed class Peer(Control owner) : Avalonia.Automation.Peers.ControlAutomationPeer(owner)
        {
            protected override Avalonia.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() => Avalonia.Automation.Peers.AutomationControlType.Button;
        }
    }

    /// <summary>Un clip : vignette qui se parcourt au survol, titre, jeu et heure.</summary>
    private sealed class ClipCard : StackPanel
    {
        private readonly LibraryPage _page;
        private readonly ClipFile _file;
        private readonly CardFrame _frame;
        private readonly StripView _strip = new() { Height = 150 };
        private readonly TextBlock _duration = Look.Text("", 11.5, weight: FontWeight.Medium);
        private readonly Border _badge;
        private readonly CancellationTokenSource _cancel = new();

        public ClipFile File => _file;
        public void FocusFrame() => _frame.Focus(NavigationMethod.Directional);

        public ClipCard(LibraryPage page, ClipFile file)
        {
            _page = page;
            _file = file;
            Spacing = 8;
            var text = page._studio.Text;
            var notes = page._studio.Library.Get(file.Key);
            _badge = new Border { Child = _duration, Background = new SolidColorBrush(Colors.Black, 0.78), CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 2), Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, IsVisible = false, IsHitTestVisible = false };

            Button star = null!;
            star = Look.Button(StarIcon(notes.Favorite), () =>
            {
                page.ToggleFavorite(file);
                star.Content = StarIcon(page._studio.Library.Get(file.Key).Favorite);
            }, hint: text.Favorites);
            star.Padding = new Thickness(6);
            star.Margin = new Thickness(4);
            star.HorizontalAlignment = HorizontalAlignment.Right;
            star.VerticalAlignment = VerticalAlignment.Top;
            star.Opacity = notes.Favorite ? 1 : 0;
            star.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = Look.Ms(120) }];

            var ring = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(2), BorderBrush = Look.Ink, IsVisible = false, IsHitTestVisible = false };
            var frame = _frame = new CardFrame { Focusable = true, ClipToBounds = true, CornerRadius = new CornerRadius(8), Background = Look.Raised, Cursor = new Cursor(StandardCursorType.Hand), Child = new Panel { Children = { _strip, _badge, star, ring } } };
            Avalonia.Automation.AutomationProperties.SetName(frame, $"{notes.Title ?? file.Game}, {text.Day(file.Date, DateTime.Now)} {file.Date:HH:mm}");
            frame.GotFocus += (_, e) => ring.IsVisible = e.NavigationMethod != NavigationMethod.Pointer;
            frame.LostFocus += (_, _) => ring.IsVisible = false;
            frame.KeyDown += OnKey;
            frame.PointerEntered += (_, _) => star.Opacity = 1;
            frame.PointerExited += (_, _) => { star.Opacity = page._studio.Library.Get(file.Key).Favorite ? 1 : 0; _strip.Progress = null; };
            frame.PointerMoved += (_, e) => _strip.Progress = Math.Clamp(e.GetPosition(frame).X / frame.Bounds.Width, 0, 1);
            frame.Tapped += (_, e) => { if (e.Source is not Avalonia.Visual v || !IsInside(v, star)) page.Open(file); };
            frame.SizeChanged += (_, e) => _strip.Height = e.NewSize.Width * 9 / 16;

            var title = Look.Text(notes.Title ?? file.Game, 13.5, weight: FontWeight.Medium);
            string kind = file.Edited ? (text.IsFrench ? " · montage" : " · edit") : file.Kind switch { CaptureKind.Recording => text.IsFrench ? " · enregistrement" : " · recording", CaptureKind.Screenshot => text.IsFrench ? " · capture" : " · screenshot", _ => "" };
            string tags = notes.Tags.Length > 0 ? "  " + string.Join(" ", notes.Tags.Select(t => "#" + t)) : "";
            var detail = Look.Text($"{(notes.Title is null ? "" : file.Game + " · ")}{file.Date:HH:mm} · {text.Size(file.Bytes)}{kind}{tags}", 12, Look.Quiet);
            var more = Look.Button(Look.Icon(Icons.More, 15, Look.Quiet, filled: true), () => { }, hint: "…");
            more.Padding = new Thickness(6);
            more.Click += (_, _) => { var menu = page.MenuFor(file); menu.PlacementTarget = more; menu.Placement = PlacementMode.BottomEdgeAlignedRight; menu.Open(more); };
            var labels = new DockPanel();
            DockPanel.SetDock(more, Dock.Right);
            labels.Children.Add(more);
            var lines = Look.Column(2, title, detail);
            if (page._spoken.GetValueOrDefault(file.Key) is { } match)
            {
                var when = Look.Text(TimeSpan.FromSeconds(match.Start).ToString(match.Start >= 3600 ? @"h\:mm\:ss" : @"m\:ss"), 12.5, Look.Accent, FontWeight.SemiBold);
                var quote = Look.Text(text.Quote(match.Quote), 12.5);
                quote.TextTrimming = TextTrimming.CharacterEllipsis;
                quote.MaxWidth = CardWidth - 70;
                lines.Children.Add(Look.Row(7, when, quote));
            }
            labels.Children.Add(lines);
            Children.Add(frame);
            Children.Add(labels);
            ContextRequested += (_, e) => { page.MenuFor(file).Open(this); e.Handled = true; };
        }

        private void OnKey(object? sender, KeyEventArgs e)
        {
            // L'étoile est dans la vignette : ses propres touches ne nous regardent pas.
            if (e.Source != _frame || e.KeyModifiers != KeyModifiers.None) return;
            e.Handled = true;
            switch (e.Key)
            {
                case Key.Enter or Key.Space: _page.Open(_file); break;
                case Key.Left: _page.MoveFocus(_file, -1, 0); break;
                case Key.Right: _page.MoveFocus(_file, 1, 0); break;
                case Key.Up: _page.MoveFocus(_file, 0, -1); break;
                case Key.Down: _page.MoveFocus(_file, 0, 1); break;
                case Key.Delete: _page.Delete(_file); break;
                default: e.Handled = false; break;
            }
        }

        private static bool IsInside(Avalonia.Visual visual, Avalonia.Visual parent)
        {
            for (Avalonia.Visual? v = visual; v is not null; v = Avalonia.VisualTree.VisualExtensions.GetVisualParent(v)) if (v == parent) return true;
            return false;
        }

        private static Control StarIcon(bool on) => Look.Icon(Icons.Star, 16, on ? Look.Accent : Look.Ink, filled: on);

        protected override async void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            try
            {
                var preview = await _page._thumbnails.LoadAsync(_file, _cancel.Token);
                if (preview is null || _cancel.IsCancellationRequested) return;
                _strip.Show(preview);
                if (preview.Seconds <= 0) return;
                _duration.Text = TimeSpan.FromSeconds(Math.Round(preview.Seconds)).ToString(preview.Seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss");
                _badge.IsVisible = true;
            }
            catch (OperationCanceledException) { }
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            _cancel.Cancel();
            _strip.Clear();
        }
    }
}

/// <summary>Une bande de vignettes : une seule image visible, choisie par la position du pointeur.</summary>
internal sealed class StripView : Control
{
    private Preview? _preview;
    private double? _progress;

    public double? Progress
    {
        get => _progress;
        set { _progress = value; InvalidateVisual(); }
    }

    public void Show(Preview preview)
    {
        _preview = preview;
        InvalidateVisual();
    }

    public void Clear()
    {
        _preview?.Image.Dispose();
        _preview = null;
    }

    public override void Render(DrawingContext context)
    {
        if (_preview is not { } preview) return;
        var size = preview.Image.Size;
        double width = size.Width / preview.Frames;
        int index = Math.Min(preview.Frames - 1, (int)((_progress ?? 0.5) * preview.Frames));
        double height = Math.Min(size.Height, width * Bounds.Height / Math.Max(1, Bounds.Width));
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
            context.DrawImage(preview.Image, new Rect(index * width, (size.Height - height) / 2, width, height), new Rect(Bounds.Size));
        if (_progress is { } at && preview.Frames > 1)
        {
            context.FillRectangle(Look.Tint(0.35), new Rect(0, Bounds.Height - 2, Bounds.Width, 2));
            context.FillRectangle(Look.Accent, new Rect(0, Bounds.Height - 2, Bounds.Width * at, 2));
        }
    }
}
