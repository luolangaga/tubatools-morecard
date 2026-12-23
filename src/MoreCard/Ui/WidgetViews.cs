using TubaWinUi3.PluginSdk;
using System.Diagnostics;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using MoreCard.Core.Media;
using MoreCard.Core.Pets;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.UI;

namespace MoreCard.Ui;

/// <summary>
/// Lifecycle shared by the compact (small) and expanded (big) card faces.
/// Compact faces activate the host's native zoom overlay; expanded faces own their controls.
/// No tool window is launched by any card click.
/// </summary>
internal abstract class WidgetFace : Grid, IPluginWidgetView
{
    protected string DataDir { get; }
    protected bool ExpandedMode { get; }
    protected DispatcherTimer WidgetTimer { get; } = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Stopwatch _clock = new();
    private bool _active;
    private bool _disposed;
    private bool _refreshing;
    private DateTimeOffset _lastRefresh = DateTimeOffset.MinValue;

    protected bool IsDisposed => _disposed;
    protected bool IsActive => _active;
    internal bool IsRunning => _active;

    protected WidgetFace(string dataDirectory, bool expandedMode = false)
    {
        DataDir = dataDirectory;
        ExpandedMode = expandedMode;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        WidgetTimer.Tick += OnTimerTick;
    }

    private bool _requested;
    object IPluginWidgetView.Content => this;
    public virtual Task PopulateMenuAsync(object menu) => this is ImageWidgetView or VideoWidgetView
        ? new WidgetMenu(DataDir).PopulateAsync(this, (MenuFlyout)menu, this is ImageWidgetView ? "image" : "video")
        : Task.CompletedTask;

    private void OnLoaded(object sender, RoutedEventArgs e) => SetActive(_requested);
    private void OnUnloaded(object sender, RoutedEventArgs e) => ApplyActivity(false);
    public void SetActive(bool active)
    {
        _requested = active;
        ApplyActivity(active && IsLoaded);
    }

    private void ApplyActivity(bool active)
    {
        if (_disposed || _active == active) return;
        _active = active;
        if (!active)
        {
            WidgetTimer.Stop();
            _clock.Stop();
            if (this is EverydayCard sections) sections.TransitionSections(false);
            OnDeactivated();
            return;
        }
        _clock.Start();
        WidgetTimer.Start();
        OnActivated();
        if (this is EverydayCard detail) detail.TransitionSections(true);
        _lastRefresh = DateTimeOffset.UtcNow;
        _ = RefreshAsync(firstLoad: true);
    }

    private void OnTimerTick(object? sender, object e)
    {
        if (_disposed || !_active) return;
        var now = DateTimeOffset.UtcNow;
        if (!_refreshing && now - _lastRefresh >= TimeSpan.FromSeconds(2))
        {
            _lastRefresh = now;
            _ = RefreshAsync(firstLoad: false);
        }
        OnWidgetTick(now, _clock.Elapsed.TotalSeconds);
    }

    private async Task RefreshAsync(bool firstLoad)
    {
        if (_disposed || _refreshing) return;
        _refreshing = true;
        try { await RefreshDataAsync(firstLoad); }
        catch { /* next poll retries; a widget must never crash the host UI */ }
        finally
        {
            _refreshing = false;
            _lastRefresh = DateTimeOffset.UtcNow;
        }
    }

    protected abstract Task RefreshDataAsync(bool firstLoad);
    protected virtual void OnWidgetTick(DateTimeOffset now, double seconds) { }
    protected virtual void OnActivated() { }
    protected virtual void OnDeactivated() { }
    protected virtual void DisposeCore() { }

    protected static Task<long> FileStampAsync(string path) => Task.Run(() => FileStamp(path));

    private static long FileStamp(string path)
    {
        try { return File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks : 0; }
        catch { return 0; }
    }

    protected static TextBlock EmptyText(string message) => new()
    {
        Text = message, FontSize = 12, Foreground = UiKit.SecondaryText,
        TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, LineHeight = 18,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(14, 4, 14, 4)
    };

    protected static FontIcon EmptyGlyph(string glyph) => new()
    {
        Glyph = glyph, FontSize = 26,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        Foreground = UiKit.SecondaryText, IsHitTestVisible = false
    };

    protected static BitmapImage? TryBitmap(string path)
    {
        try { return new BitmapImage { UriSource = new Uri(Path.GetFullPath(path)) }; }
        catch { return null; }
    }

    protected static Border RoundedFrame(FrameworkElement child, double corner = 11)
    {
        var clip = new RectangleGeometry();
        var frame = new Border
        {
            CornerRadius = new CornerRadius(corner),
            Background = UiKit.SubtleBackground,
            Child = child,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Clip = clip
        };
        frame.SizeChanged += (_, e) => clip.Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height);
        return frame;
    }

    public void Dispose()
    {
        if (_disposed) return;
        SetActive(false);
        _disposed = true;
        WidgetTimer.Stop();
        WidgetTimer.Tick -= OnTimerTick;
        Loaded -= OnLoaded;
        Unloaded -= OnUnloaded;
        DisposeCore();
    }
}

/// <summary>
/// Small and big picture faces. Content is full-bleed; all imported images/GIFs rotate in
/// order. Slide changes use WinUI 3 native Storyboard animations: both cards translate,
/// scale, rotate and fade with non-linear CubicEase curves.
/// </summary>
internal sealed class ImageWidgetView : WidgetFace
{
    private static readonly TimeSpan TransferDuration = TimeSpan.FromMilliseconds(640);

    private readonly Grid _grid = new() { Background = new SolidColorBrush(Colors.Transparent) };
    private readonly List<MediaCard> _slides = [];
    private MediaLibraryStore? _store;
    private Image? _frontImage;
    private Storyboard? _storyboard;
    private bool _transitioning;
    private int _transitionVersion;
    private DateTimeOffset _nextSwitch;
    private int _slideIndex;
    private double _slideSeconds = MediaLibraryStore.DefaultImageSlideSeconds;
    private bool _dragging;
    private bool _dragMoved;
    private double _dragOffset;
    private double _dragStartX;
    private Pointer? _dragPointer;
    private DateTimeOffset _suppressTapUntil;
    private string? _signature;
    private long _libraryStamp = -1;
    private bool _builtOnce;

    public ImageWidgetView(string dataDirectory, bool expanded = false, Action? expand = null)
        : base(dataDirectory, expanded)
    {
        WidgetTimer.Interval = TimeSpan.FromMilliseconds(500);
        UiKit.SetAutomationId(this, expanded ? "ImageCardBig" : "ImageCardWidget");
        Children.Add(RoundedFrame(_grid, 20));
        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        PointerCanceled += OnPointerCanceled;
        PointerCaptureLost += OnPointerCaptureLost;
        if (!expanded && expand is not null)
        {
            Tapped += (_, _) =>
            {
                if (!_dragMoved && DateTimeOffset.UtcNow >= _suppressTapUntil) expand();
            };
        }
    }

    protected override async Task RefreshDataAsync(bool firstLoad)
    {
        var stamp = await FileStampAsync(Path.Combine(DataDir, "library.json"));
        if (!firstLoad && stamp == _libraryStamp) return;
        var store = new MediaLibraryStore(DataDir);
        var state = await store.LoadAsync();
        if (IsDisposed || !IsActive) return;
        _libraryStamp = stamp;
        _slideSeconds = state.ImageSlideSeconds;
        var images = state.Items.Where(i => i.Kind == MediaKind.Image).ToList();
        var selected = images.FirstOrDefault(i => i.Id == state.SelectedImageId) ?? images.FirstOrDefault();
        var ordered = new List<MediaCard>();
        if (selected is not null)
        {
            ordered.Add(selected);
            ordered.AddRange(images.Where(i => !string.Equals(i.Id, selected.Id, StringComparison.Ordinal)));
        }
        var signature = ordered.Count == 0
            ? "empty"
            : string.Join(";", ordered.Select(i => $"{i.Id}:{i.StoredFileName}:{i.IsAnimated}"))
              + $"|{state.ImageSlideSeconds.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}";
        if (_builtOnce && signature == _signature) return;
        _builtOnce = true;
        _signature = signature;
        Rebuild(store, ordered);
    }

    private void Rebuild(MediaLibraryStore store, List<MediaCard> ordered)
    {
        CancelTransition();
        _grid.Children.Clear();
        _frontImage = null;
        _store = store;
        _slides.Clear();
        _slides.AddRange(ordered);
        _slideIndex = 0;
        _nextSwitch = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(_slideSeconds);

        if (_slides.Count == 0)
        {
            if (ExpandedMode)
                _grid.Children.Add(CardBrand.EmptyMedia("image-card","还没有图片或 GIF\n关闭大卡后，在图片小卡上右键导入（可多选）。"));
            else
                _grid.Children.Add(CardBrand.EmptyMedia("image-card",null));
            return;
        }
        try
        {
            FrameworkElement fallback = ExpandedMode
                ? CardBrand.EmptyMedia("image-card","图片预览不可用，请在小卡上右键重新导入。")
                : CardBrand.EmptyMedia("image-card",null);
            _grid.Children.Add(fallback);
            var first = CreateImage(_slides[0], 1);
            if (first is null) return;
            UiKit.SetAutomationId(first, ExpandedMode ? "ImageCardBigImage" : "ImageCardPreview");
            first.ImageOpened += (_, _) => fallback.Visibility = Visibility.Collapsed;
            first.ImageFailed += (_, _) => first.Visibility = Visibility.Collapsed;
            _grid.Children.Add(first);
            _frontImage = first;
        }
        catch
        {
            _grid.Children.Clear();
            _grid.Children.Add(CardBrand.EmptyMedia("image-card",null));
        }
    }

    private Image? CreateImage(MediaCard card, double opacity)
    {
        if (_store is null) return null;
        try
        {
            var image = new Image
            {
                Stretch = Stretch.UniformToFill,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                IsHitTestVisible = false,
                Opacity = opacity,
                RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5),
                RenderTransform = new CompositeTransform(),
                Source = TryBitmap(_store.GetMediaPath(card))
            };
            UiKit.SetAutomationName(image, "图片卡片：" + card.Title);
            if (image.Source is null) return null;
            return image;
        }
        catch { return null; }
    }

    protected override void OnWidgetTick(DateTimeOffset now, double seconds)
    {
        if (_slides.Count < 2 || _transitioning || _dragging || _store is null || IsDisposed) return;
        if (now < _nextSwitch) return;
        _nextSwitch = now + TimeSpan.FromSeconds(_slideSeconds);
        AdvanceSlide(1);
    }

    private void AdvanceSlide(int step = 1, double dragStart = 0)
    {
        if (_slides.Count < 2 || _store is null || IsDisposed) return;
        var direction = step >= 0 ? 1 : -1;
        var nextIndex = (_slideIndex + step) % _slides.Count;
        if (nextIndex < 0) nextIndex += _slides.Count;
        var nextCard = _slides[nextIndex];
        var incoming = CreateImage(nextCard, 0);
        if (incoming is null) return;
        var old = _frontImage;
        _grid.Children.Add(incoming);

        if (!CardDesign.Motion)
        {
            if (old is not null) _grid.Children.Remove(old);
            _frontImage = incoming; _slideIndex = nextIndex;
            incoming.Opacity = 1;
            UiKit.SetAutomationId(incoming, ExpandedMode ? "ImageCardBigImage" : "ImageCardPreview");
            return;
        }
        var version = ++_transitionVersion;
        _transitioning = true;
        var width = _grid.ActualWidth > 0 ? _grid.ActualWidth : 300;
        var travel = Math.Max(96, width * 0.72);
        var duration = TransferDuration;
        var sb = new Storyboard();
        var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
        var easeIn = new CubicEase { EasingMode = EasingMode.EaseIn };
        const string tx = "(UIElement.RenderTransform).(CompositeTransform.TranslateX)";
        const string sx = "(UIElement.RenderTransform).(CompositeTransform.ScaleX)";
        const string sy = "(UIElement.RenderTransform).(CompositeTransform.ScaleY)";
        const string rot = "(UIElement.RenderTransform).(CompositeTransform.Rotation)";
        const string op = "Opacity";

        // Incoming card is dealt in from the right with EaseOut, while the old card is
        // carried out to the left with EaseIn. Width/scale/rotation all change over the
        // same 640 ms storyboard, giving a non-linear card-transfer motion.
        AddAnimation(sb, incoming, tx, direction * travel, 0, duration, easeOut);
        AddAnimation(sb, incoming, sx, 0.84, 1, duration, easeOut);
        AddAnimation(sb, incoming, sy, 0.84, 1, duration, easeOut);
        AddAnimation(sb, incoming, rot, -6.0 * direction, 0, duration, easeOut);
        AddAnimation(sb, incoming, op, 0, 1, duration, easeOut);
        if (old is not null)
        {
            AddAnimation(sb, old, tx, dragStart, -direction * travel * 0.92, duration, easeIn);
            AddAnimation(sb, old, sx, 1, 0.82, duration, easeIn);
            AddAnimation(sb, old, sy, 1, 0.82, duration, easeIn);
            AddAnimation(sb, old, rot, 0, 5.5 * direction, duration, easeIn);
            AddAnimation(sb, old, op, 1, 0, duration, easeIn);
        }
        sb.Completed += (_, _) =>
        {
            if (version != _transitionVersion) return;
            incoming.Opacity = 1;
            sb.Stop();
            _storyboard = null;
            if (old is not null) _grid.Children.Remove(old);
            _frontImage = incoming;
            _slideIndex = nextIndex;
            _transitioning = false;
            _dragging = false;
            _dragOffset = 0;
            if (!IsDisposed)
                UiKit.SetAutomationId(incoming, ExpandedMode ? "ImageCardBigImage" : "ImageCardPreview");
        };
        _storyboard = sb;
        try { sb.Begin(); }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("[MoreCard] slide animation failed: " + ex);
            _storyboard = null;
            _transitioning = false;
            _grid.Children.Remove(incoming);
            if (_frontImage?.RenderTransform is CompositeTransform reset) reset.TranslateX = 0;
        }
    }

    private static void AddAnimation(Storyboard sb, DependencyObject target, string path,
        double from, double to, TimeSpan duration, EasingFunctionBase easing)
    {
        var animation = new DoubleAnimation
        {
            From = from, To = to, Duration = new Duration(duration), EasingFunction = easing
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, path);
        sb.Children.Add(animation);
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_slides.Count < 2 || _transitioning || IsDisposed) return;
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed) return;
        _dragging = true;
        _dragMoved = false;
        _dragOffset = 0;
        _dragStartX = point.Position.X;
        _dragPointer = e.Pointer;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging || _transitioning || IsDisposed || _frontImage is null) return;
        if (_dragPointer is null || e.Pointer.PointerId != _dragPointer.PointerId) return;
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed) return;
        var dx = point.Position.X - _dragStartX;
        if (!_dragMoved && Math.Abs(dx) > 4)
        {
            _dragMoved = true;
            CapturePointer(e.Pointer);
        }
        if (!_dragMoved) return;
        _dragOffset = dx;
        if (_frontImage.RenderTransform is CompositeTransform transform)
            transform.TranslateX = dx;
        e.Handled = true;
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging) return;
        if (_dragPointer is not null && e.Pointer.PointerId != _dragPointer.PointerId) return;
        _dragging = false;
        _dragPointer = null;
        var moved = _dragMoved;
        var offset = _dragOffset;
        _dragOffset = 0;
        if (!moved)
        {
            _dragMoved = false;
            return;
        }
        _suppressTapUntil = DateTimeOffset.UtcNow.AddMilliseconds(300);
        e.Handled = true;
        if (!IsDisposed && !_transitioning && _frontImage is not null)
        {
            _nextSwitch = DateTimeOffset.UtcNow.AddSeconds(_slideSeconds);
            var threshold = Math.Max(42, Math.Min(90, _grid.ActualWidth * 0.18));
            if (Math.Abs(offset) >= threshold && _slides.Count > 1)
                AdvanceSlide(offset < 0 ? 1 : -1, offset);
            else
                SnapBack();
        }
        _dragMoved = false;
        ReleasePointerCaptures();
    }

    private void OnPointerCanceled(object sender, PointerRoutedEventArgs e) => CancelDrag();
    private void OnPointerCaptureLost(object sender, PointerRoutedEventArgs e) => CancelDrag();

    private void CancelDrag()
    {
        if (!_dragging && !_dragMoved) return;
        _dragging = false;
        _dragMoved = false;
        _dragPointer = null;
        _dragOffset = 0;
        if (!_transitioning && _frontImage?.RenderTransform is CompositeTransform transform)
            transform.TranslateX = 0;
    }

    private void SnapBack()
    {
        if (_frontImage is null || _frontImage.RenderTransform is not CompositeTransform transform) return;
        if (!CardDesign.Motion || Math.Abs(transform.TranslateX) < 0.1)
        {
            transform.TranslateX = 0;
            return;
        }
        _transitioning = true;
        var version = ++_transitionVersion;
        var sb = new Storyboard();
        AddAnimation(sb, _frontImage, "(UIElement.RenderTransform).(CompositeTransform.TranslateX)",
            transform.TranslateX, 0, TimeSpan.FromMilliseconds(220),
            new CubicEase { EasingMode = EasingMode.EaseOut });
        sb.Completed += (_, _) =>
        {
            if (version != _transitionVersion) return;
            transform.TranslateX = 0;
            sb.Stop();
            _storyboard = null;
            _transitioning = false;
        };
        _storyboard = sb;
        try { sb.Begin(); }
        catch
        {
            _storyboard = null;
            _transitioning = false;
            transform.TranslateX = 0;
        }
    }

    private void CancelTransition()
    {
        _transitionVersion++;
        _transitioning = false;
        _dragging = false;
        _dragMoved = false;
        _dragOffset = 0;
        if (_storyboard is not null)
        {
            try { _storyboard.Stop(); } catch { /* view may be tearing down */ }
            _storyboard = null;
        }
        if (_frontImage?.RenderTransform is CompositeTransform transform)
        {
            transform.TranslateX = 0;
            transform.ScaleX = 1;
            transform.ScaleY = 1;
            transform.Rotation = 0;
        }
        if (_frontImage is not null) _frontImage.Opacity = 1;
    }

    protected override void OnDeactivated()
    {
        CancelTransition();
        foreach (var image in _grid.Children.OfType<Image>().ToArray())
        {
            if (image.Source is BitmapImage { IsAnimatedBitmap: true } bitmap) bitmap.Stop();
            if (image != _frontImage) _grid.Children.Remove(image);
        }
    }

    protected override void OnActivated()
    {
        _nextSwitch = DateTimeOffset.UtcNow.AddSeconds(_slideSeconds);
        if (_frontImage?.Source is BitmapImage bitmap && bitmap.IsAnimatedBitmap) bitmap.Play();
    }

    protected override void DisposeCore()
    {
        CancelTransition();
        _slides.Clear();
        _frontImage = null;
    }
}

/// <summary>Small and big video faces. Both fill the card; transport controls appear only in the big face.</summary>
internal sealed class VideoWidgetView : WidgetFace
{
    private readonly Grid _grid = new() { Background = new SolidColorBrush(Colors.Transparent) };
    private MediaPlayer? _player;
    private MediaPlayerElement? _element;
    private string? _failedCardId;
    private string? _signature;
    private long _libraryStamp = -1;
    private bool _builtOnce;

    public VideoWidgetView(string dataDirectory, bool expanded = false)
        : base(dataDirectory, expanded)
    {
        WidgetTimer.Interval = TimeSpan.FromSeconds(2);
        UiKit.SetAutomationId(this, expanded ? "VideoCardBig" : "VideoCardWidget");
        Children.Add(RoundedFrame(_grid, 20));
    }

    protected override async Task RefreshDataAsync(bool firstLoad)
    {
        var stamp = await FileStampAsync(Path.Combine(DataDir, "library.json"));
        if (!firstLoad && stamp == _libraryStamp) return;
        var store = new MediaLibraryStore(DataDir);
        var state = await store.LoadAsync();
        if (IsDisposed || !IsActive) return;
        _libraryStamp = stamp;
        var selected = state.Items.FirstOrDefault(i => i.Kind == MediaKind.Video && i.Id == state.SelectedVideoId)
                       ?? state.Items.FirstOrDefault(i => i.Kind == MediaKind.Video);
        var signature = selected is null ? "empty" : $"{selected.Id}|{selected.Title}|{selected.StoredFileName}";
        if (_builtOnce && signature == _signature) return;
        _builtOnce = true;
        _signature = signature;
        Rebuild(store, selected);
    }

    private void Rebuild(MediaLibraryStore store, MediaCard? card)
    {
        ReleasePlayer();
        _grid.Children.Clear();
        if (card is null)
        {
            if (ExpandedMode)
                _grid.Children.Add(CardBrand.EmptyMedia("video-card","还没有视频\n关闭大卡后，在视频小卡上右键导入。"));
            else
                _grid.Children.Add(CardBrand.EmptyMedia("video-card",null));
            return;
        }
        if (_failedCardId == card.Id)
        {
            _grid.Children.Add(ExpandedMode
                ? CardBrand.EmptyMedia("video-card","无法解码这段视频。请换用 H.264 / AAC 编码的 MP4。")
                : CardBrand.EmptyMedia("video-card",null));
            return;
        }
        try
        {
            var player = new MediaPlayer
            {
                AutoPlay = false,
                IsLoopingEnabled = true,
                IsMuted = !ExpandedMode,
                Volume = ExpandedMode ? 0.5 : 0
            };
            player.MediaFailed += OnVideoFailed;
            player.Source = MediaSource.CreateFromUri(new Uri(Path.GetFullPath(store.GetMediaPath(card))));
            var element = new MediaPlayerElement
            {
                AreTransportControlsEnabled = ExpandedMode,
                AutoPlay = false,
                Stretch = Stretch.UniformToFill,
                IsHitTestVisible = ExpandedMode,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            UiKit.SetAutomationId(element, ExpandedMode ? "VideoCardBigPlayer" : "VideoCardPlayer");
            UiKit.SetAutomationName(element, "视频卡片：" + card.Title);
            element.SetMediaPlayer(player);
            _player = player;
            _element = element;
            _grid.Children.Add(element);
            if (CardDesign.Motion)
            {
                void RevealVideo(MediaPlayer sender, object args) => DispatcherQueue.TryEnqueue(() =>
                {
                    if (IsActive && ReferenceEquals(_player, sender) && element.IsLoaded)
                        CardBrand.MediaReveal(element);
                });
                player.MediaOpened += RevealVideo;
            }
            SyncPlayback();
        }
        catch
        {
            ReleasePlayer();
            _grid.Children.Clear();
            _grid.Children.Add(CardBrand.EmptyMedia("video-card",null));
        }
    }

    private void SyncPlayback()
    {
        if (_player is null) return;
        try
        {
            if (IsActive) _player.Play();
            else _player.Pause();
        }
        catch { /* player can race a rebuild */ }
    }

    private void OnVideoFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
    {
        var failedId = _signature;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (IsDisposed || _player != sender) return;
            var id = failedId?.Split('|').FirstOrDefault();
            if (id is not null) _failedCardId = id;
            ReleasePlayer();
            _grid.Children.Clear();
            _grid.Children.Add(ExpandedMode ? CardBrand.EmptyMedia("video-card","无法解码这段视频。请换用 H.264 / AAC 编码的 MP4。") : CardBrand.EmptyMedia("video-card",null));
        });
    }

    protected override void OnActivated() => SyncPlayback();
    protected override void OnDeactivated()
    {
        try { _player?.Pause(); } catch { /* best effort */ }
    }

    private void ReleasePlayer()
    {
        var player = _player;
        var element = _element;
        _player = null;
        _element = null;
        if (player is not null)
        {
            try
            {
                player.MediaFailed -= OnVideoFailed;
                player.Pause();
                player.Dispose();
            }
            catch { /* best effort */ }
        }
        if (element is not null)
        {
            try { element.SetMediaPlayer(null); } catch { /* best effort */ }
        }
    }

    protected override void DisposeCore() => ReleasePlayer();
}

/// <summary>Small pet card: only the animated mosaic kitten; no text or controls until opened.</summary>
internal sealed class PetWidgetView : WidgetFace
{
    private readonly PetSpeciesRegistry _registry = PetSpeciesRegistry.CreateDefault();
    private readonly MosaicCatArt _catArt = new(126, 108)
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };
    private PetEngine? _engine;
    private long _petStamp = -1;
    private bool _watching;
    private double _nextStats;
    private readonly TextBlock _healthPreview;
    private readonly TextBlock _satietyPreview;
    private readonly TextBlock _moodPreview;
    private readonly TextBlock _coinPreview;

    public PetWidgetView(string dataDirectory) : base(dataDirectory)
    {
        WidgetTimer.Interval = TimeSpan.FromMilliseconds(200);
        PointerEntered += (_,_) => { _watching=true; if (IsActive) _catArt.SetBehaviour("watch"); };
        PointerExited += (_,_) => { _watching=false; if (IsActive) _catArt.SetBehaviour("idle"); };
        Tag = "widget:motion";
        UiKit.SetAutomationId(this, "PetCardWidget");
        UiKit.SetAutomationName(this, "马赛克小猫，点击打开并照顾它");
        var host = CardDesign.PetStage();
        host.Tag = "widget:shared:stage";
        _catArt.Tag = "widget:shared:cat";
        _healthPreview = PreviewValue("❤ 86", 0xFF8FA3);
        _satietyPreview = PreviewValue("🍗 82", 0xFFC266);
        _moodPreview = PreviewValue("😊 76", 0x74E0C1);
        _coinPreview = PreviewValue("🪙 40", 0xF7CF65);
        var previewRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        previewRow.Children.Add(CardBrand.Mark("pet-card",18));
        previewRow.Children.Add(_healthPreview);
        previewRow.Children.Add(_satietyPreview);
        previewRow.Children.Add(_moodPreview);
        previewRow.Children.Add(_coinPreview);
        var preview = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 4, 8, 4),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(10, 0, 0, 10),
            IsHitTestVisible = false,
            Child = previewRow
        };
        var scene = new Grid { RowSpacing = 3 };
        scene.RowDefinitions.Add(new RowDefinition());
        scene.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRowSpan(host, 2);
        scene.Children.Add(host);
        scene.Children.Add(new Viewbox
        {
            Child = _catArt, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
            Margin = new Thickness(5, 4, 5, 1),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        });
        CardDesign.InkBadge(preview);
        preview.Margin = new Thickness(6, 0, 6, 6);
        preview.Padding = new Thickness(5, 3, 5, 3);
        previewRow.Spacing = 4;
        Grid.SetRow(preview, 1);
        var statusLine = new Viewbox { Child=preview, Stretch=Stretch.Uniform,
            StretchDirection=StretchDirection.DownOnly, HorizontalAlignment=HorizontalAlignment.Left };
        Grid.SetRow(statusLine,1);
        scene.Children.Add(statusLine);
        Children.Add(RoundedFrame(scene, 8));
    }

    private static TextBlock PreviewValue(string text, uint _) {
        var value = new TextBlock { Text=text, FontSize=11, FontWeight=FontWeights.SemiBold };
        CardDesign.Ink(value,"TextFillColorPrimaryBrush");
        return value;
    }

    private void UpdatePreview()
    {
        if (_engine is null) return;
        var state = _engine.State;
        SetText(_healthPreview, $"❤ {UiKit.RoundStat(state.Health):0}");
        SetText(_satietyPreview, $"🍗 {UiKit.RoundStat(state.Satiety):0}");
        SetText(_moodPreview, $"😊 {UiKit.RoundStat(state.Mood):0}");
        SetText(_coinPreview, $"🪙 {state.Coins}");
    }

    private static void SetText(TextBlock block, string text)
    {
        if (!string.Equals(block.Text, text, StringComparison.Ordinal)) block.Text = text;
    }

    protected override async Task RefreshDataAsync(bool firstLoad)
    {
        var stamp = await FileStampAsync(Path.Combine(DataDir, "pet.json"));
        if (!firstLoad && stamp == _petStamp) return;
        var now = DateTimeOffset.UtcNow;
        var loaded = await new PetSaveStore(DataDir).LoadAsync(_registry, now);
        if (IsDisposed || !IsActive) return;
        _petStamp = await FileStampAsync(Path.Combine(DataDir, "pet.json"));
        if (loaded.State is not null && _registry.TryGet(loaded.State.SpeciesId, out var species))
        {
            var engine = new PetEngine(species, loaded.State);
            engine.Advance(now);
            _engine = engine;
        }
        else if (_engine is null)
        {
            _engine = PetEngine.Start(_registry.All[0], now);
        }
        UpdatePreview();
    }

    protected override void OnDeactivated() { _watching=false; _catArt.StopPose(); }

    protected override void OnWidgetTick(DateTimeOffset now, double seconds)
    {
        if (seconds >= _nextStats) {
            _nextStats = seconds+1;
            if (_engine is not null) _engine.Advance(now);
            UpdatePreview();
        }
        var phase = seconds % 5.3;
        _catArt.SetEyesClosed(CardDesign.Motion && phase > 4.92 && phase < 5.22);
        _catArt.SetBehaviour(_watching ? "watch" : "idle");
    }
}

/// <summary>Big pet card shown inside the host's existing expanded overlay: stats and full care controls.</summary>
internal sealed class PetBigWidgetView : WidgetFace
{
    // A pet has four native progress templates and multiple action buttons.
    // Reserve their final space immediately; attach one native subtree per tick
    // after the first layout instead of rasterising all templates on one frame.
    private readonly Queue<(Panel Parent, UIElement Child)> _pendingDetails = new();
    private DispatcherTimer? _detailTimer;
    private void PreviewSlot(Panel parent, UIElement content, double height)
    {
        var slot = new Grid { MinHeight = height };
        parent.Children.Add(slot);
        _pendingDetails.Enqueue((slot, content));
    }

    private void DetailsLoaded(object sender, RoutedEventArgs args)
    {
        if (IsDisposed || _pendingDetails.Count == 0) return;
        _detailTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(22) };
        _detailTimer.Tick -= DetailTick;
        _detailTimer.Tick += DetailTick;
        _detailTimer.Start();
    }

    private void DetailsUnloaded(object sender, RoutedEventArgs args)
    {
        if (_detailTimer is null) return;
        _detailTimer.Stop();
        _detailTimer.Tick -= DetailTick;
        _detailTimer = null;
    }

    private void DetailTick(object? sender, object args)
    {
        if (IsLoaded && !IsDisposed && _pendingDetails.TryDequeue(out var part))
            part.Parent.Children.Add(part.Child);
        if (!IsLoaded || IsDisposed || _pendingDetails.Count == 0)
            DetailsUnloaded(this, null!);
    }

    private readonly PetSpeciesRegistry _registry = PetSpeciesRegistry.CreateDefault();
    private readonly MosaicCatArt _catArt = new(240, 218)
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly TextBlock _nameText;
    private readonly Grid _layout = new();
    private readonly Border _petStage;
    private readonly Grid _petStageArt;
    private readonly StackPanel _petControls;
    private bool? _stacked;
    private readonly TextBlock _conditionText;
    private readonly TextBlock _messageText;
    private readonly TextBlock _xpText;
    private readonly ProgressBar _xpBar;
    private readonly ProgressBar _healthBar;
    private readonly ProgressBar _satietyBar;
    private readonly ProgressBar _moodBar;
    private readonly TextBlock _healthValue;
    private readonly TextBlock _satietyValue;
    private readonly TextBlock _moodValue;
    private readonly TextBlock _coinText;
    private readonly Button _buySnackButton;
    private readonly TextBlock _buySnackText;
    private readonly StackPanel _fxPanel;
    private readonly TextBlock _fxEmoji;
    private readonly TextBlock _fxDelta;
    private readonly CompositeTransform _fxTransform = new();
    private double _fxStart = -10;
    private bool _fxActive;
    private IPetSpecies? _species;
    private PetEngine? _engine;
    private long _petStamp = -1;
    private string _mode = "idle";
    private double _modeUntil;
    private double _clockNow;
    private double _nextStats;
    private DateTimeOffset _messageHoldUntil;

    public PetBigWidgetView(string dataDirectory) : base(dataDirectory, expandedMode: true)
    {
        Tag = "widget:motion";
        _catArt.Tag = "widget:shared:cat";
        UiKit.SetAutomationId(this, "PetCardBig");
        Loaded += DetailsLoaded;
        Unloaded += DetailsUnloaded;
        _species = _registry.All.FirstOrDefault();

        _fxEmoji = new TextBlock
        {
            Text = "", FontSize = 38, HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center
        };
        _fxDelta = new TextBlock
        {
            Text = "", FontSize = 11.5, FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Colors.White), HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center
        };
        _fxPanel = new StackPanel
        {
            Spacing = 0, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 4, 0, 0), Opacity = 0, IsHitTestVisible = false, RenderTransform = _fxTransform
        };
        _fxPanel.Children.Add(_fxEmoji);
        _fxPanel.Children.Add(_fxDelta);
        var stageGrid = new Grid { Margin = new Thickness(10) };
        stageGrid.Children.Add(new Viewbox
        {
            Child = _catArt, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
            Margin = new Thickness(5), HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false
        });
        stageGrid.Children.Add(_fxPanel);
        _petStageArt = stageGrid;
        var stage = _petStage = new Border
        {
            CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
            Tag = "widget:shared:stage",
            Child = CardDesign.PetStage(),
            IsHitTestVisible = false
        };

        CardDesign.Section(stage);
        _nameText = new TextBlock
        {
            Text = "马赛克", FontSize = 21, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = UiKit.PrimaryText, VerticalAlignment = VerticalAlignment.Center
        };
        _conditionText = new TextBlock
        {
            Text = "Lv.1 · 状态超好", FontSize = 12, FontWeight = FontWeights.SemiBold,
            Foreground = UiKit.AccentText, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        _coinText = new TextBlock
        {
            Text = "🪙 40", FontSize = 12, FontWeight = FontWeights.SemiBold,
            Foreground = UiKit.Solid(0xD58B1C), VerticalAlignment = VerticalAlignment.Center
        };
        _messageText = new TextBlock
        {
            Text = "正在唤醒小猫…", FontSize = 12, LineHeight = 17, MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.Wrap,
            Foreground = UiKit.SecondaryText, VerticalAlignment = VerticalAlignment.Center
        };
        UiKit.SetAutomationId(_messageText, "PetBigMessage");

        var header = new Grid { ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(CardBrand.Leading(_nameText,"pet-card",28));
        var headerRight = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9, VerticalAlignment = VerticalAlignment.Center };
        headerRight.Children.Add(_coinText);
        headerRight.Children.Add(_conditionText);
        Grid.SetColumn(headerRight, 1);
        header.Children.Add(headerRight);

        var stats = new StackPanel { Spacing = 5 };
        PreviewSlot(stats, BuildBigStat("生命", Color.FromArgb(255, 0xFF, 0x7A, 0x8E), out _healthBar, out _healthValue), 24);
        PreviewSlot(stats, BuildBigStat("饱食度", Color.FromArgb(255, 0xFF, 0xC6, 0x6D), out _satietyBar, out _satietyValue), 24);
        PreviewSlot(stats, BuildBigStat("心情", Color.FromArgb(255, 0x7A, 0xD9, 0xC8), out _moodBar, out _moodValue), 24);

        _xpBar = new ProgressBar
        {
            Minimum = 0, Maximum = 50, Value = 0, Height = 6,
            Foreground = UiKit.Solid(0xFFD48A), Background = UiKit.Solid(0xFFD48A, 40),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        _xpText = new TextBlock { Text = "成长经验", FontSize = 11, Foreground = UiKit.SecondaryText };
        var xpStack = new StackPanel { Spacing = 4 };
        xpStack.Children.Add(_xpText);
        PreviewSlot(xpStack, _xpBar, 6);

        var actions = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (_species is not null)
        {
            var list = _species.Actions;
            for (var i = 0; i < list.Count; i++)
            {
                if (i % 3 == 0) actions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = 33 });
                var action = list[i];
                var button = new Button
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Padding = new Thickness(6, 4, 6, 4),
                    MinHeight = 33,
                    CornerRadius = new CornerRadius(4),
                    Content = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 4,
                        Children =
                        {
                            new TextBlock { Text = action.Icon, FontSize = 14, VerticalAlignment = VerticalAlignment.Center },
                            new TextBlock
                            {
                                Text = action.Label, FontSize = 11.5, FontWeight = FontWeights.SemiBold,
                                Foreground = UiKit.PrimaryText, VerticalAlignment = VerticalAlignment.Center
                            }
                        }
                    }
                };
                UiKit.SetAutomationId(button, "PetBigAction_" + action.Id);
                UiKit.SetAutomationName(button, $"{action.Label}：{action.Hint}");
                ToolTipService.SetToolTip(button, action.Hint);
                button.Click += async (_, _) => await PerformAsync(action);
                Grid.SetRow(button, i / 3);
                Grid.SetColumn(button, i % 3);
                _pendingDetails.Enqueue((actions, button));
            }
        }

        _buySnackText = new TextBlock
        {
            Text = "🛒 小鱼干 ×2 · 5🪙 补货", FontSize = 11, FontWeight = FontWeights.SemiBold,
            Foreground = UiKit.PrimaryText, HorizontalAlignment = HorizontalAlignment.Center
        };
        _buySnackButton = new Button
        {
            Content = _buySnackText, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center, Padding = new Thickness(8, 3, 8, 3),
            MinHeight = 32, CornerRadius = new CornerRadius(4)
        };
        UiKit.SetAutomationId(_buySnackButton, "PetBigBuySnack");
        UiKit.SetAutomationName(_buySnackButton, "花金币补货一条小鱼干");
        _buySnackButton.Click += async (_, _) => await BuySnackAsync();

        var right = _petControls = new StackPanel { Tag = "widget:reveal", Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(header);
        right.Children.Add(_messageText);
        right.Children.Add(stats);
        right.Children.Add(xpStack);
        right.Children.Add(actions);
        PreviewSlot(right, _buySnackButton, 32);

        _layout.ColumnDefinitions.Add(new ColumnDefinition());
        _layout.ColumnDefinitions.Add(new ColumnDefinition());
        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _layout.Children.Add(stage);
        _layout.Children.Add(stageGrid);
        _layout.Children.Add(right);
        Children.Add(new ScrollViewer
        {
            Content = _layout,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollMode = ScrollMode.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        });
    }

    protected override Windows.Foundation.Size MeasureOverride(Windows.Foundation.Size availableSize)
    {
        var stack = double.IsFinite(availableSize.Width) && availableSize.Width < 480;
        if (stack != _stacked)
        {
            _stacked = stack;
            _layout.ColumnSpacing = stack ? 0 : 16;
            _layout.RowSpacing = stack ? 12 : 0;
            _layout.ColumnDefinitions[0].Width = new GridLength(stack ? 1 : .43, GridUnitType.Star);
            _layout.ColumnDefinitions[1].Width = stack ? new GridLength(0) : new GridLength(.57, GridUnitType.Star);
            _petStage.MinHeight = stack ? 150 : 235;
            // Keep both transition tags discoverable by the host inside the scroll content.
            _petStageArt.MaxHeight = stack ? 180 : double.PositiveInfinity;
            Grid.SetColumn(_petControls, stack ? 0 : 1);
            Grid.SetRow(_petControls, stack ? 1 : 0);
        }
        return base.MeasureOverride(availableSize);
    }


    private static FrameworkElement BuildBigStat(string label, Color color, out ProgressBar bar, out TextBlock value)
    {
        bar = new ProgressBar
        {
            Minimum = 0, Maximum = 100, Value = 0, Height = 8,
            Foreground = new SolidColorBrush(color),
            Background = new SolidColorBrush(Color.FromArgb(42, color.R, color.G, color.B)),
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center
        };
        value = new TextBlock
        {
            Text = "—", FontSize = 17, FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(color), HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center, MinWidth = 32, TextAlignment = TextAlignment.Right
        };
        var grid = new Grid { ColumnSpacing = 9, Height = 24 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock
        {
            Text = label, FontSize = 12, FontWeight = FontWeights.SemiBold,
            Foreground = UiKit.PrimaryText, VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetColumn(bar, 1);
        grid.Children.Add(bar);
        Grid.SetColumn(value, 2);
        grid.Children.Add(value);
        return grid;
    }

    protected override async Task RefreshDataAsync(bool firstLoad)
    {
        var stamp = await FileStampAsync(Path.Combine(DataDir, "pet.json"));
        if (!firstLoad && stamp == _petStamp) return;
        var now = DateTimeOffset.UtcNow;
        var loaded = await new PetSaveStore(DataDir).LoadAsync(_registry, now);
        if (IsDisposed || !IsActive) return;
        _petStamp = await FileStampAsync(Path.Combine(DataDir, "pet.json"));
        if (loaded.State is not null && _registry.TryGet(loaded.State.SpeciesId, out var species))
        {
            var engine = new PetEngine(species, loaded.State);
            engine.Advance(now);
            _engine = engine;
            _species = species;
        }
        else if (_engine is null && _species is not null)
        {
            _engine = PetEngine.Start(_species, now);
        }
        _messageHoldUntil = default;
        UpdateUi(now, showDefaultMessage: true);
    }

    private void UpdateUi(DateTimeOffset now, bool showDefaultMessage)
    {
        if (_engine is null || _species is null) return;
        var state = _engine.State;
        _nameText.Text = state.Name;
        _conditionText.Text = $"Lv.{_engine.Level} · {_species.GetCondition(state).Label()}";
        _healthBar.Value = state.Health;
        _satietyBar.Value = state.Satiety;
        _moodBar.Value = state.Mood;
        _healthValue.Text = UiKit.RoundStat(state.Health).ToString("0");
        _satietyValue.Text = UiKit.RoundStat(state.Satiety).ToString("0");
        _moodValue.Text = UiKit.RoundStat(state.Mood).ToString("0");
        _xpBar.Maximum = _engine.ExperiencePerLevel;
        _xpBar.Value = _engine.ExperienceInLevel;
        _xpText.Text = $"成长经验 · {_engine.ExperienceInLevel} / {_engine.ExperiencePerLevel} XP";
        _coinText.Text = $"🪙 {state.Coins}";
        _buySnackText.Text = $"🛒 小鱼干 ×{state.SnackCount} · {_species.Rules.SnackPrice}🪙 补货";
        if (showDefaultMessage || now >= _messageHoldUntil)
        {
            _messageText.Foreground = UiKit.SecondaryText;
            _messageText.Text = _species.GetStatusMessage(state);
        }
    }

    private async Task PerformAsync(PetActionDefinition action)
    {
        if (_engine is null || _species is null || IsDisposed) return;
        var now = DateTimeOffset.UtcNow;
        var outcome = _engine.Perform(action.Id, now);
        UpdateUi(now, showDefaultMessage: false);
        if (outcome.Applied)
        {
            StartAnimation(action.Id);
            ShowFx(action, outcome);
            _messageText.Foreground = UiKit.PrimaryText;
            _messageText.Text = outcome.LeveledUp
                ? $"{outcome.Message} 升到 Lv.{outcome.NewLevel}「{_species.GetLevelTitle(outcome.NewLevel)}」啦！"
                : outcome.Message;
            _messageHoldUntil = now.AddSeconds(outcome.LeveledUp ? 6 : 5);
            try
            {
                await new PetSaveStore(DataDir).SaveAsync(outcome.State, CancellationToken.None);
                _petStamp = await FileStampAsync(Path.Combine(DataDir, "pet.json"));
            }
            catch
            {
                _messageText.Text = "状态暂时没保存成功，请稍后再试一次。";
                _messageHoldUntil = now.AddSeconds(5);
            }
        }
        else
        {
            StartRefusal();
            _messageText.Foreground = UiKit.PrimaryText;
            _messageText.Text = outcome.Message;
            _messageHoldUntil = now.AddSeconds(4.5);
        }
    }

    private async Task BuySnackAsync()
    {
        if (_engine is null || _species is null || IsDisposed) return;
        var now = DateTimeOffset.UtcNow;
        var outcome = _engine.BuySnack(now);
        UpdateUi(now, showDefaultMessage: false);
        _messageText.Foreground = UiKit.PrimaryText;
        _messageText.Text = outcome.Message;
        _messageHoldUntil = now.AddSeconds(4);
        if (!outcome.Applied)
        {
            StartRefusal();
            return;
        }
        StartAnimation("buy");
        _fxEmoji.Text = "🛒";
        _fxDelta.Text = "小鱼干 +1";
        _fxStart = _clockNow;
        _fxActive = true;
        try
        {
            await new PetSaveStore(DataDir).SaveAsync(outcome.State, CancellationToken.None);
            _petStamp = await FileStampAsync(Path.Combine(DataDir, "pet.json"));
        }
        catch
        {
            _messageText.Text = "状态暂时没保存成功，请稍后再试一次。";
            _messageHoldUntil = now.AddSeconds(5);
        }
    }

    private void ShowFx(PetActionDefinition action, PetActionOutcome outcome)
    {
        var d = outcome.AppliedDelta;
        string emoji = "✨", delta = "";
        switch (action.Id)
        {
            case "feed":
                emoji = "🐟"; delta = $"+{d.Satiety} 饱食";
                break;
            case "play":
                emoji = "🧶"; delta = $"+{d.Mood} 心情";
                break;
            case "pet":
                emoji = "💛"; delta = $"+{d.Mood} 心情";
                break;
            case "nap":
                emoji = "💤"; delta = $"+{d.Health} 生命";
                break;
            case "work":
                emoji = "🪙"; delta = $"+{action.CoinDelta} 金币";
                break;
        }
        if (outcome.LeveledUp) delta += $"  ·  Lv.{outcome.NewLevel}";
        _fxEmoji.Text = emoji;
        _fxDelta.Text = delta;
        _fxStart = _clockNow;
        _fxActive = true;
    }

    private void StartRefusal()
    {
        _mode = "nope";
        _modeUntil = _clockNow + 0.5;
    }

    private void StartAnimation(string actionId)
    {
        _mode = actionId.ToLowerInvariant() switch
        {
            "feed" => "eat",
            "play" => "play",
            "pet" => "pet",
            "nap" => "nap",
            "work" => "work",
            "buy" => "happy",
            _ => "happy"
        };
        _modeUntil = _clockNow + (_mode switch { "nap" => 4.2, "play" => 3.2, "pet" => 2.4, _ => 2.6 });
    }

    protected override void OnDeactivated() { _catArt.StopPose(); _fxPanel.Opacity=0; _fxActive=false; }

    protected override void OnWidgetTick(DateTimeOffset now, double seconds)
    {
        _clockNow = seconds;
        if (_engine is null || _species is null) return;
        if (seconds >= _nextStats) { _nextStats=seconds+1; _engine.Advance(now); UpdateUi(now, showDefaultMessage:false); }
        if (_mode != "idle" && seconds >= _modeUntil) _mode = "idle";

        var closed = _mode is not ("idle" or "nope");
        if (_mode == "idle")
        {
            var phase = seconds % 4.4;
            closed = phase > 4.08 && phase < 4.2;
        }
        _catArt.SetEyesClosed(_mode=="nap" || (CardDesign.Motion && closed));
        _catArt.SetBehaviour(_mode);
        if (!CardDesign.Motion && _fxActive) { _fxActive=false; _fxPanel.Opacity=0; }

        if (_fxActive)
        {
            var age = seconds - _fxStart;
            if (age < 0 || age > 1.6)
            {
                _fxActive = false;
                _fxPanel.Opacity = 0;
            }
            else
            {
                var p = age / 1.6;
                var eased = 1 - (1 - p) * (1 - p);
                _fxPanel.Opacity = Math.Pow(1 - p, 1.35);
                _fxTransform.TranslateY = -30 * eased;
                var intro = Math.Min(1, age / 0.16);
                var pop = 0.72 + 0.36 * (1 - Math.Pow(1 - intro, 3));
                _fxTransform.ScaleX = pop;
                _fxTransform.ScaleY = pop;
            }
        }
    }
}
