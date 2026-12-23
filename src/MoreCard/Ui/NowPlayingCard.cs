using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using MoreCard.Core.Media;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using TubaWinUi3.PluginSdk;
using Windows.Media.Control;
using Windows.UI.ViewManagement;

namespace MoreCard.Ui;

internal sealed class NowPlayingCard : EverydayCard, IPluginWidgetView
{
    private sealed record SourceRef(string Key, string Provider);
    private sealed class PlayerChoice
    {
        private readonly object _gate = new();
        private SourceRef? _manual;
        private SourceRef? _lastAuto;
        public event Action? Changed;
        public (SourceRef? Manual, SourceRef? LastAuto) Read()
        {
            lock (_gate) return (_manual, _lastAuto);
        }
        public void Pick(SourceRef? source)
        {
            lock (_gate) { if (_manual == source) return; _manual = source; }
            Changed?.Invoke();
        }
        public void Remember(SourceRef source)
        {
            lock (_gate) { if (_manual is null) _lastAuto = source; }
        }
    }

    private sealed class ObservedSession(string key, string provider, GlobalSystemMediaTransportControlsSession session)
    {
        public string Key { get; } = key;
        public string Provider { get; } = provider;
        public SourceRef Reference => new(Key, Provider);
        public GlobalSystemMediaTransportControlsSession Session { get; } = session;
        public GlobalSystemMediaTransportControlsSessionMediaProperties? Media { get; set; }
        public GlobalSystemMediaTransportControlsSessionPlaybackInfo? Playback { get; set; }
        public long NextRead { get; set; }
        public bool Eligible => Media is { } m && m.PlaybackType != Windows.Media.MediaPlaybackType.Video && Playback is not null;
        public bool Playing => Playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        public bool Paused => Playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused;
    }

    private static readonly ConcurrentDictionary<string, PlayerChoice> Choices = new(StringComparer.OrdinalIgnoreCase);
    private readonly PlayerChoice _choice;
    private readonly MusicEffectSettings _effectSettings;
    private readonly MusicRippleLayer _waves = new();
    private readonly Grid _heroPlane = new();
    private readonly Grid _transportPlane = new();
    private readonly MusicLevelBars _levelBars;
    private readonly string _effectsGroup = "MoreCardMusicEffects_" + Guid.NewGuid().ToString("N");
    private MusicEffectStyle _effectStyle = MusicEffectSettings.DefaultStyle;
    private bool _effectLoaded, _localEffectOverride, _usingSpectrum;
    private int _effectSaveRevision, _spectrumPid, _failedSpectrumPid;
    private ProcessSpectrum? _spectrum;
    private readonly Dictionary<string, ObservedSession> _sessions = new(StringComparer.Ordinal);
    private readonly Button _sourceButton = IconButton("\uE712", "MoreCardMusicSources", "选择播放来源");
    private readonly string _sourceGroup = "MoreCardMusicSources_" + Guid.NewGuid().ToString("N");
    private ObservedSession? _selected;

    private readonly TextBlock _title = Label("暂无播放", 15, true);
    private readonly TextBlock _artist = Label("打开播放器听首歌", 11, secondary: true);
    private readonly ProgressBar _progress = new() { Maximum = 100, MinWidth = 0 };
    private readonly StackPanel _timeline = new() { Spacing = 3, Visibility = Visibility.Collapsed };
    private readonly TextBlock _elapsed = Label("0:00", 11, secondary: true);
    private readonly TextBlock _duration = Label("0:00", 11, secondary: true);
    private readonly TextBlock _status = Label("待播放", 11, secondary: true);
    private readonly Grid _trackHero = Columns(8);
    private readonly Grid _heroViewport = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private readonly CompositeTransform _heroTransform = new();
    private Storyboard? _sourceStoryboard;
    private Grid? _sourceOutgoing;
    private uint? _dragPointer;
    private double _dragX, _dragY, _dragRaw;
    private bool _dragTracking, _dragMotion;
    private long _suppressTapUntil;
    private int _sourceVersion;
    private bool _animateAutoSelection;

    private readonly Grid _record;
    private readonly MusicSleeve _sleeve;
    private readonly TextBlock _albumName=Label("",11,secondary:true);
    private readonly TextBlock _providerCaption = Label("系统媒体",11,true,secondary:true);
    private readonly Grid _bar = new();
    private Brush? _playbackInk, _restInk;
    private bool _transportPlaying;
    private readonly Ellipse _stateDot = new() { Width=6, Height=6, VerticalAlignment=VerticalAlignment.Center };
    private readonly StackPanel _eyebrow = new() { Orientation=Orientation.Horizontal,Spacing=6 };
    private readonly Grid _coverDisc = new() { IsHitTestVisible = false };
    private readonly CompositeTransform _coverMotion = new();
    private readonly AudioPulseMotion _pulseMotion = new();
    private readonly StackPanel _trackInfo;
    private (string Source, string Title, string Artist, string Album)? _track;
    private readonly Button _previous = IconButton("\uE892", "MoreCardMusicPrevious", "上一首");
    private readonly Button _toggle = IconButton("\uE768", "MoreCardMusicToggle", "播放或暂停");
    private readonly Button _next = IconButton("\uE893", "MoreCardMusicNext", "下一首");
    private readonly FrameworkElement _album;
    private readonly VinylTurntable _turntable;
    private readonly ImageBrush _albumBrush = new() { Stretch = Stretch.UniformToFill };
    private readonly Ellipse _pulseRing = new()
    {
        Stroke = UiKit.AccentText, IsHitTestVisible = false, Opacity = 0,
        RenderTransformOrigin = new Windows.Foundation.Point(.5, .5)
    };
    private readonly Ellipse _pulseHalo = new()
    {
        Stroke = UiKit.AccentFill, Fill = UiKit.AccentFill, IsHitTestVisible = false, Opacity = 0,
        RenderTransformOrigin = new Windows.Foundation.Point(.5, .5)
    };
    private readonly ScaleTransform _pulseScale = new();
    private readonly ScaleTransform _haloScale = new();
    private readonly DispatcherTimer _visualTimer = new() { Interval = TimeSpan.FromMilliseconds(25) };
    private readonly FrameworkElement _fallback;
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private SessionPulseMeter? _meter;
    private string? _meterSource;
    private bool _acting, _refreshingMedia, _refreshPending;
    private int _epoch, _coverVersion, _refreshQueued, _mediaDirty;

    public NowPlayingCard(string path, bool expanded) : base(path, expanded, "正在播放", "\uE8D6", 1)
    {
        _choice = Choices.GetOrAdd(System.IO.Path.GetFullPath(path), static _ => new PlayerChoice());
        _effectSettings = MusicEffectSettings.ForDirectory(path);
        _levelBars = new MusicLevelBars(SessionPulseMeter.HistoryLength, expanded)
        {
            Visibility = _effectStyle == MusicEffectStyle.Bars ? Visibility.Visible : Visibility.Collapsed
        };
        UiKit.SetAutomationName(_levelBars, "当前播放器的最近音量轨迹");
        _sleeve = new MusicSleeve(expanded);
        _sleeve.PaletteChanged+=_levelBars.SetTint;
        _sleeve.PaletteChanged+=(hue,light,contrast)=>{
            if(contrast){_toggle.ClearValue(Button.BackgroundProperty);_toggle.ClearValue(Button.ForegroundProperty);
                _progress.ClearValue(ProgressBar.ForegroundProperty);_playbackInk=UiKit.AccentFill;_restInk=UiKit.SecondaryText;
                _stateDot.Fill=_transportPlaying?_playbackInk:_restInk;return;}
            byte Blend(byte a,byte b,float x)=>(byte)(a*(1-x)+b*x);
            byte k=light?(byte)33:(byte)247;
            var b=new SolidColorBrush(Windows.UI.Color.FromArgb(255,Blend(k,hue.R,.19f),Blend(k,hue.G,.19f),Blend(k,hue.B,.19f)));
            // One tonal ink for the time needle, playback lamp and buttons.
            byte ink=light?(byte)38:(byte)237;
            _playbackInk=new SolidColorBrush(Windows.UI.Color.FromArgb(255,Blend(ink,hue.R,.48f),Blend(ink,hue.G,.48f),Blend(ink,hue.B,.48f)));
            _restInk=light?UiKit.Solid(0x66676A):UiKit.Solid(0xB8B9BA);
            _stateDot.Fill=_transportPlaying?_playbackInk:_restInk; _progress.Foreground=_playbackInk;
            _toggle.Background=b;
            _toggle.Foreground=light?UiKit.Solid(0xFFFFFF):UiKit.Solid(0x241F2B);
        };
        if(expanded) SizeChanged+=(_,e)=> _sleeve.MinHeight=Math.Max(0,e.NewSize.Height-Padding.Top-Padding.Bottom);
        // The host already owns the outer card/header. Use a single illustration
        // and transport canvas; preserve real hit targets even on the smallest card.
        Padding = expanded ? new Thickness(10,5,10,9) : new Thickness(3,0,3,3);
        Body.Spacing=0;
        _record = new Grid { Width=52,Height=52, HorizontalAlignment=HorizontalAlignment.Center,
            VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false };
        _pulseRing.RenderTransform=_pulseScale; _pulseHalo.RenderTransform=_haloScale;
        _record.Children.Add(_pulseHalo); _record.Children.Add(_pulseRing);
        _coverDisc.RenderTransformOrigin=new Point(.5,.82); _coverDisc.RenderTransform=_coverMotion;
        _turntable=new VinylTurntable(_albumBrush);
        _album=_turntable.Cover; _fallback=_turntable.Plain;
        _coverDisc.Children.Add(_turntable);_record.Children.Add(_coverDisc);
        _visualTimer.Tick += (_, _) => PaintPulse();
        _trackHero.VerticalAlignment=VerticalAlignment.Center;
        _trackHero.ColumnDefinitions.Add(AutoColumn());
        _trackHero.ColumnDefinitions.Add(FillColumn());
        _trackHero.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _trackHero.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _trackHero.Children.Add(_record);
        _trackInfo = new StackPanel { Spacing=expanded?4:1, VerticalAlignment=VerticalAlignment.Center };
        _stateDot.Fill=UiKit.SecondaryText;
        _eyebrow.Children.Add(_stateDot); _eyebrow.Children.Add(_status);
        // On a wide player the brand and source live on a fixed header rail; only
        // the record jacket, title and artist belong to the moving horizontal deck.
        _title.FontSize=expanded?26:15; _artist.FontSize=expanded?14:11;
        _title.TextTrimming=_artist.TextTrimming=TextTrimming.CharacterEllipsis;
        if(expanded) AllowTwoLines(_title);
        _trackInfo.Children.Add(_title); _trackInfo.Children.Add(_artist);
        if(expanded){ _albumName.Margin=new Thickness(0,8,0,0);_albumName.Visibility=Visibility.Collapsed;_trackInfo.Children.Add(_albumName); }
        Grid.SetColumn(_trackInfo, 1);
        _trackHero.Children.Add(_trackInfo);
        _trackHero.RenderTransform = _heroTransform;
        _trackHero.RenderTransformOrigin = new Point(.5, .5);
        _heroViewport.Children.Add(_trackHero);
        var heroClip = new RectangleGeometry();
        _heroViewport.Clip = heroClip;
        _heroViewport.SizeChanged += (_, e) => heroClip.Rect = new Rect(0, 0, e.NewSize.Width, e.NewSize.Height);
        _heroViewport.PointerPressed += SourcePressed;
        _heroViewport.PointerMoved += SourceMoved;
        _heroViewport.PointerReleased += SourceReleased;
        _heroViewport.PointerCanceled += SourceCanceled;
        _heroViewport.PointerCaptureLost += SourceCanceled;
        _heroViewport.Tapped += (_, e) =>
        {
            if (_dragTracking || Environment.TickCount64 < _suppressTapUntil) e.Handled = true;
        };
        if (expanded) _heroViewport.RightTapped += (_, e) =>
        {
            var detailMenu = new MenuFlyout();
            PopulateSources(detailMenu.Items);
            AddEffectsMenu(detailMenu.Items);
            detailMenu.ShowAt(_heroViewport);
            e.Handled = true;
        };
        // Layer order: tinted paper, genuine meter across the entire lower edge,
        // soft waves, and finally the interactive content. No full-surface input overlay.
        _sleeve.Children.Add(_levelBars);
        _heroPlane.Children.Add(_waves);
        _heroPlane.Children.Add(_heroViewport);
        _heroPlane.SizeChanged+=(_,_)=>_waves.Reset();
        var layout=new Grid { Margin=expanded?new Thickness(17,13,17,14):new Thickness(8,5,8,4),
            RowSpacing=expanded?10:3 };
        for(int i=0;i<4;i++) layout.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        if(expanded)layout.RowDefinitions[1].Height=new GridLength(1,GridUnitType.Star);
        _sleeve.Children.Add(layout); Body.Children.Add(_sleeve);

        _bar.ColumnDefinitions.Add(AutoColumn()); _bar.ColumnDefinitions.Add(FillColumn());
        _bar.ColumnDefinitions.Add(AutoColumn()); _bar.ColumnSpacing=7;
        _bar.Children.Add(CardBrand.Mark("now-playing-card",18)); Grid.SetColumn(_providerCaption,1);
        _bar.Children.Add(_providerCaption);
        _sourceButton.Width=30; _sourceButton.Height=28; _sourceButton.MinHeight=0;
        ToolTipService.SetToolTip(_sourceButton,"选择音乐来源或律动效果");
        var sourceMenu = new MenuFlyout();
        sourceMenu.Opening+=(_,_)=>{ PopulateSources(sourceMenu.Items); AddEffectsMenu(sourceMenu.Items); };
        _sourceButton.Flyout=sourceMenu;
        if(expanded) { Grid.SetColumn(_sourceButton,2); _bar.Children.Add(_sourceButton); layout.Children.Add(_bar); }
        Grid.SetRow(_heroPlane,1); layout.Children.Add(_heroPlane);
        var actions=new StackPanel { Orientation=Orientation.Horizontal, Spacing=expanded?8:2,
            HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center };
        foreach(var b in new[]{_previous,_toggle,_next,_sourceButton}) { b.MinWidth=0; b.MinHeight=0; b.Padding=new Thickness(0); }
        _previous.Height=_next.Height=expanded?34:26;
        _toggle.Height=expanded?40:27;
        _toggle.CornerRadius=new CornerRadius(expanded?20:14);
        _toggle.Style=UiKit.ResourceStyle("AccentButtonStyle")??_toggle.Style;
        actions.Children.Add(_previous); actions.Children.Add(_toggle); actions.Children.Add(_next);
        _transportPlane.ColumnDefinitions.Add(expanded?FillColumn():AutoColumn());
        _transportPlane.ColumnDefinitions.Add(expanded?AutoColumn():FillColumn());
        _transportPlane.ColumnDefinitions.Add(expanded?FillColumn():AutoColumn());
        Grid.SetColumn(actions,1); _transportPlane.Children.Add(actions);
        if(expanded) { _eyebrow.VerticalAlignment=VerticalAlignment.Center; _transportPlane.Children.Add(_eyebrow); }
        else {
            var mini=_compactBrand=CardBrand.Mark("now-playing-card",15); mini.VerticalAlignment=VerticalAlignment.Center;
            _transportPlane.Children.Add(mini); Grid.SetColumn(_sourceButton,2); _transportPlane.Children.Add(_sourceButton);
        }
        Grid.SetRow(_transportPlane,3); layout.Children.Add(_transportPlane);
        var times=Columns(5); times.ColumnDefinitions.Add(FillColumn());times.ColumnDefinitions.Add(AutoColumn());
        times.Children.Add(_elapsed); Grid.SetColumn(_duration,1);times.Children.Add(_duration);
        _progress.Height=3; _timeline.Children.Add(_progress);_timeline.Children.Add(times);
        if(expanded) { Grid.SetRow(_timeline,2);layout.Children.Add(_timeline); }
        UpdateRippleSpace();
        SetControls(null);
        _previous.Click += async (_, _) => await CommandAsync(s => s.TrySkipPreviousAsync());
        _toggle.Click += async (_, _) => await CommandAsync(s =>
        {
            var playback = s.GetPlaybackInfo();
            return playback.Controls.IsPlayPauseToggleEnabled
                ? s.TryTogglePlayPauseAsync()
                : playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                    ? s.TryPauseAsync() : s.TryPlayAsync();
        });
        _next.Click += async (_, _) => await CommandAsync(s => s.TrySkipNextAsync());
    }

    private readonly FrameworkElement? _compactBrand;

    protected override void AdaptWidth(double width)
    {
        var lane=Math.Max(1,width-(ExpandedMode?34:16));
        bool tight=lane<162, stacked=ExpandedMode && lane<188;
        if(_compactBrand!=null) _compactBrand.Visibility=Pocket?Visibility.Collapsed:Visibility.Visible;
        _previous.Width=_next.Width=ExpandedMode?38:Pocket?25:tight?24:32;
        _sourceButton.Width=ExpandedMode?30:tight?23:28;
        _toggle.Width=ExpandedMode?62:tight?39:48;
        _eyebrow.Visibility=ExpandedMode&&lane>=244?Visibility.Visible:Visibility.Collapsed;
        _title.FontSize=ExpandedMode?(lane<235?20:28):(tight?14:16);
        var side=Pocket?Math.Clamp(lane*.30,32,44):ExpandedMode?Math.Clamp(lane*(stacked?.55:.44),79,224):Math.Clamp(lane*.32,39,68);
        _record.Width=_record.Height=side;
        _coverDisc.Margin=new Thickness(_effectStyle==MusicEffectStyle.Ripple?side*.09:0);
        _pulseRing.Margin=new Thickness(side*.08);_pulseHalo.Margin=new Thickness(side*.12);
        _pulseRing.StrokeThickness=Math.Clamp(side*.05,1.5,3.5);
        _pulseHalo.StrokeThickness=Math.Clamp(side*.035,1,2);
        _trackHero.ColumnSpacing=ExpandedMode?15:7;_trackHero.RowSpacing=stacked?4:0;
        _trackHero.RowDefinitions[0].Height=GridLength.Auto;
        _trackHero.RowDefinitions[1].Height=stacked?GridLength.Auto:new GridLength(0);
        Grid.SetColumnSpan(_record,stacked?2:1);
        Grid.SetColumn(_trackInfo,stacked?0:1); Grid.SetColumnSpan(_trackInfo,stacked?2:1);
        Grid.SetRow(_trackInfo,stacked?1:0);
        UpdateRippleSpace();
    }

    protected override void OnActivated()
    {
        base.OnActivated();
        _choice.Changed += OnSourceChoiceChanged;
        _effectSettings.Changed += OnEffectChanged;
        _effectLoaded = false;
        Interlocked.Exchange(ref _mediaDirty, 1);
        QueueRefresh();
    }

    protected override void OnDeactivated()
    {
        base.OnDeactivated();
        _turntable.Transport(false,false);
        _choice.Changed -= OnSourceChoiceChanged;
        _effectSettings.Changed -= OnEffectChanged;
        ++_epoch;
        ++_coverVersion;
        _refreshPending = false;
        _animateAutoSelection = false;
        AbortSourceGesture();
        ResetSourceMotion();
        StopPulse();
        SetSelection(null);
        foreach (var item in _sessions.Values) Detach(item);
        _sessions.Clear();
        if (_manager is { } manager)
        {
            manager.CurrentSessionChanged -= ManagerCurrentSessionChanged;
            manager.SessionsChanged -= ManagerSessionsChanged;
            _manager = null;
        }
    }

    private void OnSourceChoiceChanged() => QueueRefresh();
    private void ManagerCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs e) => QueueRefresh();
    private void ManagerSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs e) => QueueRefresh();
    private void SessionMediaChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs e)
    {
        Interlocked.Exchange(ref _mediaDirty, 1);
        QueueRefresh();
    }
    private void SessionPlaybackChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs e) => QueueRefresh();
    private void SessionTimelineChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs e) => QueueRefresh();

    private void Attach(ObservedSession item)
    {
        item.Session.MediaPropertiesChanged += SessionMediaChanged;
        item.Session.PlaybackInfoChanged += SessionPlaybackChanged;
    }

    private void Detach(ObservedSession item)
    {
        item.Session.MediaPropertiesChanged -= SessionMediaChanged;
        item.Session.PlaybackInfoChanged -= SessionPlaybackChanged;
    }

    private void SetSelection(ObservedSession? selected)
    {
        if (_selected == selected) return;
        if (ExpandedMode && _selected is { } old) old.Session.TimelinePropertiesChanged -= SessionTimelineChanged;
        StopPulse();
        _selected = selected;
        if (ExpandedMode && selected is not null) selected.Session.TimelinePropertiesChanged += SessionTimelineChanged;
    }

    private static string KeyFor(GlobalSystemMediaTransportControlsSession session)
    {
        // Keep simultaneous windows from the same app distinct. The projected
        // IUnknown identity stays stable while this session is retained.
        var identity = session is WinRT.IWinRTObject winrt ? winrt.NativeObject.ThisPtr : 0;
        return $"{session.SourceAppUserModelId}|{(identity == 0 ? RuntimeHelpers.GetHashCode(session) : identity):X}";
    }

    private string? Resolve(SourceRef? reference)
    {
        if (reference is null) return null;
        if (_sessions.TryGetValue(reference.Key, out var exact) && exact.Eligible) return exact.Key;
        var matches = _sessions.Values.Where(x => x.Eligible && x.Provider == reference.Provider).Take(2).ToArray();
        return matches.Length == 1 ? matches[0].Key : null;
    }

    private void RefreshObserved(GlobalSystemMediaTransportControlsSessionManager manager)
    {
        var live = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var session in manager.GetSessions())
            {
                var key = KeyFor(session);
                if (!live.Add(key)) continue;
                if (_sessions.ContainsKey(key)) continue;
                var item = new ObservedSession(key, session.SourceAppUserModelId, session);
                _sessions.Add(key, item);
                Attach(item);
            }
        }
        catch { return; } // Do not treat a transient enumeration failure as source removal.

        foreach (var (key, item) in _sessions.ToArray())
        {
            if (live.Contains(key)) continue;
            if (_selected == item) SetSelection(null);
            Detach(item);
            _sessions.Remove(key);
        }
    }

    private static async Task ReadPropertiesAsync(ObservedSession item)
    {
        try
        {
            var result = await item.Session.TryGetMediaPropertiesAsync().AsTask().WaitAsync(TimeSpan.FromMilliseconds(1400));
            item.Media = result;
        }
        catch { /* One stalled or shutting-down provider cannot block the others. */ }
        finally { item.NextRead = Environment.TickCount64 + 6000; }
    }

    private void QueueRefresh()
    {
        if (Interlocked.Exchange(ref _refreshQueued, 1) != 0) return;
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            Interlocked.Exchange(ref _refreshQueued, 0);
            if (IsActive && !IsDisposed) _ = RefreshDataAsync(false);
        })) Interlocked.Exchange(ref _refreshQueued, 0);
    }

    protected override async Task RefreshDataAsync(bool firstLoad)
    {
        if (!IsActive || IsDisposed) return;
        if (_refreshingMedia)
        {
            _refreshPending = true;
            return;
        }
        _refreshingMedia = true;
        try
        {
            do
            {
                _refreshPending = false;
                await RefreshMediaAsync();
            } while (_refreshPending && IsActive && !IsDisposed);
        }
        finally { _refreshingMedia = false; }
    }

    private async Task RefreshMediaAsync()
    {
        var epoch = _epoch;
        try
        {
            if (!_effectLoaded)
            {
                var effect = await _effectSettings.LoadAsync();
                if (!IsActive || epoch != _epoch) return;
                _effectLoaded = true;
                if (!_localEffectOverride) ApplyEffect(effect);
            }
            var manager = _manager;
            if (manager is null)
            {
                manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(4));
                if (!IsActive || epoch != _epoch) return;
                _manager = manager;
                manager.CurrentSessionChanged += ManagerCurrentSessionChanged;
                manager.SessionsChanged += ManagerSessionsChanged;
            }

            RefreshObserved(manager);
            var dirty = Interlocked.Exchange(ref _mediaDirty, 0) != 0;
            var now = Environment.TickCount64;
            var reads = new List<Task>();
            foreach (var item in _sessions.Values)
            {
                try { item.Playback = item.Session.GetPlaybackInfo(); }
                catch { item.Playback = null; }
                if (dirty || now >= item.NextRead) reads.Add(ReadPropertiesAsync(item));
            }
            if (_selected is not { Playing: true }) StopPulse();
            if (reads.Count > 0) await Task.WhenAll(reads);
            if (!IsActive || epoch != _epoch) return;

            var current = manager.GetCurrentSession();
            var windowsKey = current is null ? null : Resolve(new SourceRef(KeyFor(current), current.SourceAppUserModelId));
            var (manual, lastAuto) = _choice.Read();
            var eligible = _sessions.Values.Where(x => x.Eligible).Select(x => new MediaSourceChoice(x.Key, x.Playing, x.Paused)).ToArray();
            var key = MusicSourceSelector.Pick(eligible, Resolve(manual), Resolve(lastAuto), windowsKey);
            if (key is null)
            {
                SetSelection(null);
                Empty(ExpandedMode ? "在播放器里开始播放，曲目会显示在这里" : "等待媒体会话");
                return;
            }
            var itemToShow = _sessions[key];
            if (_dragPointer.HasValue)
            {
                if (_selected is { Eligible: true } dragged) itemToShow = dragged;
                else AbortSourceGesture();
            }
            if (manual is null) _choice.Remember(itemToShow.Reference);
            var motion = _animateAutoSelection && _selected != itemToShow
                ? MusicSourceSwipe.Direction(OrderedSources(), _selected, itemToShow) : 0;
            _animateAutoSelection = false;
            PresentSource(itemToShow, epoch, motion);
        }
        catch
        {
            if (IsActive && epoch == _epoch && _selected is null)
                Empty(ExpandedMode ? "暂时无法读取 Windows 媒体会话" : "媒体暂不可用");
        }
    }

    private void RenderSession(ObservedSession item, int epoch, bool animateMetadata = true)
    {
        _emptyDetail=null;
        var session = item.Session;
        var media = item.Media!;
        var playback = item.Playback!;
        var playing = item.Playing;
        var title = string.IsNullOrWhiteSpace(media.Title) ? "未知曲目" : media.Title;
        var artist = string.IsNullOrWhiteSpace(media.Artist) ? "未知艺人" : media.Artist;
        var track = (item.Key, title, artist, media.AlbumTitle);
        var changed = _track != track;
        _track = track;
        _status.Text = playback.PlaybackStatus switch
        {
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => "播放中",
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => "已暂停",
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Changing => "切换中",
            _ => "待播放"
        };
        _transportPlaying=playing;
        _stateDot.Fill=playing?(_playbackInk??UiKit.AccentFill):(_restInk??UiKit.SecondaryText);
        _providerCaption.Text=ProviderName(item.Provider);
        _title.Text = title;
        _artist.Text=artist;
        _albumName.Text=media.AlbumTitle is {Length:>0} name ? "专辑  /  "+name:"";
        _albumName.Visibility=ExpandedMode && _albumName.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
        ((FontIcon)_toggle.Content).Glyph = playing ? "\uE769" : "\uE768";
        UiKit.SetAutomationName(_toggle, playing ? "暂停" : "播放");
        SetControls(playback.Controls, playing);
        if (ExpandedMode)
        {
            try
            {
                var timeline = session.GetTimelineProperties();
                var total = (timeline.EndTime - timeline.StartTime).TotalSeconds;
                var elapsed = (timeline.Position - timeline.StartTime).TotalSeconds;
                if (playing && timeline.LastUpdatedTime != default)
                    elapsed += Math.Max(0, (DateTimeOffset.UtcNow - timeline.LastUpdatedTime).TotalSeconds) * (playback.PlaybackRate ?? 1);
                _timeline.Visibility = double.IsFinite(total) && total > 0 ? Visibility.Visible : Visibility.Collapsed;
                if (_timeline.Visibility == Visibility.Visible)
                {
                    elapsed = double.IsFinite(elapsed) ? Math.Clamp(elapsed, 0, total) : 0;
                    _progress.Value = elapsed / total * 100;
                    _elapsed.Text = FormatTime(elapsed);
                    _duration.Text = FormatTime(total);
                }
            }
            catch { _timeline.Visibility = Visibility.Collapsed; }
        }
        if (changed)
        {
            ToolTipService.SetToolTip(_title, title);
            ToolTipService.SetToolTip(_artist, artist);
            if (media.Thumbnail is null) ClearArt();
            if (animateMetadata)
            {
                PlayMotion(_title, 260);
                PlayMotion(_artist, 320);
            }
            var version = ++_coverVersion;
            if (media.Thumbnail is { } thumbnail)
                _ = LoadCoverAsync(thumbnail, epoch, version);
        }
    }

    Task IPluginWidgetView.PopulateMenuAsync(object menu)
    {
        if (menu is MenuFlyout hostMenu)
        {
            var submenu = new MenuFlyoutSubItem { Text = "播放来源" };
            PopulateSources(submenu.Items);
            hostMenu.Items.Add(submenu);
            AddEffectsMenu(hostMenu.Items);
        }
        return Task.CompletedTask;
    }

    private void PopulateSources(IList<MenuFlyoutItemBase> items)
    {
        items.Clear();
        var (manual, _) = _choice.Read();
        var manualKey = Resolve(manual);
        var auto = new RadioMenuFlyoutItem
        {
            Text = "自动 · 优先显示正在播放",
            GroupName = _sourceGroup,
            IsChecked = manualKey is null
        };
        auto.Click += (_, _) => { _animateAutoSelection = true; _choice.Pick(null); QueueRefresh(); };
        items.Add(auto);
        items.Add(new MenuFlyoutSeparator());
        foreach (var item in OrderedSources())
        {
            var title = item.Media!.Title;
            var status = item.Playing ? "播放中" : item.Paused ? "已暂停" : "待播放";
            var label = ProviderName(item.Provider);
            var row = new RadioMenuFlyoutItem
            {
                Text = string.IsNullOrWhiteSpace(title) ? $"{label} · {status}" : $"{label} · {ShortTitle(title.Trim())} · {status}",
                GroupName = _sourceGroup,
                IsChecked = item.Key == manualKey
            };
            UiKit.SetAutomationName(row, $"{label}，{title}，{status}");
            row.Click += (_, _) => ChooseSource(item);
            items.Add(row);
        }
        if (items.Count == 2) items.Add(new MenuFlyoutItem { Text = "暂无可选音乐来源", IsEnabled = false });
    }

    private void AddEffectsMenu(IList<MenuFlyoutItemBase> items)
    {
        var menu = new MenuFlyoutSubItem { Text = "律动效果" };
        foreach (var (style, label) in new[]
        {
            (MusicEffectStyle.Ripple, "扩散圆环"),
            (MusicEffectStyle.Bars, "底部谱条"),
            (MusicEffectStyle.Off, "关闭")
        })
        {
            var row = new RadioMenuFlyoutItem
            {
                Text = label,
                GroupName = _effectsGroup,
                IsChecked = style == _effectStyle
            };
            UiKit.SetAutomationName(row, style == MusicEffectStyle.Bars ? "底部谱条，按当前音乐律动显示" : label);
            row.Click += async (_, _) => await SelectEffectAsync(style);
            menu.Items.Add(row);
        }
        items.Add(menu);
    }

    private async Task SelectEffectAsync(MusicEffectStyle style)
    {
        if (!IsActive || IsDisposed) return;
        var revision = ++_effectSaveRevision;
        _localEffectOverride = true;
        ApplyEffect(style); // Off stops metering and movement before the save awaits I/O.
        QueueRefresh();
        try
        {
            await _effectSettings.SetAsync(style);
            if (revision == _effectSaveRevision) _localEffectOverride = false;
        }
        catch
        {
            if (!IsActive || IsDisposed || revision != _effectSaveRevision) return;
            // Do not silently restart effects if an OFF preference cannot be saved.
            ToolTipService.SetToolTip(_sourceButton, "本次选择已应用，但暂时无法保存");
        }
    }

    private void OnEffectChanged()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsActive || IsDisposed || _localEffectOverride) return;
            ApplyEffect(_effectSettings.Current);
            QueueRefresh();
        });
    }

    private void ApplyEffect(MusicEffectStyle style)
    {
        if (_effectStyle == style) return;
        StopPulse();
        _effectStyle = style;
        _turntable.Transport(_selected?.Playing==true && IsActive,style!=MusicEffectStyle.Off);
        _levelBars.Visibility = style == MusicEffectStyle.Bars ? Visibility.Visible : Visibility.Collapsed;
        UpdateRippleSpace();
    }

    private void UpdateRippleSpace()
    {
        var ripple=_effectStyle==MusicEffectStyle.Ripple;
        _heroViewport.Margin=ripple?new Thickness(ExpandedMode?15:7,ExpandedMode?12:5,0,ExpandedMode?12:5):new Thickness(0);
        _coverDisc.Margin=new Thickness(ripple?_record.Width*.09:0);
        _trackHero.MinHeight=0;
    }

    private void PaintWaves(float pulse)
    {
        if (_waves.ActualWidth <= 0 || _waves.ActualHeight <= 0 || _record.ActualWidth <= 0 ||
            _dragTracking || _sourceStoryboard is not null)
        {
            _waves.Reset();
            return;
        }
        try
        {
            var center = _record.TransformToVisual(_waves)
                .TransformPoint(new Point(_record.ActualWidth / 2, _record.ActualHeight / 2));
            var text = _trackInfo.TransformToVisual(_waves).TransformPoint(new Point(0, 0));
            var stacked = Grid.GetRow(_trackInfo) > 0;
            var width = stacked ? _waves.ActualWidth : Math.Clamp(text.X - 1, 0, _waves.ActualWidth);
            var height = stacked ? Math.Clamp(text.Y - 1, 0, _waves.ActualHeight) : _waves.ActualHeight;
            _waves.Paint(pulse, Environment.TickCount64, center, _record.ActualWidth, new Rect(0, 0, width, height));
        }
        catch (ArgumentException) { /* The host might be replacing this visual tree. */ }
        catch (InvalidOperationException) { /* The host just detached the visual tree. */ }
    }

    private ObservedSession[] OrderedSources() =>
        _sessions.Values.Where(x => x.Eligible).OrderBy(x => x.Provider, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Key, StringComparer.Ordinal).ToArray();

    private void ChooseSource(ObservedSession item, int? direction = null, double dragOffset = 0)
    {
        if (!IsActive || IsDisposed || !item.Eligible || !_sessions.TryGetValue(item.Key, out var live) || live != item) return;
        var step = direction ?? MusicSourceSwipe.Direction(OrderedSources(), _selected, item);
        _choice.Pick(item.Reference);
        PresentSource(item, _epoch, step, dragOffset);
    }

    private void PresentSource(ObservedSession item, int epoch, int direction = 0, double dragOffset = 0)
    {
        Grid? outgoing = null;
        if (direction != 0 && _selected is not null && _selected != item && _heroViewport.ActualWidth > 0 &&
            IsActive && CardDesign.Motion)
            outgoing = SnapshotHero();
        if (_selected != item) ResetSourceMotion();
        SetSelection(item);
        // A per-app meter cannot distinguish two playing browser tabs from one
        // another; keep the ring still instead of attributing the wrong track.
        var onlyPlayingInApp = _sessions.Values.Count(x => x.Playing && x.Provider == item.Provider) == 1;
        SetPulseSource(item.Playing && onlyPlayingInApp ? item.Provider : null);
        RenderSession(item, epoch, outgoing is null);
        if (outgoing is not null) RunSourceTransfer(outgoing, direction, dragOffset);
    }

    private void SourcePressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(_heroViewport);
        if (!IsActive || IsDisposed || _sourceStoryboard is not null || _dragPointer.HasValue || _selected is null ||
            _sessions.Values.Count(x => x.Eligible) < 2 || (!point.IsInContact && !point.Properties.IsLeftButtonPressed) ||
            (e.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse && !point.Properties.IsLeftButtonPressed))
            return;
        _dragPointer = e.Pointer.PointerId;
        _dragMotion = CardDesign.Motion;
        _dragX = point.Position.X;
        _dragY = point.Position.Y;
        _dragRaw = 0;
        _dragTracking = false;
    }

    private void SourceMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_dragPointer != e.Pointer.PointerId) return;
        var point = e.GetCurrentPoint(_heroViewport);
        var dx = point.Position.X - _dragX;
        var dy = point.Position.Y - _dragY;
        if (!_dragTracking)
        {
            // An initial vertical gesture belongs to the detail view's scroller.
            if (Math.Abs(dy) > 6 && Math.Abs(dy) >= Math.Abs(dx)) { _dragPointer = null; return; }
            if (Math.Abs(dx) <= 4 || Math.Abs(dx) <= Math.Abs(dy)) return;
            _dragTracking = _heroViewport.CapturePointer(e.Pointer);
            if (!_dragTracking) { _dragPointer = null; return; }
        }
        _dragRaw = dx;
        if (_dragMotion) _heroTransform.TranslateX = MusicSourceSwipe.Resist(dx, _heroViewport.ActualWidth);
        e.Handled = true;
    }

    private void SourceReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_dragPointer != e.Pointer.PointerId) return;
        _dragPointer = null;
        if (!_dragTracking) return;
        _dragTracking = false;
        e.Handled = true;
        _suppressTapUntil = Environment.TickCount64 + 300;
        var raw = _dragRaw;
        var offset = _heroTransform.TranslateX;
        _dragRaw = 0;
        _heroViewport.ReleasePointerCapture(e.Pointer);
        if (CommitSwipe(raw, offset)) return;
        SnapBackSource();
        QueueRefresh();
    }

    private bool CommitSwipe(double raw, double visualOffset)
    {
        if (Math.Abs(raw) < MusicSourceSwipe.Threshold(_heroViewport.ActualWidth)) return false;
        var direction = raw < 0 ? 1 : -1;
        var next = MusicSourceSwipe.Step(OrderedSources(), _selected, direction);
        if (next is null) return false;
        ChooseSource(next, direction, visualOffset);
        return true;
    }

    private void SourceCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (_dragPointer != e.Pointer.PointerId) return;
        _dragPointer = null;
        if (!_dragTracking) return;
        _dragTracking = false;
        _dragRaw = 0;
        _suppressTapUntil = Environment.TickCount64 + 300;
        SnapBackSource();
        QueueRefresh();
    }

    private Grid SnapshotHero()
    {
        var root = Columns(_trackHero.ColumnSpacing);
        root.RowSpacing = _trackHero.RowSpacing;
        root.Width = _heroViewport.ActualWidth;
        root.Height = _trackHero.ActualHeight;
        root.HorizontalAlignment = HorizontalAlignment.Left;
        root.VerticalAlignment = VerticalAlignment.Center;
        root.IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(root, AccessibilityView.Raw);
        root.RenderTransform = new CompositeTransform();
        root.RenderTransformOrigin = new Point(.5, .5);
        root.ColumnDefinitions.Add(AutoColumn());
        root.ColumnDefinitions.Add(FillColumn());
        root.RowDefinitions.Add(new RowDefinition { Height = _trackHero.RowDefinitions[0].Height });
        root.RowDefinitions.Add(new RowDefinition { Height = _trackHero.RowDefinitions[1].Height });

        var disc = new Grid
        {
            Width = _record.Width, Height = _record.Height,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        var still=new VinylTurntable(new ImageBrush{ImageSource=_albumBrush.ImageSource,Stretch=Stretch.UniformToFill},_turntable.Angle);
        still.Margin=_coverDisc.Margin;disc.Children.Add(still);
        still.Transport(_selected?.Playing==true,false);
        Grid.SetColumnSpan(disc, Grid.GetColumnSpan(_record));
        root.Children.Add(disc);

        var info = new StackPanel { Spacing = _trackInfo.Spacing, VerticalAlignment = VerticalAlignment.Center };

        info.Children.Add(FrozenLabel(_title));
        info.Children.Add(FrozenLabel(_artist));
        if(ExpandedMode && _albumName.Visibility==Visibility.Visible) info.Children.Add(FrozenLabel(_albumName));
        Grid.SetColumn(info, Grid.GetColumn(_trackInfo));
        Grid.SetColumnSpan(info, Grid.GetColumnSpan(_trackInfo));
        Grid.SetRow(info, Grid.GetRow(_trackInfo));
        root.Children.Add(info);
        return root;
    }

    private static TextBlock FrozenLabel(TextBlock source) => new()
    {
        Text = source.Text, FontFamily = source.FontFamily, FontSize = source.FontSize, FontWeight = source.FontWeight,
        Foreground = source.Foreground, TextWrapping = source.TextWrapping, TextTrimming = source.TextTrimming,
        MaxLines = source.MaxLines, VerticalAlignment = source.VerticalAlignment
    };

    private void RunSourceTransfer(Grid outgoing, int direction, double dragOffset)
    {
        _sourceOutgoing = outgoing;
        _heroViewport.Children.Insert(0, outgoing);
        RunSourceMotion(BuildSourceTransfer(_trackHero, outgoing, _heroViewport.ActualWidth, direction, dragOffset));
    }

    private static Storyboard BuildSourceTransfer(UIElement incoming, UIElement outgoing, double width, int step, double dragOffset)
    {
        // Use ImageWidgetView's deck transfer verbatim: the incoming source decelerates
        // into its slot while the outgoing source accelerates away with opposite tilt.
        var direction = step < 0 ? -1 : 1;
        var travel = Math.Max(96, width * .72);
        var story = new Storyboard();
        var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
        var easeIn = new CubicEase { EasingMode = EasingMode.EaseIn };
        const int ms = 640;
        AddSourceAnimation(story, incoming, "TranslateX", direction * travel, 0, ms, easeOut);
        AddSourceAnimation(story, incoming, "ScaleX", .84, 1, ms, easeOut);
        AddSourceAnimation(story, incoming, "ScaleY", .84, 1, ms, easeOut);
        AddSourceAnimation(story, incoming, "Rotation", -6 * direction, 0, ms, easeOut);
        AddSourceAnimation(story, incoming, "Opacity", 0, 1, ms, easeOut);
        AddSourceAnimation(story, outgoing, "TranslateX", dragOffset, -direction * travel * .92, ms, easeIn);
        AddSourceAnimation(story, outgoing, "ScaleX", 1, .82, ms, easeIn);
        AddSourceAnimation(story, outgoing, "ScaleY", 1, .82, ms, easeIn);
        AddSourceAnimation(story, outgoing, "Rotation", 0, 5.5 * direction, ms, easeIn);
        AddSourceAnimation(story, outgoing, "Opacity", 1, 0, ms, easeIn);
        return story;
    }

    private void SnapBackSource()
    {
        var from = _heroTransform.TranslateX;
        if (!IsActive || !_dragMotion || Math.Abs(from) < .1) { ResetSourceMotion(); return; }
        var story = new Storyboard();
        AddSourceAnimation(story, _trackHero, "TranslateX", from, 0, 220, new CubicEase { EasingMode = EasingMode.EaseOut });
        RunSourceMotion(story);
    }

    private void RunSourceMotion(Storyboard story)
    {
        var version = ++_sourceVersion;
        _sourceStoryboard = story;
        story.Completed += (_, _) => { if (_sourceVersion == version) ResetSourceMotion(); };
        try { story.Begin(); }
        catch { ResetSourceMotion(); }
    }

    private void AbortSourceGesture()
    {
        if (_dragTracking) _suppressTapUntil = Environment.TickCount64 + 300;
        _dragPointer = null;
        _dragTracking = false;
        _dragRaw = 0;
        _heroViewport.ReleasePointerCaptures();
    }

    private void ResetSourceMotion()
    {
        ++_sourceVersion;
        _sourceStoryboard?.Stop();
        _sourceStoryboard = null;
        if (_sourceOutgoing is { } outgoing) _heroViewport.Children.Remove(outgoing);
        _sourceOutgoing = null;
        _heroTransform.TranslateX = 0;
    }

    private static void AddSourceAnimation(Storyboard story, UIElement target, string name, double from, double to, int ms, EasingFunctionBase easing)
    {
        var animation = new DoubleAnimation
        {
            From = from, To = to, Duration = new Duration(TimeSpan.FromMilliseconds(ms)), EasingFunction = easing
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, name == "Opacity" ? name : $"(UIElement.RenderTransform).(CompositeTransform.{name})");
        story.Children.Add(animation);
    }

    private static string ShortTitle(string title)
    {
        var text = new System.Globalization.StringInfo(title);
        return text.LengthInTextElements <= 18 ? title : text.SubstringByTextElements(0, 18) + "…";
    }

    private static string ProviderName(string provider)
    {
        var id = provider.ToLowerInvariant();
        if (id.Contains("cloudmusic")) return "网易云音乐";
        if (id.Contains("qqmusic")) return "QQ 音乐";
        if (id.Contains("spotify")) return "Spotify";
        if (id.Contains("minimax") && id.Contains("agent")) return "MiniMax Agent";
        if (id.Contains("chrome")) return "Chrome";
        if (id.Contains("edge")) return "Edge";
        if (id.Contains("firefox")) return "Firefox";
        var label = System.IO.Path.GetFileName(provider).Split('!')[0];
        if (label.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) label = label[..^4];
        return string.IsNullOrWhiteSpace(label) ? "Windows 播放器" : ShortTitle(label);
    }

    private string? _emptyDetail;
    private void Empty(string detail)
    {
        if(_emptyDetail==detail && _track is null) return;
        _emptyDetail=detail;
        _track = null;
        AbortSourceGesture();
        ResetSourceMotion();
        ++_coverVersion;
        StopPulse();
        ToolTipService.SetToolTip(_title, null);
        ToolTipService.SetToolTip(_artist, null);
        _albumName.Visibility=Visibility.Collapsed;
        _title.Text = "暂无播放";
        _artist.Text = detail;
        _status.Text = "待播放";
        _timeline.Visibility = Visibility.Collapsed;
        _providerCaption.Text="系统媒体"; _transportPlaying=false; _stateDot.Fill=_restInk??UiKit.SecondaryText;
        ((FontIcon)_toggle.Content).Glyph = "\uE768";
        ClearArt();
        SetControls(null);
    }

    private void SetPulseSource(string? source)
    {
        if (!IsActive || _effectStyle == MusicEffectStyle.Off || string.IsNullOrWhiteSpace(source) || !CardDesign.Motion)
        {
            StopPulse();
            return;
        }
        if (source == _meterSource) return;
        StopPulse();
        _meterSource = source;
        _meter = new SessionPulseMeter(source);
        _visualTimer.Start();
    }

    private void PaintPulse()
    {
        if (_meter is not { } meter || !IsActive) return;
        if (!CardDesign.Motion) { StopPulse(); return; }
        if (_effectStyle == MusicEffectStyle.Bars)
        {
            PaintSpectrum(meter);
            return;
        }
        var pulse = meter.Pulse;
        PaintWaves(pulse);
        var frame = _pulseMotion.Step(pulse, meter.Level);
        if (frame.Ring == 0 && frame.Halo == 0 && frame.Kick == 0 &&
            _pulseRing.Opacity == 0 && _pulseHalo.Opacity == 0 && _coverMotion.ScaleX == 1) return;
        _pulseRing.Opacity = frame.Ring * .99;
        _pulseHalo.Opacity = frame.Halo * .44;
        _pulseScale.ScaleX = _pulseScale.ScaleY = frame.RingScale;
        _haloScale.ScaleX = _haloScale.ScaleY = frame.HaloScale;
        _coverMotion.ScaleX = _coverMotion.ScaleY = frame.CoverScale;
        _coverMotion.TranslateY = frame.CoverOffset;
    }

    private void PaintSpectrum(SessionPulseMeter meter)
    {
        var pid = meter.MatchedProcessId;
        if (_spectrum is { } live && (pid != _spectrumPid || live.HasStopped))
        {
            if (live.HasStopped) _failedSpectrumPid = _spectrumPid;
            live.Dispose();
            _spectrum = null;
            _spectrumPid = 0;
        }
        if (_spectrum is null && pid > 0 && pid != _failedSpectrumPid)
        {
            _spectrumPid = pid;
            _spectrum = new ProcessSpectrum(pid);
        }
        Span<float> readings = stackalloc float[SessionPulseMeter.HistoryLength];
        var spectrum = _spectrum?.TryReadBands(readings) == true;
        if (!spectrum) meter.CopyLevelHistory(readings);
        if (spectrum != _usingSpectrum)
        {
            _usingSpectrum = spectrum;
            UiKit.SetAutomationName(_levelBars, spectrum ? "当前播放器的底部频谱" : "当前播放器的最近音量轨迹");
        }
        _levelBars.Paint(readings);
    }

    private void StopPulse()
    {
        if (_meter is null && _spectrum is null && !_visualTimer.IsEnabled) return;
        _visualTimer.Stop();
        _spectrum?.Dispose();
        _spectrum = null;
        _spectrumPid = _failedSpectrumPid = 0;
        _usingSpectrum = false;
        _meter?.Dispose();
        _meter = null;
        _meterSource = null;
        _pulseMotion.Reset();
        _waves.Reset();
        _levelBars.Clear();
        _pulseRing.Opacity = _pulseHalo.Opacity = 0;
        _pulseScale.ScaleX = _pulseScale.ScaleY = _haloScale.ScaleX = _haloScale.ScaleY = 1;
        _coverMotion.ScaleX = _coverMotion.ScaleY = 1;
        _coverMotion.TranslateY = 0;
    }

    private async Task LoadCoverAsync(Windows.Storage.Streams.IRandomAccessStreamReference thumbnail, int epoch, int version)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            using var stream = await thumbnail.OpenReadAsync().AsTask(timeout.Token);
            if (!IsActive || epoch != _epoch || version != _coverVersion) return;
            if(stream.Size>8*1024*1024){ClearArt();return;}
            var bitmap = new BitmapImage { DecodePixelWidth = ExpandedMode?360:144 };
            await bitmap.SetSourceAsync(stream);
            if (!IsActive || epoch != _epoch || version != _coverVersion) return;
            _turntable.ShowCover(bitmap);
            _album.Visibility = Visibility.Visible;
            _fallback.Visibility = Visibility.Collapsed;

            try { var tint=await MusicSleeve.SampleAsync(stream);
                if(tint is {} c && IsActive && epoch==_epoch && version==_coverVersion) _sleeve.SetColor(c); }
            catch { /* Palette extraction is optional. Keep genuine cover art. */ }
        }
        catch { if(IsActive && epoch==_epoch && version==_coverVersion) ClearArt(); }
    }

    private static string FormatTime(double seconds)
    {
        var time = TimeSpan.FromSeconds(seconds);
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{time.Minutes}:{time.Seconds:00}";
    }

    private static Button IconButton(string glyph, string id, string name)
    {
        var button = ActionButton("", id, name);
        button.Content = new FontIcon { Glyph = glyph, FontSize = 14 };
        button.Style = UiKit.ResourceStyle("SubtleButtonStyle") ?? button.Style;
        button.Width = 37;
        return button;
    }

    private void ClearArt()
    {
        _sleeve.ResetColor();
        _turntable.ClearPrevious();
        _albumBrush.ImageSource = null;
        _album.Visibility = Visibility.Collapsed;
        _fallback.Visibility = Visibility.Visible;
    }

    private void SetControls(GlobalSystemMediaTransportControlsSessionPlaybackControls? controls, bool playing = false)
    {
        _turntable.Transport(playing && IsActive,_effectStyle!=MusicEffectStyle.Off);
        _previous.IsEnabled = controls?.IsPreviousEnabled == true;
        _toggle.IsEnabled = controls is not null &&
            (controls.IsPlayPauseToggleEnabled || (playing ? controls.IsPauseEnabled : controls.IsPlayEnabled));
        _next.IsEnabled = controls?.IsNextEnabled == true;
        _toggle.Opacity=_toggle.IsEnabled?1:.42;
    }

    private async Task CommandAsync(Func<GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> command)
    {
        if (_acting || !IsActive) return;
        _acting = true;
        try
        {
            if (_selected is not { Eligible: true } selected) return;
            // A disappearing or suspended external player must not leave the
            // shared transport guard latched and every future button ignored.
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await command(selected.Session).AsTask(timeout.Token);
            if (IsActive)
            {
                QueueRefresh();
                PlayMotion(_toggle, 190, punch: true);
            }
        }
        catch { /* The current app can close between polling and interaction. */ }
        finally { _acting = false; }
    }
}
