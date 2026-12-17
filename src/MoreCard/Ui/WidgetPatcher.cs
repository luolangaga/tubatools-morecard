using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using MoreCard.Core.Media;
using Windows.Foundation;
using Windows.Storage.Pickers;
using TubaWinUi3.PluginSdk;

namespace MoreCard.Ui;

/// <summary>
/// Turns ONLY MoreCard's three widget tiles into live mini cards using the SDK's fullTrust
/// host access surface. Nothing is changed on disk in the host and all other host widgets
/// are untouched. A compact face fills the whole tile; activating it invokes the host's own
/// Expand(id) overlay and swaps the generic description for this plugin's bigger face.
/// </summary>
internal sealed class WidgetPatcher : IDisposable
{
    private sealed record Binding(
        Grid Panel, FrameworkElement OriginalBody, WidgetFace View, string InstanceId,
        Grid? Header, List<UIElement> HeaderChildren, Button? Options, Border? Grip,
        Visibility OptionsVisibility, Visibility GripVisibility,
        Thickness GripMargin, double GripOpacity,
        Thickness CardPadding, Thickness CardBorder, CornerRadius CardCorner,
        RightTappedEventHandler? HeaderRightTapped);

    private sealed record ExpandedChrome(
        StackPanel Details, Grid Zoom, Grid? Header, Visibility HeaderVisibility,
        Thickness Padding, double RowSpacing, double ColumnSpacing,
        double DetailsSpacing, double DetailsWidth, double DetailsHeight,
        HorizontalAlignment DetailsHorizontal, VerticalAlignment DetailsVertical);

    private readonly IPluginHostAccess _host;
    private readonly string _dataDirectory;
    private readonly string _pluginId;
    private readonly DispatcherQueueTimer? _timer;
    private readonly Dictionary<Border, Binding> _bindings = [];
    private readonly HashSet<object> _restoredPages = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> _preparingPages = new(ReferenceEqualityComparer.Instance);
    private Type? _tileType;
    private bool _disposed;
    private bool _inTick;

    private static readonly (string Id, string Name)[] WidgetDefinitions =
    [
        ("image-card", "图片卡片"),
        ("video-card", "视频卡片"),
        ("pet-card", "马赛克小猫")
    ];

    public WidgetPatcher(IPluginHostAccess host, string dataDirectory, string pluginId)
    {
        _host = host;
        _dataDirectory = dataDirectory;
        _pluginId = pluginId.ToLowerInvariant();
        var queue = DispatcherQueue.GetForCurrentThread();
        if (queue is null) return;
        _timer = queue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(220);
        _timer.IsRepeating = true;
        _timer.Tick += OnTimerTick;
    }

    public void Start()
    {
        if (_disposed) return;
        DecorateAll();
        _timer?.Start();
    }

    private void OnTimerTick(DispatcherQueueTimer sender, object args)
    {
        if (_disposed || _inTick) return;
        _inTick = true;
        try { DecorateAll(); }
        catch { /* never let host UI polling surface a plugin exception */ }
        finally { _inTick = false; }
    }

    private void DecorateAll()
    {
        var alive = new HashSet<Border>();
        var activePages = new HashSet<object>(ReferenceEqualityComparer.Instance);
        try
        {
            if (_host.NavigationFrame is Frame frame && frame.Content is { } content)
                PreparePage(content, alive, activePages);
        }
        catch { /* host page or frame may be mid-navigation */ }

        try
        {
            var pageType = _host.GetType().Assembly.GetType("TubaWinUi3.Pages.ComputerPage", throwOnError: false);
            var windowsField = pageType?.GetField("WindowsById", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (windowsField?.GetValue(null) is IDictionary windows)
            {
                foreach (var value in windows.Values)
                {
                    if (value is not Window window) continue;
                    object? content;
                    try { content = window.Content; }
                    catch { continue; }
                    if (content is not null) PreparePage(content, alive, activePages);
                }
            }
        }
        catch { /* pinned window list is optional and may change on close */ }

        foreach (var card in _bindings.Keys.ToList())
            if (!alive.Contains(card)) Detach(card);
        _restoredPages.RemoveWhere(page => !activePages.Contains(page));
    }

    private static string Kind(string id) =>
        id.Length > 33 && id[^33] == '~' && Guid.TryParseExact(id.AsSpan(id.Length - 32), "N", out _)
            ? id[..^33] : id;

    private static string? WidgetKind(string id)
    {
        // Host tile ids are global: plugin:<package>:<local tool id>. Accept the local
        // id as well for older layout snapshots written by test builds.
        var bare = Kind(id);
        var colon = bare.LastIndexOf(':');
        if (colon >= 0) bare = bare[(colon + 1)..];
        return bare.ToLowerInvariant() switch
        {
            "image-card" => "image",
            "video-card" => "video",
            "pet-card" => "pet",
            _ => null
        };
    }

    private string GlobalId(string localId) => $"plugin:{_pluginId}:{localId}";

    /// <summary>
    /// Adds MoreCard's three descriptors to the live ComputerPage's own _plugins/_available
    /// collections. This is how they appear in "＋ 添加小组件" without calling RegisterTool:
    /// BuiltinToolRegistry and the 内置工具 page never receive a MoreCard tool.
    /// </summary>
    private void PreparePage(object page, HashSet<Border> alive, HashSet<object> activePages)
    {
        var type = page.GetType();
        if (!string.Equals(type.FullName, "TubaWinUi3.Pages.ComputerPage", StringComparison.Ordinal)) return;
        activePages.Add(page);

        var injected = EnsureDescriptors(page, type);
        var pin = type.GetField("_pin", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(page) as string;
        if (pin is not null)
        {
            if (WidgetKind(pin) is null) return;
            if (type.GetField("_positions", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(page) is IList pinnedPositions &&
                !ListHasId(pinnedPositions, pin))
            {
                pinnedPositions.Add(CreateTile(pin, 0, 0, 1, 1));
                RebuildBoard(page);
            }
            DecoratePage(page, alive);
            return;
        }

        if (injected || !_restoredPages.Contains(page))
        {
            _restoredPages.Add(page);
            _ = RestoreSavedWidgetsAsync(page);
        }
        DecoratePage(page, alive);
    }

    private bool EnsureDescriptors(object page, Type type)
    {
        var pluginsField = type.GetField("_plugins", BindingFlags.Instance | BindingFlags.NonPublic);
        var availableField = type.GetField("_available", BindingFlags.Instance | BindingFlags.NonPublic);
        if (pluginsField?.GetValue(page) is not IDictionary plugins ||
            availableField?.GetValue(page) is not IList available) return false;
        var injected = false;
        foreach (var (localId, name) in WidgetDefinitions)
        {
            var id = GlobalId(localId);
            if (!plugins.Contains(id))
            {
                var toolType = _host.GetType().Assembly.GetType("TubaWinUi3.Services.Plugins.PluginXamlTool", throwOnError: true)!;
                var ctor = toolType.GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                    .First(candidate => candidate.GetParameters().Length == 7);
                var definition = new PluginToolDefinition
                {
                    Id = localId, Name = name, Category = "小组件",
                    Description = "", Glyph = "\uE8B9", Tags = []
                };
                var tool = ctor.Invoke([_pluginId, definition, null, null, "", true, null]);
                plugins.Add(id, tool);
                injected = true;
            }
            if (!ListHasId(available, id))
            {
                available.Add(CreateTile(id, 0, 3, 1, 1));
                injected = true;
            }
        }
        return injected;
    }

    private object CreateTile(string id, int x, int y, int w, int h)
    {
        _tileType ??= _host.GetType().Assembly.GetType("TubaWinUi3.Services.ComputerTile", throwOnError: true)!;
        var ctor = _tileType.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .First(candidate => candidate.GetParameters().Length == 5);
        return ctor.Invoke([id, x, y, w, h]);
    }

    private static bool ListHasId(IList list, string id)
    {
        foreach (var item in list)
        {
            if (item is not null && string.Equals(item.GetType().GetProperty("Id")?.GetValue(item) as string, id, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private async Task RestoreSavedWidgetsAsync(object page)
    {
        if (!_preparingPages.Add(page)) return;
        try
        {
            var json = await _host.GetSettingAsync("Computer.Widgets", CancellationToken.None);
            if (string.IsNullOrWhiteSpace(json)) return;
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return;
            var type = page.GetType();
            var positionsField = type.GetField("_positions", BindingFlags.Instance | BindingFlags.NonPublic);
            if (positionsField?.GetValue(page) is not IList positions) return;
            var changed = false;
            foreach (var entry in document.RootElement.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object) continue;
                var id = entry.TryGetProperty("Id", out var idValue) ? idValue.GetString() : null;
                if (id is null || WidgetKind(id) is null || ListHasId(positions, id)) continue;
                int Int(string name, int fallback) =>
                    entry.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : fallback;
                positions.Add(CreateTile(id, Int("X", 0), Int("Y", 0), Math.Max(1, Int("W", 1)), Math.Max(1, Int("H", 1))));
                changed = true;
            }
            if (changed) RebuildBoard(page);
        }
        catch (Exception ex)
        {
            Diag("restore widgets failed: " + ex);
        }
        finally
        {
            _preparingPages.Remove(page);
        }
    }

    private void RebuildBoard(object page)
    {
        var method = page.GetType().GetMethod("BuildBoard", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        if (method is null) return;
        var args = method.GetParameters().Length == 1 ? new object?[] { true } : [];
        method.Invoke(page, args);
    }

    private void DecoratePage(object page, HashSet<Border> alive)
    {
        var type = page.GetType();
        if (!string.Equals(type.FullName, "TubaWinUi3.Pages.ComputerPage", StringComparison.Ordinal)) return;
        var tilesField = type.GetField("_tiles", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        if (tilesField?.GetValue(page) is not IDictionary tiles) return;
        foreach (DictionaryEntry entry in tiles)
        {
            if (entry.Key is not string id || entry.Value is not Border card) continue;
            var kind = WidgetKind(id);
            if (kind is null) continue;
            alive.Add(card);
            if (_bindings.ContainsKey(card)) continue;
            TryBind(page, id, kind, card);
        }
    }

    private void TryBind(object page, string id, string kind, Border card)
    {
        if (card.Child is not Grid panel) return;
        FrameworkElement? originalBody = null;
        Grid? header = null;
        Button? options = null;
        Border? grip = null;
        foreach (var child in panel.Children)
        {
            if (child is not FrameworkElement element) continue;
            if (Grid.GetRow(element) == 0)
            {
                if (element is Grid g && header is null) header = g;
                else if (element is Button b && options is null) options = b;
            }
            else if (Grid.GetRow(element) == 1)
            {
                if (element is Border border && border.Child is TextBlock { Text: "◢" }) grip = border;
                else originalBody ??= element;
            }
        }
        if (originalBody is null || originalBody is WidgetFace) return;

        var pageRef = page;
        var instanceId = id;
        Func<Task> activate = () =>
        {
            ExpandCard(pageRef, instanceId, kind);
            return Task.CompletedTask;
        };
        WidgetFace view = kind switch
        {
            "image" => new ImageWidgetView(_dataDirectory, activate),
            "video" => new VideoWidgetView(_dataDirectory, activate),
            _ => new PetWidgetView(_dataDirectory, activate)
        };
        view.HorizontalAlignment = HorizontalAlignment.Stretch;
        view.VerticalAlignment = VerticalAlignment.Stretch;

        var headerChildren = header?.Children.ToList() ?? [];
        var oldOptionsVisibility = options?.Visibility ?? Visibility.Visible;
        var oldGripVisibility = grip?.Visibility ?? Visibility.Visible;
        var oldGripMargin = grip?.Margin ?? new Thickness(0, 0, -14, -11);
        var oldGripOpacity = grip?.Opacity ?? 0.45;
        var oldCardPadding = card.Padding;
        var oldCardBorder = card.BorderThickness;
        var oldCardCorner = card.CornerRadius;

        // Full-bleed. The host's transparent header grid remains on top (without its text
        // children) so drag, tap-to-expand and right-click pin/remove keep working.
        if (header is not null) header.Children.Clear();
        if (options is not null) options.Visibility = Visibility.Collapsed;
        // Keep the host's transparent resize grip on top: it is the only visible affordance
        // left on an otherwise full-bleed card and enables resizing pinned desktop widgets.
        if (grip is not null)
        {
            grip.Margin = new Thickness(0, 0, 4, 4);
            grip.Opacity = 0.72;
        }
        originalBody.Visibility = Visibility.Collapsed;
        card.Padding = new Thickness(0);
        card.BorderThickness = new Thickness(0);
        card.CornerRadius = new CornerRadius(20);
        Grid.SetRow(view, 0);
        Grid.SetRowSpan(view, 2);
        panel.Children.Insert(0, view);
        async void ShowMenu(object sender, RightTappedRoutedEventArgs e)
        {
            e.Handled = true;
            try { await ShowWidgetMenuAsync(view, e.GetPosition(view), pageRef, instanceId, kind); }
            catch (Exception ex) { Diag("menu failed: " + ex); }
        }
        RightTappedEventHandler viewMenu = ShowMenu;
        view.RightTapped += viewMenu;
        RightTappedEventHandler? headerMenu = null;
        if (header is not null)
        {
            headerMenu = async (_, e) =>
            {
                e.Handled = true;
                try { await ShowWidgetMenuAsync(header, e.GetPosition(header), pageRef, instanceId, kind); }
                catch (Exception ex) { Diag("header menu failed: " + ex); }
            };
            header.RightTapped += headerMenu;
        }
        _bindings[card] = new Binding(panel, originalBody, view, id, header, headerChildren,
            options, grip, oldOptionsVisibility, oldGripVisibility, oldGripMargin, oldGripOpacity,
            oldCardPadding, oldCardBorder, oldCardCorner,
            headerMenu);
    }

    /// <summary>
    /// The host creates a new flyout inside its own click handler, so there is no menu instance
    /// to append to. Intercepting RightTapped on this plugin's own card lets us show the
    /// equivalent menu with MoreCard's configuration entries first and the host's core pin/remove
    /// actions below them. Other host widgets keep the host's stock menu untouched.
    /// </summary>
    private async Task ShowWidgetMenuAsync(FrameworkElement anchor, Point position, object page, string id, string kind)
    {
        var menu = new MenuFlyout();
        MediaLibraryStore? store = null;
        MediaLibraryState? state = null;
        var isImage = kind == "image";
        var isVideo = kind == "video";
        var kindOfMedia = isImage ? MediaKind.Image : MediaKind.Video;

        if (isImage || isVideo)
        {
            store = new MediaLibraryStore(_dataDirectory);
            try { state = await store.LoadAsync(); }
            catch (Exception ex) { Diag("menu load library failed: " + ex.Message); }
            if (state is null) store = null;

            var import = new MenuFlyoutItem { Text = isImage ? "导入图片 / GIF（可多选）…" : "导入视频…" };
            UiKit.SetAutomationId(import, isImage ? "MenuImportImage" : "MenuImportVideo");
            import.Click += async (_, _) =>
            {
                try { await ImportFromPickerAsync(store ?? new MediaLibraryStore(_dataDirectory), kindOfMedia, anchor); }
                catch (Exception ex) { await ShowMenuErrorAsync(anchor, ex.Message); }
            };
            menu.Items.Add(import);

            var items = state?.Items.Where(i => i.Kind == kindOfMedia).ToList() ?? [];
            if (items.Count > 0 && store is not null)
            {
                var choose = new MenuFlyoutSubItem { Text = isImage ? "从这张开始轮播" : "选择已有视频" };
                var selectedId = state!.SelectedId(kindOfMedia);
                foreach (var item in items)
                {
                    var media = item;
                    var entry = new MenuFlyoutItem { Text = (media.Id == selectedId ? "✓ " : "   ") + media.Title };
                    UiKit.SetAutomationId(entry, "MenuChoose_" + media.Id);
                    entry.Click += async (_, _) =>
                    {
                        try { await store.SelectAsync(kindOfMedia, media.Id); }
                        catch (Exception ex) { await ShowMenuErrorAsync(anchor, ex.Message); }
                    };
                    choose.Items.Add(entry);
                }
                menu.Items.Add(choose);
            }
            menu.Items.Add(new MenuFlyoutSeparator());
        }

        var pinned = IsPinned(id, page.GetType());
        var pin = new MenuFlyoutItem { Text = pinned ? "取消固定到桌面" : "固定到桌面" };
        UiKit.SetAutomationId(pin, "MenuTogglePin");
        pin.Click += (_, _) =>
        {
            try { TogglePin(page, id); }
            catch (Exception ex) { Diag("pin failed: " + ex); }
        };
        menu.Items.Add(pin);
        var remove = new MenuFlyoutItem { Text = "移除这张小组件" };
        UiKit.SetAutomationId(remove, "MenuRemoveWidget");
        remove.Click += (_, _) =>
        {
            try { RemoveWidget(page, id); }
            catch (Exception ex) { Diag("remove failed: " + ex); }
        };
        menu.Items.Add(remove);
        menu.ShowAt(anchor, position);
    }

    private async Task ImportFromPickerAsync(MediaLibraryStore store, MediaKind kind, FrameworkElement anchor)
    {
        var picker = new FileOpenPicker
        {
            SuggestedStartLocation = kind == MediaKind.Image ? PickerLocationId.PicturesLibrary : PickerLocationId.VideosLibrary,
            ViewMode = PickerViewMode.Thumbnail
        };
        if (kind == MediaKind.Image)
        {
            foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif" }) picker.FileTypeFilter.Add(ext);
        }
        else
        {
            foreach (var ext in new[] { ".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv", ".webm" }) picker.FileTypeFilter.Add(ext);
        }
        var hwnd = GetForegroundWindow();
        if (hwnd == 0 && _host.MainWindow is Window main)
            hwnd = WinRT.Interop.WindowNative.GetWindowHandle(main);
        if (hwnd != 0) WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
        if (kind == MediaKind.Image)
        {
            var files = await picker.PickMultipleFilesAsync();
            if (files is null || files.Count == 0) return;
            foreach (var picked in files)
                await store.ImportAsync(picked.Path, kind, CancellationToken.None);
            return;
        }
        var file = await picker.PickSingleFileAsync();
        if (file is null) return;
        await store.ImportAsync(file.Path, kind, CancellationToken.None);
    }

    private async Task ShowMenuErrorAsync(FrameworkElement anchor, string message)
    {
        try
        {
            if (anchor.XamlRoot is null) return;
            var dialog = new ContentDialog
            {
                Title = "卡片配置没有完成",
                Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 },
                CloseButtonText = "关闭",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = anchor.XamlRoot
            };
            await dialog.ShowAsync();
        }
        catch { Diag("error dialog failed: " + message); }
    }

    private bool IsPinned(string id, Type pageType)
    {
        var field = pageType.GetField("WindowsById", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        return field?.GetValue(null) is IDictionary windows && windows.Contains(id);
    }

    private void TogglePin(object page, string id)
    {
        var type = page.GetType();
        var field = type.GetField("WindowsById", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (field?.GetValue(null) is not IDictionary windows) return;
        if (windows.Contains(id))
        {
            if (windows[id] is Window pinned) pinned.Close();
            return;
        }
        double width = 288, height = 202;
        if (type.GetField("_tiles", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(page) is IDictionary tiles &&
            tiles[id] is FrameworkElement tile && tile.Width > 0 && tile.Height > 0)
        {
            width = tile.Width;
            height = tile.Height;
        }
        var pin = type.GetMethod("Pin", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        pin?.Invoke(null, [id, width, height]);
        type.GetMethod("SavePins", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)?.Invoke(null, null);
    }

    private void RemoveWidget(object page, string id)
    {
        var type = page.GetType();
        if (type.GetField("_positions", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(page) is IList positions)
        {
            for (var i = positions.Count - 1; i >= 0; i--)
            {
                if (positions[i]?.GetType().GetProperty("Id")?.GetValue(positions[i]) as string == id)
                    positions.RemoveAt(i);
            }
        }
        type.GetMethod("SaveBoard", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.Invoke(page, null);
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    private void ExpandCard(object page, string id, string kind)
    {
        ExpandedChrome? chrome = null;
        try
        {
            var type = page.GetType();
            chrome = PrepareExpandedChrome(page, type);
            if (chrome is null) return;
            var expand = type.GetMethod("Expand", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (expand is null) { RestoreChrome(chrome); return; }
            var args = expand.GetParameters().Length == 1 ? new object?[] { id } : new object?[] { id, null };
            expand.Invoke(page, args);
            var expanded = type.GetField("_expanded", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(page) as string;
            if (!string.Equals(expanded, id, StringComparison.Ordinal))
            {
                RestoreChrome(chrome);
                return;
            }
            InstallExpanded(page, type, kind, chrome);
        }
        catch (Exception ex)
        {
            Diag("ExpandCard failed: " + ex);
            if (chrome is not null) RestoreChrome(chrome);
        }
    }

    private void Diag(string message)
    {
        try
        {
            File.AppendAllText(Path.Combine(_dataDirectory, "widget-diag.log"),
                $"{DateTime.Now:HH:mm:ss.fff} {message}\r\n");
        }
        catch { }
    }

    /// <summary>
    /// Apply the full-bleed overlay chrome BEFORE the host starts AnimateZoom. Its animation then
    /// measures the same final geometry our big face uses, instead of animating a header layout
    /// that we would otherwise remove a frame later.
    /// </summary>
    private ExpandedChrome? PrepareExpandedChrome(object page, Type type)
    {
        if (type.GetField("Details", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(page) is not StackPanel details)
        { Diag("Details not found"); return null; }
        if (type.GetField("Zoom", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(page) is not Grid zoom)
        { Diag("Zoom not found"); return null; }

        var header = zoom.Children.OfType<Grid>().FirstOrDefault(child => Grid.GetRow(child) == 0);
        var oldHeaderVisibility = header?.Visibility ?? Visibility.Visible;
        var chrome = new ExpandedChrome(details, zoom, header, oldHeaderVisibility,
            zoom.Padding, zoom.RowSpacing, zoom.ColumnSpacing, details.Spacing,
            details.Width, details.Height, details.HorizontalAlignment, details.VerticalAlignment);
        if (header is not null) header.Visibility = Visibility.Collapsed;
        zoom.Padding = new Thickness(0);
        zoom.RowSpacing = 0;
        zoom.ColumnSpacing = 0;
        return chrome;
    }

    private static void RestoreChrome(ExpandedChrome chrome)
    {
        if (chrome.Header is not null) chrome.Header.Visibility = chrome.HeaderVisibility;
        chrome.Zoom.Padding = chrome.Padding;
        chrome.Zoom.RowSpacing = chrome.RowSpacing;
        chrome.Zoom.ColumnSpacing = chrome.ColumnSpacing;
        chrome.Details.Spacing = chrome.DetailsSpacing;
        chrome.Details.Width = chrome.DetailsWidth;
        chrome.Details.Height = chrome.DetailsHeight;
        chrome.Details.HorizontalAlignment = chrome.DetailsHorizontal;
        chrome.Details.VerticalAlignment = chrome.DetailsVertical;
    }

    /// <summary>
    /// After the host's Expand() has populated the hidden overlay, swap only its Details content
    /// for the bigger live face. Closing via outside click/Esc still goes through the host.
    /// </summary>
    private void InstallExpanded(object page, Type type, string kind, ExpandedChrome chrome)
    {
        var details = chrome.Details;
        var zoom = chrome.Zoom;
        details.Spacing = 0;
        details.HorizontalAlignment = HorizontalAlignment.Stretch;
        details.VerticalAlignment = VerticalAlignment.Stretch;
        details.Children.Clear();

        WidgetFace big = kind switch
        {
            "image" => new ImageWidgetView(_dataDirectory, () => Task.CompletedTask, expanded: true),
            "video" => new VideoWidgetView(_dataDirectory, () => Task.CompletedTask, expanded: true),
            _ => new PetBigWidgetView(_dataDirectory, () => Task.CompletedTask)
        };
        double width = double.IsNaN(zoom.Width) || zoom.Width <= 0 ? 640 : zoom.Width;
        double height = double.IsNaN(zoom.Height) || zoom.Height <= 0 ? 328 : zoom.Height;
        details.Width = width;
        details.Height = height;
        big.Width = width;
        big.Height = height;
        big.HorizontalAlignment = HorizontalAlignment.Stretch;
        big.VerticalAlignment = VerticalAlignment.Stretch;
        details.Children.Add(big);

        SizeChangedEventHandler resize = (_, e) =>
        {
            if (e.NewSize.Width <= 0 || e.NewSize.Height <= 0) return;
            big.Width = e.NewSize.Width;
            big.Height = e.NewSize.Height;
            details.Width = e.NewSize.Width;
            details.Height = e.NewSize.Height;
        };
        zoom.SizeChanged += resize;

        var restored = false;
        void Restore()
        {
            if (restored) return;
            restored = true;
            zoom.SizeChanged -= resize;
            RestoreChrome(chrome);
        }
        big.Unloaded += (_, _) => Restore();
    }

    private void Detach(Border card)
    {
        if (!_bindings.Remove(card, out var binding)) return;
        try { binding.Panel.Children.Remove(binding.View); } catch { }
        try { binding.OriginalBody.Visibility = Visibility.Visible; } catch { }
        try
        {
            if (binding.Header is not null)
            {
                if (binding.HeaderRightTapped is not null) binding.Header.RightTapped -= binding.HeaderRightTapped;
                binding.Header.Children.Clear();
                foreach (var child in binding.HeaderChildren) binding.Header.Children.Add(child);
            }
        }
        catch { }
        try { if (binding.Options is not null) binding.Options.Visibility = binding.OptionsVisibility; } catch { }
        try
        {
            if (binding.Grip is not null)
            {
                binding.Grip.Visibility = binding.GripVisibility;
                binding.Grip.Margin = binding.GripMargin;
                binding.Grip.Opacity = binding.GripOpacity;
            }
        }
        catch { }
        try
        {
            card.Padding = binding.CardPadding;
            card.BorderThickness = binding.CardBorder;
            card.CornerRadius = binding.CardCorner;
        }
        catch { }
        try { binding.View.Dispose(); } catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_timer is not null)
        {
            _timer.Stop();
            _timer.Tick -= OnTimerTick;
        }
        foreach (var card in _bindings.Keys.ToList()) Detach(card);
    }
}
