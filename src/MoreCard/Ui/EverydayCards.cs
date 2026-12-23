using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using MoreCard.Core.Merit;
using Windows.UI.ViewManagement;

namespace MoreCard.Ui;

internal abstract class EverydayCard : WidgetFace
{
    protected readonly StackPanel Body = new() { Spacing = 6 };
    private readonly List<(Visual Visual, string Property, Action Reset)> _animated = [];

    protected EverydayCard(string path, bool expanded, string title, string glyph, double tickSeconds = 2)
        : base(path, expanded)
    {
        WidgetTimer.Interval = TimeSpan.FromSeconds(tickSeconds);
        Padding = new Thickness(expanded ? 16 : 12, expanded ? 10 : 6, expanded ? 16 : 12, expanded ? 16 : 8);
        VerticalAlignment = VerticalAlignment.Stretch;
        Body.VerticalAlignment = expanded ? VerticalAlignment.Top : VerticalAlignment.Center;
        if (expanded)
        {
            Body.Spacing = 12;
            // The host fixes the plugin detail grid's Height. Its outer ScrollViewer
            // cannot reach overflow inside that fixed child, so scroll this body only.
            Children.Add(new ScrollViewer
            {
                Content = Body,
                VerticalScrollMode = ScrollMode.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollMode = ScrollMode.Disabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
            });
        }
        else Children.Add(Body);
        AutomationProperties.SetName(this, title);
    }

    // The desktop host subtracts title, padding and resize chrome before this measure.
    // Report a dense content tier, not a new default or an artificially scaled UI.
    private double _lastLayoutWidth = -1;
    private Thickness? _normalPadding;
    private double _normalSpacing;
    protected bool Pocket { get; private set; }

    protected override Windows.Foundation.Size MeasureOverride(Windows.Foundation.Size availableSize)
    {
        // Host tiles are resizable and may be laid out before Loaded/SizeChanged. Apply the
        // width rules during measure so the very first draw is already within its slot.
        if (_normalPadding is null) { _normalPadding = Padding; _normalSpacing = Body.Spacing; }
        bool pocket = !ExpandedMode && (availableSize.Width <= 157 || availableSize.Height <= 102);
        bool densityChanged = Pocket != pocket;
        if (densityChanged)
        {
            Pocket = pocket;
            var standard = _normalPadding.Value;
            Padding = pocket ? new Thickness(Math.Min(3,standard.Left), Math.Min(1,standard.Top),
                Math.Min(3,standard.Right),Math.Min(1,standard.Bottom)) : standard;
            Body.Spacing = pocket ? Math.Min(_normalSpacing, 2) : _normalSpacing;
        }
        var width = double.IsFinite(availableSize.Width) ? Math.Max(0, availableSize.Width - Padding.Left - Padding.Right) : 480;
        if (densityChanged || Math.Abs(width - _lastLayoutWidth) > 0.5)
        {
            _lastLayoutWidth = width;
            AdaptWidth(width);
        }
        return base.MeasureOverride(availableSize);
    }

    protected virtual void AdaptWidth(double width) { }

    protected static Grid Columns(double gap = 8) => new() { ColumnSpacing = gap };
    protected static ColumnDefinition AutoColumn() => new() { Width = GridLength.Auto };
    protected static ColumnDefinition FillColumn() => new() { Width = new GridLength(1, GridUnitType.Star) };

    protected static Border Surface(UIElement child, double padding = 12, double radius = 8)
    {
        var surface = new Border { Child = child, Padding = new Thickness(padding),
            CornerRadius = new CornerRadius(Math.Min(radius, 8)), BorderThickness = new Thickness(1) };
        CardDesign.Section(surface);
        return surface;
    }

    internal void TransitionSections(bool entering)
    {
        if (!ExpandedMode) return;
        var index = 0;
        foreach (var item in Body.Children)
        {
            if (item is not Border section) continue;
            if (entering) CardDesign.Enter(section, index++);
            else CardDesign.ResetEnter(section);
        }
    }

    protected static void AllowTwoLines(TextBlock label)
    {
        label.TextWrapping = TextWrapping.Wrap;
        label.MaxLines = 2;
    }

    protected static TextBlock Label(string text, double size = 13, bool bold = false, bool secondary = false)
    {
        var label = UiKit.Text(text, size, bold);
        label.ClearValue(TextBlock.ForegroundProperty);
        CardDesign.Ink(label, secondary ? "TextFillColorSecondaryBrush" : "TextFillColorPrimaryBrush");
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        return label;
    }

    protected static Button ActionButton(string caption, string id, string? name = null)
    {
        var button = new Button { Content = caption, MinHeight = 32, CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 4, 10, 4) };
        UiKit.SetAutomationId(button, id);
        UiKit.SetAutomationName(button, name ?? caption);
        CardBrand.PressFeedback(button);
        return button;
    }

    protected void PlayMotion(FrameworkElement target, double ms, bool punch = false)
    {
        if (!IsActive || !CardDesign.Motion) return;
        var vis = ElementCompositionPreview.GetElementVisual(target);
        vis.CenterPoint = new Vector3((float)target.ActualWidth / 2, (float)target.ActualHeight / 2, 0);
        if (punch)
        {
            var scale = vis.Compositor.CreateVector3KeyFrameAnimation();
            scale.Duration = TimeSpan.FromMilliseconds(ms);
            scale.InsertKeyFrame(0, Vector3.One);
            scale.InsertKeyFrame(.26f, new Vector3(.92f, .92f, 1));
            scale.InsertKeyFrame(.62f, new Vector3(1.035f, 1.035f, 1));
            scale.InsertKeyFrame(1, Vector3.One);
            vis.StartAnimation("Scale", scale);
            Track(vis, "Scale", () => vis.Scale = Vector3.One);
        }
        else
        {
            var fade = vis.Compositor.CreateScalarKeyFrameAnimation();
            fade.Duration = TimeSpan.FromMilliseconds(ms);
            fade.InsertKeyFrame(0, .34f);
            fade.InsertKeyFrame(1, 1f);
            vis.StartAnimation("Opacity", fade);
            Track(vis, "Opacity", () => vis.Opacity = 1);
        }
    }

    private void Track(Visual vis, string property, Action reset)
    {
        if (!_animated.Exists(a => a.Visual == vis && a.Property == property))
            _animated.Add((vis, property, reset));
    }

    protected override void OnDeactivated()
    {
        foreach (var (visual, property, reset) in _animated)
        {
            visual.StopAnimation(property);
            reset();
        }
        _animated.Clear();
    }
}

internal sealed class WoodenFishCard : EverydayCard
{
    private readonly UISettings _settings = new();
    private readonly AccessibilitySettings _accessibility = new();
    private readonly WoodenFishImpact _impact = new();
    private readonly WoodenFishSound _sound = new();
    private readonly TextBlock _count = Label("0", 26, true);
    private readonly TextBlock _note = Label("敲木鱼积功德", 11, secondary: true);
    private readonly TextBlock _today = Label("0", 21, true);
    private readonly TextBlock _best = Label("0", 21, true);
    private readonly TextBlock _tier = Label("初入禅门", 12, secondary: true);
    private readonly Grid _fishHero = Columns(8);
    private readonly StackPanel _stats;
    private readonly TextBlock _goal = Label("", 12, true);
    private readonly TextBlock _details = Label("", 12, secondary: true);
    private readonly TextBlock _earned = Label("", 11, secondary: true);
    private readonly ProgressBar _progress = new() { Maximum = 100, MinWidth = 0 };
    private readonly Button _knock = ActionButton("", "MoreCardMuyuKnock", "敲电子木鱼");
    private readonly FrameworkElement _art;
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Session> Sessions = new(StringComparer.OrdinalIgnoreCase);
    private sealed class Session
    {
        public MeritState? State;
        public Task<MeritState>? Load;
        public required MeritStore Store;
    }
    private readonly Session _session;
    private bool _dirty;
    private bool _saving;
    private long _lastHit;

    public WoodenFishCard(string path, bool expanded, Action expand) : base(path, expanded, "电子木鱼", "\uE768", 2)
    {
        var store = new MeritStore(path);
        _session = Sessions.GetOrAdd(store.FilePath, _ => new Session { Store = store });
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        Tapped += OnSurfaceTapped;
        DoubleTapped += OnSurfaceDoubleTapped;
        _art = CardArtwork.Fish(expanded);
        var instrument=new Grid();
        var warmPlate=new Border{Background=UiKit.Gradient((0,UiKit.Color(0xFFC381,25)),(1,UiKit.Color(0xBB7858,8))),CornerRadius=new CornerRadius(42),Margin=new Thickness(0,6,0,2),IsHitTestVisible=false};
        instrument.Children.Add(warmPlate);instrument.Children.Add(_art);_knock.Content=instrument;
        _knock.Style = UiKit.ResourceStyle("SubtleButtonStyle") ?? _knock.Style;
        _knock.Padding = new Thickness(2);
        _knock.HorizontalAlignment = HorizontalAlignment.Center;
        _knock.HorizontalContentAlignment = HorizontalAlignment.Center;
        var stats = new StackPanel { Spacing = expanded ? 4 : 1, VerticalAlignment = VerticalAlignment.Center };
        stats.Children.Add(expanded ? CardBrand.Leading(Label("累计功德", 12, secondary:true),"wooden-fish-card",24) : Label("累计功德", 11, secondary:true));
        stats.Children.Add(_count);
        if (expanded)
        {
            _count.FontSize = 40;
            stats.Children.Add(_tier);
            _fishHero.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _fishHero.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        _fishHero.ColumnDefinitions.Add(AutoColumn());
        _fishHero.ColumnDefinitions.Add(FillColumn());
        _fishHero.Children.Add(_knock);
        Grid.SetColumn(stats, 1);
        _fishHero.Children.Add(stats);
        _stats = stats;
        Body.Children.Add(_fishHero);
        if (!expanded)
        {
            var foot = Columns(4);
            foot.ColumnDefinitions.Add(FillColumn());
            foot.ColumnDefinitions.Add(AutoColumn());
            foot.Children.Add(_note);
            var more = ActionButton("统计", "MoreCardMuyuDetails", "打开木鱼统计");
            more.Click += (_, _) => expand();
            more.Style = UiKit.ResourceStyle("SubtleButtonStyle") ?? more.Style;
            more.Padding = new Thickness(5, 0, 5, 0);
            more.MinHeight = 28;
            Grid.SetColumn(more, 1);
            foot.Children.Add(more);
            Body.Children.Add(foot);
        }
        else
        {
            _note.HorizontalAlignment = HorizontalAlignment.Center;
            Body.Children.Add(_note);
            var columns = Columns(8);
            columns.ColumnDefinitions.Add(FillColumn());
            columns.ColumnDefinitions.Add(FillColumn());
            var today = Stat("今日敲击", _today);
            var best = Stat("最佳连击", _best);
            Grid.SetColumn(best, 1);
            columns.Children.Add(today);
            columns.Children.Add(best);
            Body.Children.Add(columns);
            var progress = new StackPanel { Spacing = 6 };
            progress.Children.Add(Label("修行进度", 13, true));
            AllowTwoLines(_goal);
            AllowTwoLines(_details);
            AllowTwoLines(_earned);
            UiKit.SetAutomationId(_goal, "MoreCardMuyuRankGoal");
            UiKit.SetAutomationId(_earned, "MoreCardMuyuEarnedRank");
            progress.Children.Add(_goal);
            progress.Children.Add(_progress);
            progress.Children.Add(_details);
            progress.Children.Add(_earned);
            Body.Children.Add(Surface(progress));
            var menu = new MenuFlyout();
            menu.Items.Add(CreateSoundMenuItem(_session.State?.SoundEnabled ?? true, menu));
            ContextFlyout = menu;
        }
        _knock.IsEnabled = false;
        _knock.Click += (_, _) =>
        {
            var strike = _art.TransformToVisual(_impact).TransformPoint(new Point(_art.ActualWidth * .72, _art.ActualHeight * .34));
            Knock(strike);
        };
        _impact.Margin = new Thickness(-Padding.Left, -Padding.Top, -Padding.Right, -Padding.Bottom);
        Children.Add(_impact);
        _save.Tick += (_, _) => { _save.Stop(); _ = FlushAsync(); };
    }

    private static Border Stat(string heading, TextBlock value)
    {
        var column = new StackPanel { Spacing = 2 };
        column.Children.Add(Label(heading, 11, secondary: true));
        column.Children.Add(value);
        return Surface(column, 10, 10);
    }

    protected override void AdaptWidth(double width)
    {
        if(!ExpandedMode)
        {
            // Free up one text line at the very smallest high-spacing desktop tile.
            _stats.Children[0].Visibility=Pocket && width<126?Visibility.Collapsed:Visibility.Visible;
            _count.FontSize=Pocket?22:26;
        }
        var stacked = ExpandedMode && width < 242;
        _art.Width = ExpandedMode ? Math.Clamp(width * (stacked ? .65 : .36), 64, 192) : Math.Clamp(width * .43, 34, 118);
        _art.Height = _art.Width * .66;
        _fishHero.RowSpacing = stacked ? 4 : 0;
        _fishHero.ColumnSpacing = ExpandedMode ? 14 : 6;
        Grid.SetColumnSpan(_knock, stacked ? 2 : 1);
        Grid.SetColumn(_stats, stacked ? 0 : 1);
        Grid.SetColumnSpan(_stats, stacked ? 2 : 1);
        Grid.SetRow(_stats, stacked ? 1 : 0);
        _stats.HorizontalAlignment = stacked ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
    }

    private bool IsSurfaceTap(object source)
    {
        // The art button owns pointer and keyboard clicks. The separate statistics
        // button is the only action that explicitly opens the host's detail island.
        for (var node = source as DependencyObject; node is not null && node != this; node = VisualTreeHelper.GetParent(node))
            if (node is Button) return false;
        return true;
    }

    private void OnSurfaceTapped(object sender, TappedRoutedEventArgs args)
    {
        if (!IsSurfaceTap(args.OriginalSource)) return;
        args.Handled = true;
        Knock(args.GetPosition(_impact));
    }

    private void OnSurfaceDoubleTapped(object sender, DoubleTappedRoutedEventArgs args)
    {
        // WinUI emits Tap for the first click and DoubleTap instead of Tap for the second.
        if (!IsSurfaceTap(args.OriginalSource)) return;
        args.Handled = true;
        Knock(args.GetPosition(_impact));
    }

    private void Knock(Point strike)
    {
        if (_session.State is not { } state || !IsActive || IsDisposed) return;
        var now = DateTimeOffset.Now;
        var result = MeritEngine.Knock(state, now.ToUniversalTime(), now);
        _session.State = result.State;
        _lastHit = Environment.TickCount64;
        Render();
        var title = MeritEngine.GetTitle(result.State.TotalKnocks);
        var unlocked = !string.Equals(title, MeritEngine.GetTitle(state.TotalKnocks), StringComparison.Ordinal);
        _note.Text = unlocked && !ExpandedMode
            ? $"解锁 · {title}"
            : result.Combo > 1 ? (ExpandedMode ? $"功德 +1 · {result.Combo} 连击" : $"+1 · {CompactCount(result.Combo)}连击") : "功德 +1";
        _dirty = true;
        _save.Stop();
        _save.Start();
        if (unlocked && IsLoaded)
        {
            var anchor = ExpandedMode ? _goal : _note;
            FrameworkElementAutomationPeer.CreatePeerForElement(anchor)?.RaiseNotificationEvent(
                AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.MostRecent,
                $"已解锁修行称号：{title}", "MoreCard.MuyuRankUnlock");
        }
        if (result.State.SoundEnabled) _sound.Play();
        if (_settings.AnimationsEnabled)
        {
            if (!_accessibility.HighContrast) _impact.Strike(strike, result.Combo);
            CardArtwork.Strike(_art);
            PlayMotion(_count, 195, punch: true);
            PlayMotion(_note, 320);
        }
    }

    private async Task<MeritState> EnsureStateAsync()
    {
        if (_session.State is { } current) return current;
        var loaded = await (_session.Load ??= _session.Store.LoadAsync(DateTimeOffset.Now));
        return _session.State ??= loaded; // A second face may have already updated it while we awaited.
    }

    public override async Task PopulateMenuAsync(object menu)
    {
        if (menu is not MenuFlyout flyout || IsDisposed) return;
        var current = await EnsureStateAsync();
        if (IsDisposed) return;
        flyout.Items.Add(CreateSoundMenuItem(current.SoundEnabled, flyout));
    }

    private ToggleMenuFlyoutItem CreateSoundMenuItem(bool enabled, MenuFlyout menu)
    {
        var sound = new ToggleMenuFlyoutItem { Text = "敲击音效", IsChecked = enabled };
        UiKit.SetAutomationId(sound, "MoreCardMuyuKnockSound");
        var syncing = false;
        menu.Opening += (_, _) =>
        {
            syncing = true;
            try { sound.IsChecked = _session.State?.SoundEnabled ?? true; }
            finally { syncing = false; }
        };
        sound.RegisterPropertyChangedCallback(ToggleMenuFlyoutItem.IsCheckedProperty, async (_, _) =>
        {
            if (syncing || IsDisposed) return;
            var enabledByUser = sound.IsChecked;
            var state = await EnsureStateAsync();
            if (IsDisposed || state.SoundEnabled == enabledByUser) return;
            _session.State = state with { SoundEnabled = enabledByUser };
            if (!enabledByUser) _sound.Stop();
            else if (IsActive) _ = _sound.PrepareAsync();
            _dirty = true;
            _ = FlushAsync();
        });
        return sound;
    }

    protected override async Task RefreshDataAsync(bool firstLoad)
    {
        var state = await EnsureStateAsync();
        if (!IsActive || IsDisposed) return;
        _knock.IsEnabled = true;
        if (firstLoad && state.SoundEnabled) _ = _sound.PrepareAsync();
        if (Environment.TickCount64 - _lastHit > 1500) Render();
    }

    private void Render()
    {
        if (_session.State is not { } state) return;
        var display = MeritEngine.Normalize(state, DateTimeOffset.Now);
        var tier = MeritEngine.GetTitleProgress(display.TotalKnocks);
        var fullCount = display.TotalKnocks.ToString("N0");
        _count.Text = ExpandedMode ? fullCount : CompactCount(display.TotalKnocks);
        if (!ExpandedMode) UiKit.SetAutomationName(_count, $"累计功德 {fullCount}");
        _tier.Text = tier.Current;
        _today.Text = display.TodayKnocks.ToString("N0");
        _best.Text = display.BestCombo.ToString("N0");
        if (Environment.TickCount64 - _lastHit > 1500) _note.Text = ExpandedMode ? "敲一下，功德 +1" : $"今日 {CompactCount(display.TodayKnocks)}";
        if (!ExpandedMode) return;
        var atMax = tier.Remaining == 0;
        _goal.Text = atMax ? $"最高称号 · {tier.Current}" : $"{tier.Current}  →  {tier.Next}";
        _details.Text = atMax ? "已解锁全部修行称号" : $"再敲 {tier.Remaining:N0} 次即可解锁";
        _earned.Visibility = atMax ? Visibility.Collapsed : Visibility.Visible;
        _earned.Text = atMax ? "" : tier.Current == MeritEngine.GetTitle(0) ? "累计敲击达到目标，称号自动解锁" : $"已解锁 · {tier.Current}";
        UiKit.SetAutomationName(_progress, atMax ? "修行进度：所有称号已解锁"
            : $"修行进度：当前{tier.Current}，下一称号{tier.Next}");
        _progress.Value = tier.Progress * 100;
    }

    private static string CompactCount(long value) => value switch
    {
        >= 100_000_000 => $"{value / 100_000_000d:0.#}亿",
        >= 10_000 => $"{value / 10_000d:0.#}万",
        _ => value.ToString("N0")
    };

    private async Task FlushAsync()
    {
        if (_saving) return;
        _saving = true;
        try
        {
            while (_dirty && _session.State is { } state)
            {
                _dirty = false;
                try { await _session.Store.SaveAsync(state); }
                catch
                {
                    _dirty = true;
                    if (IsActive) _note.Text = "计数已更新，暂未保存";
                    break;
                }
            }
        }
        finally { _saving = false; }
    }

    protected override void OnDeactivated()
    {
        base.OnDeactivated();
        _impact.Reset();
        _sound.Stop();
        _save.Stop();
        _ = FlushAsync();
    }

    protected override void DisposeCore() => _sound.Dispose();
}
