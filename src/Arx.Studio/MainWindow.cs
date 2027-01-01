using Arx.Core.Editing;
using Arx.Core.Library;
using Arx.Core.Util;
using Avalonia;
using Avalonia.Platform.Storage;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Arx.Studio;

/// <summary>Fenêtre unique : une page à la fois, un message en bas, une fiche par-dessus si besoin.</summary>
internal sealed class MainWindow : Window
{
    private readonly Studio _studio;
    private readonly ContentControl _page = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly StackPanel _tabs = Look.Row(4);
    private readonly Border _toast;
    private readonly TextBlock _toastText = Look.Text("", 13);
    private readonly OrbitMark _toastMark = new() { Width = 20, Height = 20 };
    private readonly Panel _sheet = new() { IsVisible = false, Background = new SolidColorBrush(Colors.Black, 0.72) };
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(3.5) };
    private readonly DispatcherTimer _spin = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private Action? _onDismiss;

    public MainWindow(Studio studio)
    {
        _studio = studio;
        Title = "ARX REWIND";
        Width = 1240;
        Height = 800;
        MinWidth = 860;
        MinHeight = 560;
        Background = Look.Void;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = 44;
        // Le nom est déjà dessiné avec l'orbite, et le plein écran ne sert pas ici.
        WindowDrawnDecorations.SetTitleBarDecorations(this, TitleBarDecorations.MinimizeButton | TitleBarDecorations.MaximizeButton | TitleBarDecorations.CloseButton);
        using (var icon = AssetLoader.Open(new Uri("avares://ArxRewind.App/Assets/arx-rewind.ico"))) Icon = new WindowIcon(icon);

        var brand = Look.Row(9, new OrbitMark { Width = 24, Height = 24 }, new TextBlock { Text = "ARX REWIND", FontSize = 12, FontWeight = FontWeight.SemiBold, LetterSpacing = 2.4, Foreground = Look.Ink, VerticalAlignment = VerticalAlignment.Center });
        brand.IsHitTestVisible = false;
        var bar = new Panel { Height = 44, Background = Look.Void };
        bar.Children.Add(new Border { Child = brand, Padding = new Thickness(20, 0), HorizontalAlignment = HorizontalAlignment.Left });
        _tabs.HorizontalAlignment = HorizontalAlignment.Center;
        _tabs.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(_tabs);
        bar.PointerPressed += (_, e) => { if (e.GetCurrentPoint(bar).Properties.IsLeftButtonPressed) BeginMoveDrag(e); };

        _toast = new Border
        {
            Child = Look.Row(10, _toastMark, _toastText), Background = new SolidColorBrush(Color.Parse("#161513")), BorderBrush = Look.Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(20), Padding = new Thickness(14, 8, 18, 8), Margin = new Thickness(0, 0, 0, 24), Opacity = 0, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, MaxWidth = 760,
            Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = Look.Ms(180) }],
        };
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); _toast.Opacity = 0; };
        _spin.Tick += (_, _) => _toastMark.Angle -= 5;

        var layout = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        layout.Children.Add(bar);
        layout.Children.Add(_page);
        Content = new Panel { Children = { layout, _sheet, _toast } };
        KeyDown += OnKeyDown;
        Opened += (_, _) => FitScreen();
        Activated += (_, _) => _studio.Settings.Reload();
        Closed += (_, _) =>
        {
            (_page.Content as IDisposable)?.Dispose();
            _studio.Speech.Dispose();
        };
        // Qui a déjà des clips connaît l'application : l'accueil ne s'impose qu'aux nouveaux.
        if (_studio.Current.Welcomed || ClipFile.Scan(_studio.ClipsFolder).Count > 0) ShowLibrary();
        else ShowWelcome();
    }

    /// <summary>Petit écran ou zoom élevé : la fenêtre tient toujours en entier.</summary>
    private void FitScreen()
    {
        if (Screens.ScreenFromWindow(this) is not { } screen) return;
        double width = screen.WorkingArea.Width / screen.Scaling, height = screen.WorkingArea.Height / screen.Scaling;
        if (Width <= width && Height <= height) return;
        MinWidth = Math.Min(MinWidth, width);
        MinHeight = Math.Min(MinHeight, height);
        Width = Math.Min(Width, width - 24);
        Height = Math.Min(Height, height - 24);
        Position = new PixelPoint(screen.WorkingArea.X + (int)((width - Width) / 2 * screen.Scaling), screen.WorkingArea.Y + (int)((height - Height) / 2 * screen.Scaling));
    }

    public Studio Studio => _studio;
    public object? Page => _page.Content;

    private void Navigate(Control page, int tab)
    {
        if (_page.Content is IDisposable old && !ReferenceEquals(old, page)) old.Dispose();
        _tabs.Children.Clear();
        if (page is not WelcomePage)
        {
            _tabs.Children.Add(Tab(_studio.Text.Clips, tab == 0, ShowLibrary));
            _tabs.Children.Add(Tab(_studio.Text.Settings, tab == 1, ShowSettings));
        }
        _page.Content = page;
        Look.FadeIn(page, 160);
    }

    private static Button Tab(string label, bool active, Action open)
    {
        var button = Look.Button(label, open);
        button.Foreground = active ? Look.Ink : Look.Quiet;
        button.FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal;
        return button;
    }

    public void ShowLibrary()
    {
        Navigate(new LibraryPage(this), 0);
    }

    public void ShowWelcome() => Navigate(new WelcomePage(this), -1);

    public void ShowSettings() => Navigate(new SettingsPage(this), 1);

    public void ShowSettings(string section)
    {
        var page = new SettingsPage(this);
        Navigate(page, 1);
        page.GoTo(section);
    }

    /// <param name="at">Instant à montrer, en secondes dans le clip.</param>
    public async void OpenEditor(ClipFile file, double at = 0)
    {
        try
        {
            var media = await _studio.Tool.ProbeAsync(file.Path);
            Navigate(new EditorPage(this, file, media, at), -1);
        }
        catch (Exception e)
        {
            Log.Error("éditeur", $"Ouverture impossible : {file.Path}", e);
            Toast(_studio.Text.Unreadable);
        }
    }

    // Messages

    public void Toast(string text)
    {
        _spin.Stop();
        _toastMark.Angle = 225;
        _toastText.Text = text;
        _toast.Opacity = 1;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    /// <summary>Message qui reste pendant un travail : le point orange tourne à rebours.</summary>
    public void Progress(string text)
    {
        _toastTimer.Stop();
        _toastText.Text = text;
        _toast.Opacity = 1;
        _spin.Start();
    }

    public void ShowSheet(Control content, double width = 420)
    {
        _sheet.Children.Clear();
        _sheet.Children.Add(new Border
        {
            Child = content, Width = width, Padding = new Thickness(24), CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Color.Parse("#0E0E0D")),
            BorderBrush = Look.Line, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        });
        _sheet.IsVisible = true;
    }

    public void CloseSheet()
    {
        _onDismiss = null;
        _sheet.IsVisible = false;
        _sheet.Children.Clear();
    }

    public void Confirm(string question, string action, Action onYes, Action? onNo = null)
    {
        _onDismiss = onNo;
        var buttons = Look.Row(8, Look.Button(_studio.Text.Cancel, Dismiss, "raised"), Look.Button(action, () => { CloseSheet(); onYes(); }, "primary"));
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        ShowSheet(Look.Column(22, Look.Wrapped(question, 15, Look.Ink), buttons));
    }

    private void Dismiss()
    {
        var action = _onDismiss;
        CloseSheet();
        action?.Invoke();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _sheet.IsVisible)
        {
            Dismiss();
            e.Handled = true;
        }
        else if (_page.Content is EditorPage editor && !_sheet.IsVisible)
        {
            editor.HandleKey(e);
        }
        else if (_page.Content is LibraryPage library && e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control)
        {
            library.FocusSearch();
            e.Handled = true;
        }
    }

    public void OpenBestOf(ClipFile file, Arx.Core.BestOf.BestOfReader.Result result, string? music, double musicSeconds)
    {
        var page = new EditorPage(this, file, result.Plan.Shots[0].Moment.Clip.Media, title: _studio.Text.BestOf);
        Navigate(page, -1);
        page.Load(result, music, musicSeconds);
    }

    public async Task<string?> PickMusicAsync()
    {
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = _studio.Text.ChooseMusic, FileTypeFilter = [new FilePickerFileType(_studio.Text.Music) { Patterns = ["*.mp3", "*.m4a", "*.aac", "*.wav", "*.flac", "*.ogg", "*.opus"] }],
        });
        return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
    }

    // Partage

    public async Task CopyFileAsync(string path)
    {
        if (Clipboard is null || await StorageProvider.TryGetFileFromPathAsync(new Uri(path)) is not { } file) return;
        await Clipboard.SetFileAsync(file);
        await Clipboard.FlushAsync(); // reste collable après la fermeture de la fenêtre
        Toast(_studio.Text.Copied);
    }

    /// <summary>Prépare une version sous la taille visée, puis la place dans le presse-papiers.</summary>
    public async Task CopySmallAsync(EditProject project, string name, bool forFriend = false)
    {
        var text = _studio.Text;
        try
        {
            long limit = _studio.Current.ShareTargetMb * 1_000_000L;
            string target = Path.Combine(Arx.Core.Config.AppPaths.Work, name + ".mp4");
            Progress(text.Compressing(0));
            var result = await new Exporter(_studio.Tool).RunAsync(project, target, new ExportSettings { MaxBytes = limit, ForceEncode = project.Parts.Any(p => p.Media.VideoCodec != "h264"), ForFriend = forFriend, Player = forFriend ? _studio.Current.PlayerName : null }, // Discord ne lit pas toujours le reste
                new Progress<double>(p => { if (_spin.IsEnabled) Progress(text.Compressing((int)(p * 100))); }));
            Log.Info("partage", $"{result.Path} : {result.Bytes / 1e6:0.0} Mo en {result.Elapsed.TotalSeconds:0.0} s ({(result.Copied ? "recopie" : result.Encoder)})");
            await CopyFileAsync(result.Path);
        }
        catch (Exception e)
        {
            Log.Error("partage", "Compression impossible", e);
            Toast(text.Failed(e is InvalidOperationException ? e.Message : text.Unreadable));
        }
    }
}
