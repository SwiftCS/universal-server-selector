using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using UniversalServerSelector.Core;
using Microsoft.Win32;

namespace UniversalServerSelector;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    private const string AppName = "Universal Server Selector";
    private const double SidebarWide = 216;
    private const double SidebarRail = 62;
    private const int ServersPageIndex = 0;
    private const int SettingsPageIndex = 1;

    public static readonly DependencyProperty SidebarTextOpacityProperty =
        DependencyProperty.Register(nameof(SidebarTextOpacity), typeof(double), typeof(MainWindow), new PropertyMetadata(0.0));

    public static readonly DependencyProperty SidebarRailOpacityProperty =
        DependencyProperty.Register(nameof(SidebarRailOpacity), typeof(double), typeof(MainWindow), new PropertyMetadata(1.0));

    private readonly Storyboard _intro;
    private readonly AppSettings _settings = AppSettings.Load();
    private GameState _game;
    private string _statusText = "";
    private string _summaryText = "";
    private string _emptyText = "Loading servers...";
    private bool _busy;
    private int _pingRun;
    private bool _sidebarCollapsed = true; // starts as the slim icon rail
    private bool _moreOpen;
    private bool _syncingNav;
    private FrameworkElement? _currentPage;
    private UpdateChecker.UpdateInfo? _update;
    private bool _updating;
    private bool _forceClose;
    private string _updateTitle = "";
    private string _updateDetail = "";
    private string _updateButtonText = "Update now";
    private string _updateStatusText = "Not checked yet.";

    public MainWindow()
    {
        View = CollectionViewSource.GetDefaultView(Items);
        View.GroupDescriptions.Add(new PropertyGroupDescription(nameof(PopItem.RegionName)));
        View.SortDescriptions.Add(new SortDescription(nameof(PopItem.RegionOrder), ListSortDirection.Ascending));
        View.SortDescriptions.Add(new SortDescription(nameof(PopItem.PingSort), ListSortDirection.Ascending));
        View.SortDescriptions.Add(new SortDescription(nameof(PopItem.Title), ListSortDirection.Ascending));
        View.Filter = o => o is PopItem item && Matches(item);

        var version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText = version is null ? "" : $"v{version.Major}.{version.Minor}.{version.Build}";

        foreach (var info in Core.Games.All)
        {
            var state = new GameState(info, _settings.ForGame(info.Id), _settings.Save);
            state.ScopeChanged += () => { if (state == _game) OnScopeChanged(); };
            Games.Add(state);
        }
        _game = Games.FirstOrDefault(g => g.Info.Id == _settings.SelectedGame) ?? Games[0];
        _settings.Save(); // stores migrated settings

        InitializeComponent();
        DataContext = this;

        _currentPage = ServersPage;
        PageList.SelectedIndex = ServersPageIndex;
        GameList.SelectedItem = _game;

        _intro = ((Storyboard)FindResource("IntroStoryboard")).Clone();
        _intro.Completed += (_, _) => IntroLayer.Visibility = Visibility.Collapsed;

        SourceInitialized += (_, _) => UseRoundedCorners();
        // Start the intro once the first frame is on screen (not on Loaded), so a slow start can't use up its time unseen.
        ContentRendered += async (_, _) =>
        {
            PlayIntro();
            UpdateChecker.CleanUpOldVersion();
            if (CheckForUpdates) _ = CheckForUpdateAsync();
            await ShowGameAsync(_game); // loads while the intro plays
            if (Environment.GetCommandLineArgs().Contains("--updated"))
            {
                _game.BaseStatus = $"Updated to {VersionText}.";
                RefreshSummary();
            }
        };
        PreviewKeyDown += OnPreviewKeyDown;
        Closing += OnClosing;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The region cards shown now (the current game's).</summary>
    public ObservableCollection<PopItem> Items { get; } = new();
    public ObservableCollection<RegionFilter> Regions { get; } = new();
    public ObservableCollection<GameState> Games { get; } = new();
    public ICollectionView View { get; }
    public string VersionText { get; }

    public GameState CurrentGame => _game;

    /// <summary>Opacity of sidebar labels; animated to 0 when the sidebar collapses.</summary>
    public double SidebarTextOpacity
    {
        get => (double)GetValue(SidebarTextOpacityProperty);
        set => SetValue(SidebarTextOpacityProperty, value);
    }

    /// <summary>Opacity of things only shown on the collapsed icon rail.</summary>
    public double SidebarRailOpacity
    {
        get => (double)GetValue(SidebarRailOpacityProperty);
        set => SetValue(SidebarRailOpacityProperty, value);
    }

    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public string SummaryText { get => _summaryText; private set => Set(ref _summaryText, value); }
    public string EmptyText { get => _emptyText; private set => Set(ref _emptyText, value); }
    public bool IsIdle => !_busy;
    public bool CanApply => !_busy && Items.Count > 0 && (_game.PendingCount > 0 || _game.ScopeNeedsApply);
    public string ScopeText => _game.ScopeText;
    public string PageHint => _game.Info.Source == RegionSource.Overwatch
        ? "Switch off the regions you don't want, click Apply, then restart Overwatch. In a match, Ctrl+Shift+N shows your server code (e.g. AMS1)."
        : $"Switch off the regions you don't want to play in, click Apply, then restart {_game.Name}.";

    /// <summary>Changes not applied yet, across every game.</summary>
    private int PendingCountAllGames => Games.Sum(g => g.PendingCount);

    // ---------- Games ----------

    private async void GameList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GameList.SelectedItem is not GameState game || game == _game) return;
        if (_busy)
        {
            GameList.SelectedItem = _game; // finish the current load or apply first
            return;
        }
        _settings.SelectedGame = game.Info.Id;
        _settings.Save();
        await ShowGameAsync(game);
    }

    /// <summary>Shows a game's cards, loading its server list the first time.</summary>
    private async Task ShowGameAsync(GameState game)
    {
        _game = game;
        OnPropertyChanged(nameof(CurrentGame));
        OnPropertyChanged(nameof(PageHint));
        OnPropertyChanged(nameof(ScopeText));

        foreach (var old in Items) old.PropertyChanged -= Item_PropertyChanged;
        Items.Clear();

        if (!game.Loaded)
        {
            await ReloadAsync();
            return;
        }

        foreach (var item in game.Items)
        {
            item.PropertyChanged += Item_PropertyChanged;
            Items.Add(item);
        }
        BuildRegionFilters();
        View.Refresh();
        RefreshSummary();
        if (!game.Pinged) await RefreshPingsAsync();
    }

    private void OnScopeChanged()
    {
        OnPropertyChanged(nameof(ScopeText));
        RefreshSummary();
    }

    private void DetectExe_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not GameState game) return;
        game.SetExePath(null);
        if (!game.ExeFound)
            ShowWarning($"Couldn't find {game.Name} in your Steam libraries. Use Browse to pick {game.Info.ExeName} (it's in {game.Info.ExeFolderHint}).");
    }

    private void BrowseExe_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not GameState game) return;
        var dialog = new OpenFileDialog
        {
            Title = $"Find {game.Info.ExeName}",
            Filter = $"{game.Name} ({game.Info.ExeName})|{game.Info.ExeName}",
            FileName = game.Info.ExeName,
        };
        if (game.ExePath is not null)
            dialog.InitialDirectory = System.IO.Path.GetDirectoryName(game.ExePath);

        if (dialog.ShowDialog(this) != true) return;
        if (!GameLocator.IsValidExe(dialog.FileName, game.Info))
        {
            ShowWarning($"That isn't {game.Info.ExeName}. It's in your {game.Name} folder under {game.Info.ExeFolderHint}.");
            return;
        }
        game.SetExePath(dialog.FileName);
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e) => PageList.SelectedIndex = SettingsPageIndex;

    // ---------- Updates ----------

    public bool CheckForUpdates
    {
        get => _settings.CheckForUpdates;
        set
        {
            if (_settings.CheckForUpdates == value) return;
            _settings.CheckForUpdates = value;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    public string UpdateTitle { get => _updateTitle; private set => Set(ref _updateTitle, value); }
    public string UpdateDetail { get => _updateDetail; private set => Set(ref _updateDetail, value); }
    public string UpdateButtonText { get => _updateButtonText; private set => Set(ref _updateButtonText, value); }
    public string UpdateStatusText { get => _updateStatusText; private set => Set(ref _updateStatusText, value); }
    public bool UpdateIdle => !_updating;

    private bool CanInstallUpdate => UpdateChecker.CanSelfUpdate && _update?.AssetUrl is not null;

    private async Task CheckForUpdateAsync()
    {
        UpdateStatusText = "Checking...";
        try
        {
            _update = await Task.Run(() => UpdateChecker.CheckAsync());
        }
        catch (Exception ex)
        {
            UpdateStatusText = $"Couldn't check for updates ({ex.Message}).";
            return;
        }

        if (_update is null)
        {
            UpdateStatusText = $"You're on the latest version ({VersionText}).";
            ShowUpdateBar(false);
            return;
        }

        UpdateStatusText = $"Version {_update.Version} is available.";
        ResetUpdateBarText();
        ShowUpdateBar(true);
    }

    private void ResetUpdateBarText()
    {
        if (_update is null) return;
        UpdateTitle = $"Version {_update.Version} is available";
        UpdateDetail = CanInstallUpdate
            ? $"You have {VersionText}. Update now to download it and restart."
            : $"You have {VersionText}. Download it from the release page.";
        UpdateButtonText = CanInstallUpdate ? "Update now" : "Download";
    }

    private void ShowUpdateBar(bool show)
    {
        UpdateBarContent.Measure(new Size(ActualWidth > 0 ? ActualWidth : Width, double.PositiveInfinity));
        var target = show ? UpdateBarContent.DesiredSize.Height : 0;
        UpdateBar.BeginAnimation(HeightProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(300))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
        });
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e) => await CheckForUpdateAsync();

    private void UpdateNotes_Click(object sender, RoutedEventArgs e) =>
        UpdateChecker.OpenInBrowser(_update?.PageUrl ?? UpdateChecker.ReleasesPage);

    private void UpdateDismiss_Click(object sender, RoutedEventArgs e) => ShowUpdateBar(false);

    private async void UpdateNow_Click(object sender, RoutedEventArgs e)
    {
        if (_update is null || _updating) return;
        if (!CanInstallUpdate)
        {
            UpdateChecker.OpenInBrowser(_update.PageUrl);
            return;
        }

        var pending = PendingCountAllGames;
        if (pending > 0 && MessageBox.Show(this,
                $"You have {pending} change{(pending == 1 ? "" : "s")} that you haven't applied. They'll be lost when the app restarts. Update anyway?",
                AppName, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        _updating = true;
        OnPropertyChanged(nameof(UpdateIdle));
        UpdateTitle = $"Downloading version {_update.Version}...";
        try
        {
            var progress = new Progress<double>(p => UpdateDetail = $"{p:P0} downloaded");
            var newExe = await UpdateChecker.DownloadAsync(_update, progress);
            UpdateTitle = "Installing...";
            UpdateDetail = "The app will restart in a moment.";
            UpdateChecker.InstallAndRestart(newExe);
            _forceClose = true;
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            _updating = false;
            OnPropertyChanged(nameof(UpdateIdle));
            ResetUpdateBarText();
            ShowError($"Couldn't install the update.\n\n{ex.Message}\n\nYou can download it from the release page instead.");
        }
    }

    // ---------- Intro ----------

    private void PlayIntro()
    {
        // Respect Windows' "Animation effects" setting.
        if (!SystemParameters.ClientAreaAnimation)
        {
            IntroLayer.Visibility = Visibility.Collapsed;
            MainContent.Opacity = 1;
            return;
        }

        IntroLayer.Visibility = Visibility.Visible;
        _intro.Begin(this, isControllable: true);
    }

    private void SkipIntro()
    {
        if (IntroLayer.Visibility == Visibility.Visible)
            _intro.SkipToFill(this);
    }

    private void IntroLayer_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        SkipIntro();
        e.Handled = true;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (IntroLayer.Visibility == Visibility.Visible && e.Key is Key.Escape or Key.Enter or Key.Space)
        {
            SkipIntro();
            e.Handled = true;
        }
        else if (e.Key == Key.B && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SetSidebarCollapsed(!_sidebarCollapsed);
            e.Handled = true;
        }
    }

    private void ReplayIntro_Click(object sender, RoutedEventArgs e) => PlayIntro();

    // ---------- Sidebar and pages ----------

    private void SidebarToggle_Click(object sender, RoutedEventArgs e) => SetSidebarCollapsed(!_sidebarCollapsed);

    private void SetSidebarCollapsed(bool collapsed)
    {
        _sidebarCollapsed = collapsed;
        SidebarToggle.ToolTip = collapsed ? "Expand sidebar (Ctrl+B)" : "Collapse sidebar (Ctrl+B)";

        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var duration = TimeSpan.FromMilliseconds(280);
        Sidebar.BeginAnimation(WidthProperty,
            new DoubleAnimation(collapsed ? SidebarRail : SidebarWide, duration) { EasingFunction = ease });
        if (ToggleChevron.RenderTransform is RotateTransform spin)
            spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(collapsed ? 180 : 0, duration) { EasingFunction = ease });

        // Labels fade out quickly when collapsing, and fade in once there's room when expanding.
        BeginAnimation(SidebarTextOpacityProperty, new DoubleAnimation(collapsed ? 0 : 1,
            TimeSpan.FromMilliseconds(collapsed ? 120 : 200))
        { BeginTime = TimeSpan.FromMilliseconds(collapsed ? 0 : 110) });
        BeginAnimation(SidebarRailOpacityProperty, new DoubleAnimation(collapsed ? 1 : 0, TimeSpan.FromMilliseconds(200))
        { BeginTime = TimeSpan.FromMilliseconds(collapsed ? 110 : 0) });
    }

    private void SearchBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_sidebarCollapsed) SetSidebarCollapsed(false);
    }

    private void PageList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingNav || PageList.SelectedIndex < 0) return;

        _syncingNav = true;
        if (PageList.SelectedIndex == ServersPageIndex)
        {
            ShowPage(ServersPage);
            if (RegionList.SelectedIndex < 0 && Regions.Count > 0) RegionList.SelectedIndex = 0;
        }
        else
        {
            ShowPage(PageList.SelectedIndex == SettingsPageIndex ? SettingsPage : CreditsPage);
            RegionList.SelectedIndex = -1;
        }
        _syncingNav = false;
        View.Refresh();
        RefreshSummary();
    }

    private void ShowPage(FrameworkElement page)
    {
        if (_currentPage == page) return;
        if (_currentPage is not null) _currentPage.Visibility = Visibility.Collapsed;
        _currentPage = page;
        page.Visibility = Visibility.Visible;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
        if (page.RenderTransform is TranslateTransform shift)
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
    }

    // ---------- More presets ----------

    private void MoreButton_Click(object sender, RoutedEventArgs e) => SetMoreOpen(!_moreOpen);

    private void SetMoreOpen(bool open)
    {
        _moreOpen = open;
        MoreButton.ToolTip = open ? "Hide region presets" : "Show region presets";

        MoreChips.Measure(new Size(MorePanel.ActualWidth > 0 ? MorePanel.ActualWidth : ServersPage.ActualWidth, double.PositiveInfinity));
        var target = open ? MoreChips.DesiredSize.Height : 0;
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var duration = TimeSpan.FromMilliseconds(280);

        // Animate from the current height; once open, switch to automatic height so the panel
        // grows or shrinks when the sidebar slides and the chips re-wrap.
        var grow = new DoubleAnimation(MorePanel.ActualHeight, target, duration) { EasingFunction = ease };
        if (open)
        {
            grow.Completed += (_, _) =>
            {
                if (!_moreOpen) return;
                MorePanel.BeginAnimation(HeightProperty, null);
                MorePanel.Height = double.NaN;
            };
        }
        else
        {
            MorePanel.Height = 0;
        }
        MorePanel.BeginAnimation(HeightProperty, grow);
        MorePanel.BeginAnimation(OpacityProperty, new DoubleAnimation(open ? 1 : 0, TimeSpan.FromMilliseconds(open ? 280 : 170)));
        if (MoreChips.RenderTransform is TranslateTransform slide)
            slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(open ? -10 : 0, open ? 0 : -10, duration) { EasingFunction = ease });
        if (MoreChevron.RenderTransform is RotateTransform spin)
            spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(open ? 90 : 0, duration) { EasingFunction = ease });
    }

    // ---------- Loading ----------

    /// <summary>(Re)loads the current game's server list and firewall rules.</summary>
    private async Task ReloadAsync()
    {
        if (_busy) return;
        var game = _game;
        SetBusy(true, $"Getting the {game.ShortName} server list from {game.Info.SourceName}...");
        try
        {
            // Download and parse off the UI thread (the Overwatch lists are large), so the intro and UI stay smooth.
            var load = await Task.Run(() => game.Info.Source == RegionSource.SteamRelays
                ? SdrConfigClient.LoadAsync(game.Info.SdrAppId)
                : OverwatchRegions.LoadAsync());
            game.Blocked = await Task.Run(() => FirewallManager.GetBlocked(game.Info.Id));
            BuildItems(game, load.Pops);
            game.Loaded = true;
            game.BaseStatus = load.CachedAt is { } at
                ? $"Couldn't reach {game.Info.SourceName}, using the {game.ShortName} server list saved on {at:g}."
                : $"{game.Items.Count} {game.ShortName} regions loaded.";
        }
        catch (Exception ex)
        {
            game.BaseStatus = $"Couldn't load the {game.ShortName} server list.";
            ShowError($"Couldn't load the {game.Name} server list from {game.Info.SourceName}.\n\n{ex.Message}");
        }
        finally
        {
            SetBusy(false);
        }

        if (game == _game) await RefreshPingsAsync();
    }

    private void BuildItems(GameState game, IReadOnlyList<Pop> pops)
    {
        foreach (var old in Items) old.PropertyChanged -= Item_PropertyChanged;
        Items.Clear();
        game.Items.Clear();
        game.Pinged = false;

        foreach (var pop in pops)
        {
            var item = new PopItem(pop);
            var isBlocked = game.Blocked.TryGetValue(pop.Code, out var rule);
            item.Allowed = !isBlocked;
            item.SetFirewallState(isBlocked, isBlocked && !FirewallManager.RuleMatches(rule!, game.Info, pop));
            game.Items.Add(item);
            if (game != _game) continue;
            item.PropertyChanged += Item_PropertyChanged;
            Items.Add(item);
        }

        BuildRegionFilters();
        View.Refresh();
        RefreshSummary();
    }

    private void BuildRegionFilters()
    {
        var selected = (RegionList.SelectedItem as RegionFilter)?.Name;
        _syncingNav = true;
        Regions.Clear();
        Regions.Add(new RegionFilter("All regions", null));
        foreach (var region in Enum.GetValues<ServerRegion>())
        {
            if (Items.Any(i => i.Pop.ServerRegion == region))
                Regions.Add(new RegionFilter(RegionCatalog.DisplayName(region), region));
        }
        if (PageList.SelectedIndex == ServersPageIndex)
            RegionList.SelectedItem = Regions.FirstOrDefault(r => r.Name == selected) ?? Regions[0];
        _syncingNav = false;
    }

    private void SyncFirewallState(GameState game)
    {
        foreach (var item in game.Items)
        {
            var isBlocked = game.Blocked.TryGetValue(item.Pop.Code, out var rule);
            item.SetFirewallState(isBlocked, isBlocked && !FirewallManager.RuleMatches(rule!, game.Info, item.Pop));
        }
        RefreshSummary();
    }

    private async Task RefreshPingsAsync()
    {
        var run = ++_pingRun;
        var game = _game;
        var items = Items.ToList();
        foreach (var item in items) item.ClearPing();

        // Continuations come back on the UI thread, so cards update as replies arrive.
        // With "only affect this game" rules, this app's own pings still get through, so pings stay visible.
        await Task.WhenAll(items.Select(async item =>
        {
            var ms = await Pinger.PingAsync(item.Pop);
            item.SetPing(ms);
        }));

        game.Pinged = true;
        if (run == _pingRun && game == _game)
            View.Refresh(); // re-sort so the closest servers come first
    }

    // ---------- Filtering ----------

    private bool Matches(PopItem item)
    {
        if (RegionList?.SelectedItem is RegionFilter { Region: { } region } && item.Pop.ServerRegion != region)
            return false;

        var query = SearchBox?.Text.Trim();
        if (string.IsNullOrEmpty(query))
            return true;

        return item.Pop.Description.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || item.Pop.Code.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.Pop.Aliases.Any(a => a.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (PageList.SelectedIndex != ServersPageIndex && SearchBox.Text.Length > 0) PageList.SelectedIndex = ServersPageIndex;
        View.Refresh();
        RefreshSummary();
    }

    private void RegionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingNav) return;
        if (RegionList.SelectedIndex >= 0 && PageList.SelectedIndex != ServersPageIndex)
        {
            _syncingNav = true;
            PageList.SelectedIndex = ServersPageIndex;
            ShowPage(ServersPage);
            _syncingNav = false;
        }
        View.Refresh();
        RefreshSummary();
    }

    // ---------- Presets ----------

    private void SetAllowed(Func<PopItem, bool?> allowed)
    {
        foreach (var item in Items)
        {
            if (allowed(item) is { } value)
                item.Allowed = value;
        }
    }

    private void RegionOnly_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { CommandParameter: string name } && Enum.TryParse<ServerRegion>(name, out var region))
            SetAllowed(i => i.Pop.ServerRegion == region);
    }

    private void BlockMiddleEast_Click(object sender, RoutedEventArgs e) =>
        SetAllowed(i => i.Pop.ServerRegion == ServerRegion.MiddleEast ? false : null);

    private void AllowAll_Click(object sender, RoutedEventArgs e) => SetAllowed(_ => true);

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ReloadAsync();

    // ---------- Applying ----------

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (Items.Count == 0) return;
        var toBlock = Items.Where(i => !i.Allowed).Select(i => i.Pop).ToList();
        if (toBlock.Count == Items.Count)
        {
            ShowWarning($"You can't switch off every region, or {_game.Name} won't find any server.");
            return;
        }
        if (toBlock.Count > 0 && _game.OnlyThisGame && _game.ExePath is null)
        {
            // Without the exe the rules would block these regions for every program, other games included.
            ShowWarning($"Couldn't find {_game.Info.ExeName}, so the blocks can't be limited to {_game.Name}.\n\n" +
                        $"Pick it in Settings (Browse), or turn off \"Only affect {_game.Name}\" there to block for every program.");
            PageList.SelectedIndex = SettingsPageIndex;
            return;
        }

        var scope = _game.DesiredProgram is not null ? $" for {_game.ShortName} only" : "";
        await WriteRulesAsync(toBlock, toBlock.Count == 0
            ? $"All {_game.ShortName} regions open."
            : $"Blocked {toBlock.Count} {_game.ShortName} region{(toBlock.Count == 1 ? "" : "s")}{scope}.");
    }

    private async void UnblockAll_Click(object sender, RoutedEventArgs e)
    {
        SetAllowed(_ => true);
        await WriteRulesAsync(new List<Pop>(), $"All {_game.ShortName} regions open.");
    }

    private async Task WriteRulesAsync(List<Pop> toBlock, string doneMessage)
    {
        if (_busy) return;
        var game = _game;
        SetBusy(true, "Updating Windows Firewall...");
        var program = game.DesiredProgram;
        try
        {
            await Task.Run(() => FirewallManager.SetBlocked(game.Info, toBlock, program));
            game.BaseStatus = doneMessage + (GameLocator.IsRunning(game.Info)
                ? $" {game.Name} is running, restart it to use the new regions."
                : $" Start {game.Name} and queue.");
        }
        catch (Exception ex)
        {
            ShowError($"Couldn't update Windows Firewall.\n\n{ex.Message}");
        }

        try
        {
            game.Blocked = await Task.Run(() => FirewallManager.GetBlocked(game.Info.Id));
        }
        catch (Exception ex)
        {
            game.BaseStatus = $"Couldn't read the firewall rules back: {ex.Message}";
        }

        SyncFirewallState(game);
        SetBusy(false);
        await RefreshPingsAsync();
    }

    // ---------- Status ----------

    private void Item_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PopItem.Allowed) or nameof(PopItem.IsPending))
            RefreshSummary();
    }

    private void SetBusy(bool busy, string? message = null)
    {
        _busy = busy;
        OnPropertyChanged(nameof(IsIdle));
        Mouse.OverrideCursor = busy ? Cursors.AppStarting : null;
        if (busy && message is not null) StatusText = message;
        if (!busy) RefreshSummary();
    }

    private void RefreshSummary()
    {
        foreach (var filter in Regions)
        {
            var inRegion = Items.Where(i => filter.Region is null || i.Pop.ServerRegion == filter.Region).ToList();
            filter.CountText = $"{inRegion.Count(i => i.Allowed)}/{inRegion.Count}";
        }

        SummaryText = DescribeBlocked();

        EmptyText = _busy && Items.Count == 0 ? "Loading servers..."
            : Items.Count == 0 ? "No servers loaded. Try the reload button."
            : View.IsEmpty ? "No servers match."
            : "";

        if (!_busy)
        {
            var pending = _game.PendingCount;
            StatusText = pending > 0 ? $"{pending} change{(pending == 1 ? "" : "s")} not applied yet."
                : _game.ScopeNeedsApply ? (_game.DesiredProgram is not null
                    ? $"Click Apply to switch to {_game.ShortName} only."
                    : "Click Apply to block for all programs.")
                : _game.BaseStatus;
        }
        OnPropertyChanged(nameof(CanApply));
    }

    /// <summary>"Deadlock: Europe only" style summary of what the firewall has now for the current game.</summary>
    private string DescribeBlocked()
    {
        var blockedCount = Items.Count(i => i.BlockedNow);
        string text;
        if (blockedCount == 0)
        {
            text = "All regions open";
        }
        else
        {
            var openRegions = Items.Where(i => !i.BlockedNow).Select(i => i.Pop.ServerRegion).Distinct().ToList();
            text = openRegions.Count == 1 && Items.Where(i => i.Pop.ServerRegion == openRegions[0]).All(i => !i.BlockedNow)
                ? $"{RegionCatalog.DisplayName(openRegions[0])} only"
                : $"{blockedCount} region{(blockedCount == 1 ? "" : "s")} blocked";
        }
        return $"{_game.ShortName}: {text}";
    }

    // ---------- Window ----------

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>Asks Windows 11 for rounded corners (ignored on Windows 10).</summary>
    private void UseRoundedCorners()
    {
        const int DwmwaWindowCornerPreference = 33;
        var round = 2;
        var hwnd = new WindowInteropHelper(this).Handle;
        _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref round, sizeof(int));
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_forceClose) return;
        if (_busy || _updating)
        {
            e.Cancel = true;
            return;
        }

        var pending = PendingCountAllGames;
        if (pending == 0) return;

        var answer = MessageBox.Show(this,
            $"You have {pending} change{(pending == 1 ? "" : "s")} that you haven't applied. Close anyway?",
            AppName, MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) e.Cancel = true;
    }

    private void ShowError(string message) =>
        MessageBox.Show(this, message, AppName, MessageBoxButton.OK, MessageBoxImage.Error);

    private void ShowWarning(string message) =>
        MessageBox.Show(this, message, AppName, MessageBoxButton.OK, MessageBoxImage.Warning);

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        OnPropertyChanged(name);
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
