using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MoreCard.Core.Media;
using Microsoft.Windows.Storage.Pickers;

namespace MoreCard.Ui;

internal sealed class WidgetMenu(string _dataDirectory)
{
    private static void Diag(string message) => System.Diagnostics.Debug.WriteLine(message);

    internal async Task PopulateAsync(FrameworkElement anchor, MenuFlyout menu, string kind)
    {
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
                catch (Exception ex) { await ShowMenuErrorAsync(anchor, "导入媒体", ex); }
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
                        catch (Exception ex) { await ShowMenuErrorAsync(anchor, "切换媒体", ex); }
                    };
                    choose.Items.Add(entry);
                }
                menu.Items.Add(choose);
            }
            if (isImage && store is not null && state is not null)
            {
                var interval = new MenuFlyoutSubItem { Text = $"轮播间隔：{state.ImageSlideSeconds:0.#} 秒" };
                UiKit.SetAutomationId(interval, "MenuImageInterval");
                foreach (var value in new[] { 2d, 3d, 4.5d, 6d, 10d, 15d, 30d })
                {
                    var seconds = value;
                    var choice = new MenuFlyoutItem
                    {
                        Text = (Math.Abs(state.ImageSlideSeconds - seconds) < 0.01 ? "✓ " : "   ") + $"{seconds:0.#} 秒"
                    };
                    UiKit.SetAutomationId(choice, $"MenuImageInterval_{seconds:0.#}");
                    choice.Click += async (_, _) =>
                    {
                        try { await store.SetImageSlideSecondsAsync(seconds); }
                        catch (Exception ex) { await ShowMenuErrorAsync(anchor, "设置轮播间隔", ex); }
                    };
                    interval.Items.Add(choice);
                }
                menu.Items.Add(interval);

                if (items.Count > 0)
                {
                    var deleteMenu = new MenuFlyoutSubItem { Text = "删除轮播图片" };
                    UiKit.SetAutomationId(deleteMenu, "MenuDeleteImage");
                    foreach (var item in items)
                    {
                        var media = item;
                        var entry = new MenuFlyoutItem { Text = "删除：" + media.Title };
                        UiKit.SetAutomationId(entry, "MenuDeleteImage_" + media.Id);
                        entry.Click += async (_, _) => await ConfirmDeleteImageAsync(store, anchor, media);
                        deleteMenu.Items.Add(entry);
                    }
                    menu.Items.Add(deleteMenu);
                }
            }
            menu.Items.Add(new MenuFlyoutSeparator());
        }

    }

    private async Task ImportFromPickerAsync(MediaLibraryStore store, MediaKind kind, FrameworkElement anchor)
    {
        if (anchor.XamlRoot?.ContentIslandEnvironment is not { } island || island.AppWindowId.Value == 0)
            throw new InvalidOperationException("卡片窗口尚未就绪，请重新打开卡片后再选择文件。");
        // Use the App SDK desktop picker, including when the toolbox is elevated.
        var picker = new FileOpenPicker(island.AppWindowId);
        if (kind == MediaKind.Image)
        {
            foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif" }) picker.FileTypeFilter.Add(ext);
        }
        else
        {
            foreach (var ext in new[] { ".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv", ".webm" }) picker.FileTypeFilter.Add(ext);
        }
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

    private async Task ShowMenuErrorAsync(FrameworkElement anchor, string action, Exception error)
    {
        if (error is OperationCanceledException || error.HResult == unchecked((int)0x800704C7)) return;
        var detail = string.IsNullOrWhiteSpace(error.Message) ? error.GetType().Name : error.Message.Trim();
        var message = $"{action}失败。{detail}\n错误代码 0x{error.HResult:X8}";
        Diag(error.ToString());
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

    private async Task ConfirmDeleteImageAsync(MediaLibraryStore store, FrameworkElement anchor, MediaCard media)
    {
        if (anchor.XamlRoot is null) return;
        ContentDialogResult result;
        try
        {
            var dialog = new ContentDialog
            {
                Title = "删除这张轮播图片？",
                Content = new TextBlock
                {
                    Text = $"只会删除插件里的副本「{media.Title}」，不会删除原文件。",
                    TextWrapping = TextWrapping.Wrap, MaxWidth = 420
                },
                PrimaryButtonText = "删除",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = anchor.XamlRoot
            };
            result = await dialog.ShowAsync();
        }
        catch { return; }
        if (result != ContentDialogResult.Primary) return;
        try { await store.DeleteAsync(media.Id); }
        catch (Exception ex) { await ShowMenuErrorAsync(anchor, "删除轮播图片", ex); }
    }

}
