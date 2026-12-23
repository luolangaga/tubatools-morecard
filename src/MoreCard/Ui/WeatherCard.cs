using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using MoreCard.Core.Storage;
using MoreCard.Core.Weather;
using Windows.Devices.Geolocation;
using Windows.Foundation;
using Windows.UI.ViewManagement;

namespace MoreCard.Ui;

internal sealed class WeatherCard : EverydayCard
{
    private sealed record SavedCities(WeatherPlace[] Cities, int Selected, bool LocationAttempted = false);
    private sealed record Sample(WeatherReading Reading, DateTimeOffset Fetched);
    private sealed record Panel(Grid Root, CompositeTransform Transform, Viewbox Artwork, TextBlock City, TextBlock Temperature, TextBlock Summary);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static readonly WeatherService Service = new(Http);
    private static readonly SemaphoreSlim SaveGate = new(1);
    private readonly string _settings, _oldSettings;
    private readonly Grid _deck = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private readonly TextBlock _detail = Label("", 12, secondary: true);
    private readonly TextBlock _searchStatus = Label("", 12, secondary: true);
    private CancellationTokenSource? _searchRequest;
    private readonly TextBlock _pager = Label("", 11, secondary: true);
    private readonly StackPanel _pagerLine = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly Button _previous = ActionButton("‹", "MoreCardWeatherPrevious", "上一个城市");
    private readonly Button _next = ActionButton("›", "MoreCardWeatherNext", "下一个城市");
    private readonly ComboBox? _resultBox;
    private ComboBox _choices => _resultBox!; // Expanded editor only.
    private readonly Dictionary<WeatherPlace, Sample> _cache = new();
    private readonly List<WeatherPlace> _cities = [];
    private readonly Action _expand;
    private Panel _front;
    private int _index = -1, _revision, _motionVersion;
    private CancellationTokenSource? _lifetime;
    private DateTimeOffset _refreshAt, _blockTap;
    private Storyboard? _story;
    private uint? _pointer;
    private double _x, _y, _drag, _contentWidth = 240;
    private bool _tracking, _locating, _initialized, _animateDrag, _locationAttempted;

    public WeatherCard(string path, bool expanded, Action expand) : base(path, expanded, "天气", "\uE753", 5)
    {
        _expand = expand;
        _settings = Path.Combine(path, "weather-cities.json");
        _oldSettings = Path.Combine(path, "weather-city.json");
        var clip = new RectangleGeometry();
        _deck.Clip = clip;
        _deck.SizeChanged += (_, e) => clip.Rect = new Rect(0, 0, e.NewSize.Width, e.NewSize.Height);
        _front = MakePanel(null);
        _deck.Children.Add(_front.Root);
        _deck.PointerPressed += Begin;
        _deck.PointerMoved += Move;
        _deck.PointerReleased += End;
        _deck.PointerCanceled += (_, e) => CancelDrag(e);
        _deck.PointerCaptureLost += (_, e) => CancelDrag(e);
        if (!expanded)
            _deck.Tapped += (_, e) => { e.Handled = true; if (DateTimeOffset.UtcNow >= _blockTap) _expand(); };
        _pagerLine.HorizontalAlignment = expanded ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        foreach (var button in new[] { _previous, _next })
        {
            button.Style = UiKit.ResourceStyle("SubtleButtonStyle") ?? button.Style;
            button.MinHeight = 24;
            button.Height = 25;
            button.Padding = new Thickness(5, 0, 5, 0);
        }
        _previous.Content = new FontIcon { Glyph="\uE76B", FontSize=12 };
        _next.Content = new FontIcon { Glyph="\uE76C", FontSize=12 };
        _pagerLine.Children.Add(_previous);
        _pagerLine.Children.Add(_pager);
        _pagerLine.Children.Add(_next);
        _previous.Click += (_, _) => _ = CycleAsync(-1, 0);
        _next.Click += (_, _) => _ = CycleAsync(1, 0);
        UpdatePager();

        if (!expanded)
        {
            Body.Spacing = 2;
            Body.Children.Add(_deck);
            Body.Children.Add(_pagerLine);
            return;
        }

        _resultBox = new ComboBox { PlaceholderText = "选择搜索结果", DisplayMemberPath = nameof(WeatherPlace.DisplayName) };
        var forecast = new StackPanel { Spacing = 5 };
        forecast.Children.Add(_deck);
        forecast.Children.Add(_pagerLine);
        AllowTwoLines(_detail);
        forecast.Children.Add(_detail);
        Body.Children.Add(Surface(forecast, 13));

        var management = new StackPanel { Spacing = 9 };
        management.Children.Add(CardBrand.Leading(Label("地点管理", 15, true),"weather-card",26));
        var input = new TextBox { PlaceholderText = "输入城市名", MaxLength = 80, MinWidth = 0 };
        UiKit.SetAutomationId(input, "MoreCardWeatherCity");
        var search = ActionButton("搜索", "MoreCardWeatherSearch");
        var locate = ActionButton("自动识别", "MoreCardWeatherLocate");
        var remove = ActionButton("移除城市", "MoreCardWeatherRemove");
        var toolbar = Columns(6);
        toolbar.ColumnDefinitions.Add(FillColumn());
        toolbar.ColumnDefinitions.Add(AutoColumn());
        toolbar.Children.Add(input);
        Grid.SetColumn(search, 1);
        toolbar.Children.Add(search);
        management.Children.Add(toolbar);
        _choices.Visibility = Visibility.Collapsed;
        _choices.HorizontalAlignment = HorizontalAlignment.Stretch;
        UiKit.SetAutomationId(_choices, "MoreCardWeatherResults");
        management.Children.Add(_choices);
        _searchStatus.TextWrapping = TextWrapping.Wrap;
        _searchStatus.TextTrimming = TextTrimming.None;
        _searchStatus.Visibility = Visibility.Collapsed;
        management.Children.Add(_searchStatus);
        var buttons = Columns(6);
        buttons.ColumnDefinitions.Add(FillColumn());
        buttons.ColumnDefinitions.Add(FillColumn());
        foreach (var button in new[] { locate, remove })
        {
            button.Style = UiKit.ResourceStyle("SubtleButtonStyle") ?? button.Style;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.MinWidth = 0;
            button.Padding = new Thickness(4, 1, 4, 1);
        }
        buttons.Children.Add(locate);
        Grid.SetColumn(remove, 1);
        buttons.Children.Add(remove);
        management.Children.Add(buttons);
        var notice = Label("天气来源：Open-Meteo。自动识别需 Windows 授权，只查询约略位置。", 11, secondary: true);
        notice.TextWrapping = TextWrapping.Wrap;
        notice.TextTrimming = TextTrimming.None;
        management.Children.Add(notice);
        Body.Children.Add(Surface(management, 11));

        input.TextChanged += (_, _) => ClearSearch();
        search.Click += async (_, _) => await SearchAsync(input.Text);
        locate.Click += async (_, _) => await LocateAsync();
        remove.Click += async (_, _) =>
        {
            if (!_initialized || _index < 0 || _index >= _cities.Count) return;
            _cache.Remove(_cities[_index]);
            _cities.RemoveAt(_index);
            await SelectAsync(_cities.Count == 0 ? -1 : Math.Min(_index, _cities.Count - 1), 0, 0, true);
        };
        input.KeyDown += async (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; await SearchAsync(input.Text); } };
        _choices.SelectionChanged += async (_, _) =>
        {
            if (_choices.SelectedItem is not WeatherPlace place) return;
            _choices.SelectedIndex = -1;
            _choices.Visibility = Visibility.Collapsed;
            ClearSearch();
            await AddAsync(place);
        };
    }

    protected override void AdaptWidth(double width)
    {
        _contentWidth = width;
        ResizeArtwork(_front);
    }

    private void ResizeArtwork(Panel panel)
    {
        // Reserve at least about 6 Chinese characters at the minimum normal tile width.
        var side = ExpandedMode ? Math.Clamp(_contentWidth * .34, 42, 156) : Math.Clamp(_contentWidth * .33, 30, 91);
        if(!ExpandedMode){
            panel.City.MaxLines=Pocket?1:2;
            panel.City.FontSize=Pocket?14:16;
            panel.Temperature.FontSize=Pocket?(_contentWidth<124?20:24):31;
            // A dense multi-city face keeps the city switcher; details are still available on tap.
            panel.Summary.Visibility=Pocket && _cities.Count>1 ? Visibility.Collapsed:Visibility.Visible;
            ToolTipService.SetToolTip(panel.City,panel.City.Text);
        }
        panel.Artwork.Width = side;
        panel.Artwork.Height = side * .8;
    }

    private WeatherPlace? Current => _index >= 0 && _index < _cities.Count ? _cities[_index] : null;

    protected override void OnActivated()
    {
        _lifetime = new CancellationTokenSource();
        _initialized = false;
        _refreshAt = DateTimeOffset.MinValue;
    }

    protected override void OnDeactivated()
    {
        base.OnDeactivated();
        ++_revision;
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = null;
        _pointer = null;
        ClearSearch();
        _tracking = _locating = false;
        _drag = 0;
        _deck.ReleasePointerCaptures();
        StopMotion();
    }

    protected override async Task RefreshDataAsync(bool firstLoad)
    {
        if (_lifetime is not { } lifetime || DateTimeOffset.UtcNow < _refreshAt) return;
        var ct = lifetime.Token;
        var rev = _revision;
        if (!_initialized)
        {
            var saved = await AtomicJsonFile.ReadAsync<SavedCities>(_settings, ct);
            var legacy = saved is null ? await AtomicJsonFile.ReadAsync<WeatherPlace>(_oldSettings, ct) : null;
            if (!Valid(rev, ct)) return;
            _cities.Clear();
            if (saved?.Cities is { } cities) _cities.AddRange(cities.OfType<WeatherPlace>().Take(12));
            else if (legacy is not null) _cities.Add(legacy);
            _locationAttempted = saved?.LocationAttempted ?? _cities.Count > 0;
            var upgradeAt = _cities.FindIndex(p => p.Name == "当前位置" && p.Region == "自动识别");
            if (upgradeAt >= 0)
            {
                var legacyPosition = _cities[upgradeAt];
                var city = await NearbyCity.ResolveAsync(legacyPosition.Latitude, legacyPosition.Longitude);
                if (!Valid(rev, ct)) return;
                if (city is not null) _cities[upgradeAt] = legacyPosition with { Name = city };
            }
            _initialized = true;
            await SelectAsync(_cities.Count == 0 ? -1 : Math.Clamp(saved?.Selected ?? 0, 0, _cities.Count - 1), 0, 0, upgradeAt >= 0);
            if (!_locationAttempted && _cities.Count == 0 && IsActive && !ct.IsCancellationRequested)
                await LocateAsync();
        }
        else if (Current is { } place) await ReadAsync(place, rev, ct);
    }

    private bool Valid(int rev, CancellationToken ct) => IsActive && !IsDisposed && rev == _revision && !ct.IsCancellationRequested;

    private async Task LocateAsync()
    {
        if (_locating || !_initialized || _lifetime is not { } lifetime) return;
        var ct = lifetime.Token;
        _locating = true;
        _locationAttempted = true;
        _front.Summary.Text = "正在识别城市…";
        _detail.Text = "正在向 Windows 请求约略位置…";
        var saved = await StoreAsync(_revision);
        if (!IsActive || ct.IsCancellationRequested) return;
        try
        {
            if (await Geolocator.RequestAccessAsync() != GeolocationAccessStatus.Allowed)
            {
                if (IsActive && !ct.IsCancellationRequested)
                {
                    _front.Summary.Text = "定位未授权，点开选城市";
                    _detail.Text = "未获得定位权限，可手动搜索城市";
                }
                return;
            }
            if (ct.IsCancellationRequested) return;
            var locator = new Geolocator { DesiredAccuracy = PositionAccuracy.Default };
            var point = await locator.GetGeopositionAsync(TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(12));
            if (!IsActive || ct.IsCancellationRequested) return;
            var coordinate = point.Coordinate.Point.Position;
            var city = point.CivicAddress?.City;
            if (string.IsNullOrWhiteSpace(city))
                city = await NearbyCity.ResolveAsync(coordinate.Latitude, coordinate.Longitude);
            if (!IsActive || ct.IsCancellationRequested) return;
            // Keep just approximate coordinates; no IP lookup or background geolocation.
            var place = new WeatherPlace(string.IsNullOrWhiteSpace(city) ? "附近未匹配到城市" : city, "自动识别",
                Math.Round(coordinate.Latitude, 2), Math.Round(coordinate.Longitude, 2));
            await AddAsync(place);
        }
        catch
        {
            if (IsActive && !ct.IsCancellationRequested)
            {
                _front.Summary.Text = "暂时无法定位，点开选城市";
                _detail.Text = "Windows 暂未提供位置，可手动搜索城市";
            }
        }
        finally { if (!ct.IsCancellationRequested) _locating = false; }
    }

    private async Task AddAsync(WeatherPlace place)
    {
        if (!_initialized || !IsActive) return;
        var index = place.Region == "自动识别"
            ? _cities.FindIndex(p => p.Region == "自动识别")
            : _cities.FindIndex(p => Math.Abs(p.Latitude - place.Latitude) < .001 && Math.Abs(p.Longitude - place.Longitude) < .001);
        if (index < 0)
        {
            if (_cities.Count >= 12) { _detail.Text = "最多保存 12 个城市，请先移除一个"; return; }
            _cities.Add(place);
            index = _cities.Count - 1;
        }
        else if (_cities[index] != place)
        {
            _cache.Remove(_cities[index]);
            _cities[index] = place;
        }
        await SelectAsync(index, index < _index ? -1 : 1, 0, true);
    }

    private Task CycleAsync(int direction, double start)
    {
        if (!_initialized || _cities.Count < 2 || _story is not null) return Task.CompletedTask;
        return SelectAsync((_index + direction + _cities.Count) % _cities.Count, direction, start, true);
    }

    private async Task SelectAsync(int index, int direction, double start, bool save)
    {
        if (_lifetime is not { } lifetime || !IsActive) return;
        var ct = lifetime.Token;
        var rev = ++_revision;
        _index = index;
        var place = Current;
        Transition(MakePanel(place), direction, start);
        UpdatePager();
        Render(place, _front);
        _refreshAt = DateTimeOffset.MaxValue;
        if (save && !await StoreAsync(rev) && Valid(rev, ct)) _detail.Text = "城市列表暂未保存";
        if (!Valid(rev, ct) || place is null) return;
        if (_cache.TryGetValue(place, out var found) && DateTimeOffset.UtcNow - found.Fetched < TimeSpan.FromMinutes(15))
        {
            _refreshAt = found.Fetched.AddMinutes(15);
            return;
        }
        await ReadAsync(place, rev, ct);
    }

    private async Task<bool> StoreAsync(int rev)
    {
        await SaveGate.WaitAsync();
        try
        {
            if (rev != _revision) return false;
            await AtomicJsonFile.WriteAsync(_settings, new SavedCities(_cities.ToArray(), _index, _locationAttempted));
            return true;
        }
        catch { return false; }
        finally { SaveGate.Release(); }
    }

    private void UpdatePager()
    {
        _pagerLine.Visibility = _cities.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if(Pocket)ResizeArtwork(_front);
        _pager.Text = _index >= 0 ? $"{_index + 1} / {_cities.Count}" : "";
    }

    private void ClearSearch()
    {
        _searchRequest?.Cancel();
        _searchRequest = null;
        if(_resultBox is null) return;
        _choices.IsDropDownOpen = false;
        _choices.ItemsSource = null;
        _choices.Visibility = Visibility.Collapsed;
        SetSearchStatus("");
    }

    private void SetSearchStatus(string text)
    {
        _searchStatus.Text = text;
        _searchStatus.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task SearchAsync(string city)
    {
        if (_lifetime is not { } lifetime) return;
        ClearSearch();
        if (city.Trim().Length < 2) { SetSearchStatus("请至少输入两个字符，例如北京或 Chengdu。"); return; }
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        _searchRequest = request;
        var ct = request.Token;
        SetSearchStatus("正在搜索城市…");
        try
        {
            var choices = await Service.FindAsync(city, ct);
            if (!IsActive || ct.IsCancellationRequested || _searchRequest != request) return;
            _choices.ItemsSource = choices;
            _choices.Visibility = choices.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            SetSearchStatus(choices.Count > 0 ? "选择一个结果即可添加。" : "没搜到。试试中英文城市名或拼音。");
            if (choices.Count > 0 && _choices.IsLoaded) _choices.IsDropDownOpen = true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception)
        {
            if (IsActive && !ct.IsCancellationRequested && _searchRequest == request)
                SetSearchStatus("本地没找到，在线搜索暂不可用。可试试附近较大的城市。");
        }
        finally { if (_searchRequest == request) _searchRequest = null; }
    }

    private async Task ReadAsync(WeatherPlace place, int rev, CancellationToken ct)
    {
        if (!Valid(rev, ct)) return;
        _refreshAt = DateTimeOffset.UtcNow.AddMinutes(15);
        try
        {
            var reading = await Service.GetAsync(place, ct);
            if (!Valid(rev, ct)) return;
            _cache[place] = new Sample(reading, DateTimeOffset.UtcNow);
            Render(place, _front);
        }
        catch
        {
            if (!Valid(rev, ct)) return;
            _front.Summary.Text = _cache.TryGetValue(place, out var last) ? $"{last.Reading.Description} · 上次读数" : "暂无法更新天气";
            _refreshAt = DateTimeOffset.UtcNow.AddMinutes(2);
        }
    }

    private Panel MakePanel(WeatherPlace? place)
    {
        var transform = new CompositeTransform();
        var root = Columns(6);
        root.RenderTransform = transform;
        root.RenderTransformOrigin = new Point(.5, .5);
        root.ColumnDefinitions.Add(FillColumn());
        root.ColumnDefinitions.Add(AutoColumn());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var readings = new StackPanel { Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
        var city = Label(place?.Name ?? "城市天气", ExpandedMode ? 20 : 16, true);
        AllowTwoLines(city);
        if (place is not null) UiKit.SetAutomationName(city, place.DisplayName);
        var value = Label("—°", ExpandedMode ? 45 : 31, true);
        var summary = Label(place is null ? "点开选择城市" : "正在更新", 12, secondary: true);
        if(ExpandedMode)
        {
            var locationLine=Columns(5); locationLine.ColumnDefinitions.Add(AutoColumn());locationLine.ColumnDefinitions.Add(FillColumn());
            locationLine.Children.Add(new FontIcon{Glyph="\uE707",FontSize=13,Foreground=UiKit.AccentText});Grid.SetColumn(city,1);locationLine.Children.Add(city);readings.Children.Add(locationLine);
        }
        else readings.Children.Add(city);
        readings.Children.Add(value);
        root.Children.Add(readings);
        Grid.SetRow(summary, 1);
        Grid.SetColumnSpan(summary, 2);
        root.Children.Add(summary);
        var art = new Viewbox { Child = CardBrand.Mark("weather-card",64), IsHitTestVisible = false };
        Grid.SetColumn(art, 1);
        root.Children.Add(art);
        var panel = new Panel(root, transform, art, city, value, summary);
        ResizeArtwork(panel);
        return panel;
    }

    private void Render(WeatherPlace? place, Panel panel)
    {
        if (place is not null && _cache.TryGetValue(place, out var sample))
        {
            var r = sample.Reading;
            panel.Temperature.Text = $"{r.Temperature:0}°";
            panel.Summary.Text = $"{r.Description}  ·  体感 {r.FeelsLike:0}°";
            var key = (r.Code,r.Day);
            if (!Equals(panel.Artwork.Tag,key)) {
                panel.Artwork.Tag = key;
                panel.Artwork.Child = CardArtwork.Weather(r.Code,r.Day);
                if (IsActive && panel.Artwork.IsLoaded) CardDesign.Enter(panel.Artwork,0);
            }
            _detail.Text = $"体感 {r.FeelsLike:0}°   风速 {r.Wind:0} km/h";
        }
        else _detail.Text = place is null ? "可先添加多个城市" : "正在查询天气…";
    }

    private void Begin(object sender, PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(_deck);
        if (_cities.Count < 2 || _pointer.HasValue || _story is not null || !p.IsInContact && !p.Properties.IsLeftButtonPressed) return;
        _pointer = e.Pointer.PointerId;
        _animateDrag = CardDesign.Motion;
        _x = p.Position.X;
        _y = p.Position.Y;
        _tracking = false;
        _drag = 0;
    }

    private void Move(object sender, PointerRoutedEventArgs e)
    {
        if (_pointer != e.Pointer.PointerId) return;
        var p = e.GetCurrentPoint(_deck);
        var dx = p.Position.X - _x;
        var dy = p.Position.Y - _y;
        if (!_tracking)
        {
            if (Math.Abs(dy) > 6 && Math.Abs(dy) >= Math.Abs(dx)) { _pointer = null; return; }
            if (Math.Abs(dx) < 4) return;
            _tracking = _deck.CapturePointer(e.Pointer);
            if (!_tracking) { _pointer = null; return; }
        }
        _drag = dx;
        if (_animateDrag)
            _front.Transform.TranslateX = Math.Clamp(dx, -_deck.ActualWidth, _deck.ActualWidth);
        e.Handled = true;
    }

    private void End(object sender, PointerRoutedEventArgs e)
    {
        if (_pointer != e.Pointer.PointerId) return;
        _pointer = null;
        if (!_tracking) return;
        _tracking = false;
        e.Handled = true;
        _blockTap = DateTimeOffset.UtcNow.AddMilliseconds(300);
        var offset = _drag;
        _drag = 0;
        _deck.ReleasePointerCapture(e.Pointer);
        if (Math.Abs(offset) >= Math.Clamp(_deck.ActualWidth * .18, 42, 90))
            _ = CycleAsync(offset < 0 ? 1 : -1, _front.Transform.TranslateX);
        else SnapBack();
    }

    private void CancelDrag(PointerRoutedEventArgs e)
    {
        if (_pointer != e.Pointer.PointerId) return;
        _pointer = null;
        _tracking = false;
        _drag = 0;
        SnapBack();
    }

    private void SnapBack()
    {
        var from = _front.Transform.TranslateX;
        if (!IsActive || !CardDesign.Motion || Math.Abs(from) < .1) { _front.Transform.TranslateX = 0; return; }
        var sb = new Storyboard();
        Animate(sb, _front.Root, "TranslateX", from, 0, 220, EasingMode.EaseOut);
        Run(sb);
    }

    private void Transition(Panel incoming, int direction, double start)
    {
        var outgoing = _front;
        StopMotion();
        _front = incoming;
        if (direction == 0 || !IsActive || !CardDesign.Motion || _deck.ActualWidth <= 0)
        {
            _deck.Children.Clear();
            _deck.Children.Add(incoming.Root);
            return;
        }

        var travel = Math.Max(96, _deck.ActualWidth * .72);
        _deck.Children.Add(incoming.Root);
        var sb = new Storyboard();
        const int ms = 640;
        Animate(sb, incoming.Root, "TranslateX", direction * travel, 0, ms, EasingMode.EaseOut);
        Animate(sb, incoming.Root, "ScaleX", .84, 1, ms, EasingMode.EaseOut);
        Animate(sb, incoming.Root, "ScaleY", .84, 1, ms, EasingMode.EaseOut);
        Animate(sb, incoming.Root, "Rotation", -6 * direction, 0, ms, EasingMode.EaseOut);
        Animate(sb, incoming.Root, "Opacity", 0, 1, ms, EasingMode.EaseOut);
        Animate(sb, outgoing.Root, "TranslateX", start, -direction * travel * .92, ms, EasingMode.EaseIn);
        Animate(sb, outgoing.Root, "ScaleX", 1, .82, ms, EasingMode.EaseIn);
        Animate(sb, outgoing.Root, "ScaleY", 1, .82, ms, EasingMode.EaseIn);
        Animate(sb, outgoing.Root, "Rotation", 0, 5.5 * direction, ms, EasingMode.EaseIn);
        Animate(sb, outgoing.Root, "Opacity", 1, 0, ms, EasingMode.EaseIn);
        Run(sb);
    }

    private void Run(Storyboard sb)
    {
        var version = ++_motionVersion;
        _story = sb;
        sb.Completed += (_, _) => { if (version == _motionVersion) StopMotion(); };
        try { sb.Begin(); }
        catch { StopMotion(); }
    }

    private void StopMotion()
    {
        ++_motionVersion;
        _story?.Stop();
        _story = null;
        if (_deck.Children.Count > 1)
        {
            foreach (var child in _deck.Children.Where(x => x != _front.Root).ToArray())
                _deck.Children.Remove(child);
        }
        _front.Transform.TranslateX = 0;
    }

    private static void Animate(Storyboard sb, UIElement target, string name, double from, double to, int ms, EasingMode mode)
    {
        var animation = new DoubleAnimation { From = from, To = to, Duration = new Duration(TimeSpan.FromMilliseconds(ms)),
            EasingFunction = new CubicEase { EasingMode = mode } };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, name == "Opacity" ? name : $"(UIElement.RenderTransform).(CompositeTransform.{name})");
        sb.Children.Add(animation);
    }
}
