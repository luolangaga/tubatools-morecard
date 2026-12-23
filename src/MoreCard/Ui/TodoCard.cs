using Microsoft.UI.Xaml.Automation.Peers;
using Windows.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using MoreCard.Core.Tasks;
using Windows.System;

namespace MoreCard.Ui;

internal sealed class TodoCard : EverydayCard
{
    private sealed record Row(Guid Id, FrameworkElement Container, CheckBox Check, TextBlock Title);

    private readonly TodoStore _store;
    private readonly StackPanel _rows = new();
    private readonly List<Row> _visibleRows = [];
    private readonly TextBlock _summary = Label("正在读取", 13, true);
    private readonly TextBlock _empty = Label("还没有待办", 13, secondary: true);
    private readonly TextBlock _feedback = Label("", 12, secondary: true);
    private readonly ProgressBar _progress = new() { Maximum = 1, MinWidth = 0 };
    private readonly TextBox? _input;
    private readonly Button? _add;
    private TodoState? _presented;
    private bool _applying, _syncing;

    public TodoCard(string path, string instanceId, bool expanded, Action expand)
        : base(path, expanded, "待办", "\uE73A", 2)
    {
        _store = TodoStore.ForInstance(path, instanceId);
        _empty.Margin = new Thickness(0, 6, 0, 4);
        AllowTwoLines(_empty);
        _empty.Visibility = Visibility.Collapsed;
        _summary.VerticalAlignment = VerticalAlignment.Center;
        UiKit.SetAutomationId(_summary, "MoreCardTodoSummary");
        UiKit.SetAutomationId(_feedback, "MoreCardTodoFeedback");
        _feedback.TextWrapping = TextWrapping.Wrap;
        _feedback.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(_feedback, AutomationLiveSetting.Polite);

        if (expanded)
        {
            _summary.FontSize = 18;
            var editor = new StackPanel { Spacing = 8 };
            editor.Children.Add(CardBrand.Leading(_summary,"todo-card",38));
            editor.Children.Add(_progress);
            _progress.Visibility = Visibility.Collapsed;
            var input = new TextBox { PlaceholderText = "写一条待办", MaxLength = TodoStore.MaxTextLength, MinWidth = 0 };
            UiKit.SetAutomationId(input, "MoreCardTodoInput");
            UiKit.SetAutomationName(input, "新待办内容");
            var add = ActionButton("添加", "MoreCardTodoAdd", "添加待办");
            add.Style = UiKit.ResourceStyle("AccentButtonStyle") ?? add.Style;
            add.VerticalAlignment = VerticalAlignment.Center;
            add.IsEnabled = false;
            var controls = Columns(8);
            controls.ColumnDefinitions.Add(FillColumn());
            controls.ColumnDefinitions.Add(AutoColumn());
            controls.Children.Add(input);
            Grid.SetColumn(add, 1);
            controls.Children.Add(add);
            editor.Children.Add(controls);
            editor.Children.Add(_feedback);

            _input = input;
            _add = add;
            input.RegisterPropertyChangedCallback(TextBox.TextProperty, (_, _) => UpdateAdd());
            input.KeyDown += async (_, e) =>
            {
                if (e.Key != VirtualKey.Enter) return;
                e.Handled = true;
                await AddCurrentAsync();
            };
            add.Click += async (_, _) => await AddCurrentAsync();
            Body.Children.Add(Surface(editor, 10, 10));
            var items = new StackPanel { Spacing = 4 };
            items.Children.Add(_empty);
            items.Children.Add(_rows);
            Body.Children.Add(Surface(items, 8, 10));
        }
        else
        {
            Body.Spacing = 2;
            var header = Columns(4);
            header.ColumnDefinitions.Add(FillColumn());
            header.ColumnDefinitions.Add(AutoColumn());
            header.Children.Add(CardBrand.Leading(_summary,"todo-card",27));
            var details = ActionButton("", "MoreCardTodoDetails", "打开待办以添加或管理");
            details.Content = new FontIcon { Glyph = "\uE710", FontSize = 12 };
            details.Style = UiKit.ResourceStyle("SubtleButtonStyle") ?? details.Style;
            details.Width = 29;
            details.MinWidth = 0;
            details.MinHeight = details.Height = 28;
            details.Padding = new Thickness(0);
            ToolTipService.SetToolTip(details, "添加或管理待办");
            details.Click += (_, _) => expand();
            Grid.SetColumn(details, 1);
            header.Children.Add(details);
            Body.Children.Add(header);
            Body.Children.Add(_empty);
            Body.Children.Add(_rows);
            Body.Children.Add(_feedback);
        }
    }

    protected override async Task RefreshDataAsync(bool firstLoad)
    {
        var current = await _store.ReadAsync();
        if (!IsActive || IsDisposed || _applying || ReferenceEquals(current, _presented)) return;
        Render(current);
    }

    private Task AddCurrentAsync()
    {
        if (_input is null || _presented is null || _applying) return Task.CompletedTask;
        var cleaned = TodoStore.Clean(_input.Text);
        if (cleaned.Length == 0) return Task.CompletedTask;
        if (_presented.Items.Length >= TodoStore.MaxTasks)
        {
            Feedback("列表已满，请移除一条后再添加。");
            return Task.CompletedTask;
        }
        return ApplyAsync(() => _store.AddAsync(cleaned), afterSaved: () =>
        {
            _input.Text = "";
            if (_input.IsLoaded) _input.Focus(FocusState.Programmatic);
        });
    }

    private async Task ApplyAsync(Func<Task<TodoState>> apply, Action? afterSaved = null)
    {
        if (!IsActive || IsDisposed || _presented is null || _applying) return;
        _applying = true;
        UpdateAdd();
        Feedback("");
        try
        {
            var updated = await apply();
            if (!IsActive || IsDisposed) return;
            Render(updated);
            PlayMotion(_summary, 210);
            afterSaved?.Invoke();
        }
        catch (IOException)
        {
            if (!IsActive || IsDisposed) return;
            Render(_presented);
            Feedback("暂时无法保存，请重试。");
        }
        catch (UnauthorizedAccessException)
        {
            if (!IsActive || IsDisposed) return;
            Render(_presented);
            Feedback("无法写入本地待办。");
        }
        finally
        {
            _applying = false;
            UpdateAdd();
        }
    }

    protected override void AdaptWidth(double width)
    {
        if(!ExpandedMode&&_presented!=null)Render(_presented);
    }

    private void Render(TodoState state)
    {
        _presented = state;
        var count = state.Items.Length;
        var done = state.Items.Count(x => x.Done);
        _summary.Text = count == 0 ? "零项待办"
            : count == done ? "全部完成"
            : ExpandedMode ? $"已完成 {done} / {count}" : Pocket ? $"待办 {count-done}" : $"待完成 {count - done} 项";
        _empty.Text = ExpandedMode ? "写下想做的事，完成后勾掉。" : "点 ＋ 添加一条";
        _empty.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (ExpandedMode)
        {
            _progress.Maximum = Math.Max(1, count);
            _progress.Value = done;
            _progress.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
            UiKit.SetAutomationName(_progress, $"待办进度，已完成 {done} 项，共 {count} 项");
        }

        var display = ExpandedMode ? state.Items
            : state.Items.OrderBy(x => x.Done).Take(Pocket?1:2).ToArray();

        _syncing = true;
        try
        {
            if (!display.Select(x => x.Id).SequenceEqual(_visibleRows.Select(x => x.Id)))
            {
                // Reuse any row still shown so inline checking does not recreate its checkbox.
                var old = _visibleRows.ToDictionary(x => x.Id);
                var ordered = display.Select(x => old.TryGetValue(x.Id, out var row) ? row : CreateRow(x)).ToArray();
                for (var i = _rows.Children.Count - 1; i >= 0; i--)
                {
                    if (!ordered.Any(row => row.Container == _rows.Children[i])) _rows.Children.RemoveAt(i);
                }
                for (var i = 0; i < ordered.Length; i++)
                {
                    var existing = _rows.Children.IndexOf(ordered[i].Container);
                    if (existing == i) continue;
                    if (existing >= 0) _rows.Children.RemoveAt(existing);
                    _rows.Children.Insert(i, ordered[i].Container);
                }
                _visibleRows.Clear();
                _visibleRows.AddRange(ordered);
            }
            for (var i = 0; i < display.Length; i++)
            {
                var row = _visibleRows[i];
                row.Check.IsChecked = display[i].Done;
                row.Title.TextDecorations = display[i].Done ? TextDecorations.Strikethrough : TextDecorations.None;
                row.Title.Foreground = display[i].Done ? UiKit.SecondaryText : UiKit.PrimaryText;
            }
        }
        finally { _syncing = false; }
        UpdateAdd();
    }

    private Row CreateRow(TodoEntry entry)
    {
        var title = Label(entry.Text, ExpandedMode ? 14 : 12);
        title.VerticalAlignment = VerticalAlignment.Center;
        if (ExpandedMode) AllowTwoLines(title);
        var check = new CheckBox
        {
            Content = title, MinWidth = 0, MinHeight = ExpandedMode ? 36 : 28,
            Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        if (!ExpandedMode) check.Height = 28;
        UiKit.SetAutomationId(check, "MoreCardTodoCheck");
        UiKit.SetAutomationName(check, entry.Text);
        ToolTipService.SetToolTip(check, entry.Text);
        check.Checked += async (_, _) => await ToggleAsync(check, entry.Id, true);
        check.Unchecked += async (_, _) => await ToggleAsync(check, entry.Id, false);
        if (!ExpandedMode) return new Row(entry.Id, check, check, title);

        var row = Columns(6);
        row.ColumnDefinitions.Add(FillColumn());
        row.ColumnDefinitions.Add(AutoColumn());
        row.Children.Add(check);
        var remove = ActionButton("", "MoreCardTodoRemove", $"移除待办：{entry.Text}");
        remove.Style = UiKit.ResourceStyle("SubtleButtonStyle") ?? remove.Style;
        remove.Width = 36;
        remove.MinWidth = 0;
        remove.Padding = new Thickness(0);
        remove.VerticalAlignment = VerticalAlignment.Center;
        remove.Content = new FontIcon { Glyph = "\uE74D", FontSize = 13 };
        ToolTipService.SetToolTip(remove, "移除待办");
        var menu = new MenuFlyout();
        var confirm = new MenuFlyoutItem { Text = "移除这条待办" };
        UiKit.SetAutomationId(confirm, "MoreCardTodoConfirmRemove");
        confirm.Click += async (_, _) => await ApplyAsync(() => _store.RemoveAsync(entry.Id));
        menu.Items.Add(confirm);
        remove.Flyout = menu;
        Grid.SetColumn(remove, 1);
        row.Children.Add(remove);
        return new Row(entry.Id, row, check, title);
    }

    private Task ToggleAsync(CheckBox check, Guid id, bool done)
    {
        if (_syncing || _presented is null) return Task.CompletedTask;
        if (_applying)
        {
            // This transient click was not accepted while another local write is pending.
            var original = _presented.Items.FirstOrDefault(x => x.Id == id);
            if (original is not null)
            {
                _syncing = true;
                try { check.IsChecked = original.Done; }
                finally { _syncing = false; }
            }
            return Task.CompletedTask;
        }
        return ApplyAsync(() => _store.SetDoneAsync(id, done), () => CardBrand.Emphasize(check));
    }

    private void UpdateAdd()
    {
        if (_add is not null && _input is not null)
            _add.IsEnabled = !_applying && _presented is not null && !string.IsNullOrWhiteSpace(_input.Text);
    }

    private void Feedback(string message)
    {
        _feedback.Text = message;
        _feedback.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }
}