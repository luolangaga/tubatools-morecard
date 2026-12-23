using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using MoreCard.Core.DaysCountdown;

namespace MoreCard.Ui;

internal sealed class DaysCountdownCard : EverydayCard
{
    private readonly DaysCountdownStore _store;
    private readonly TextBlock _name = Label("还没有目标日期", 14, true);
    private readonly TextBlock _days = Label("待设置", 25, true);
    private readonly TextBlock _dateLine = Label("设置一个日期，随时查看", 11, secondary: true);
    private readonly TextBlock _context = Label("倒计日", 11, secondary: true);
    private readonly TextBlock _calendarMonth = Label("", 10, true);
    private readonly TextBlock _calendarDay = Label("", 23, true);
    private readonly FrameworkElement _calendarIcon = CardBrand.Mark("days-countdown-card",32);
    // Editing widgets exist only in expanded mode. A compact date badge must not
    // instantiate a CalendarDatePicker (and its controls metadata) during launcher startup.
    private TextBox _titleInput = null!;
    private CalendarDatePicker _dateInput = null!;
    private Button _save = null!;
    private Button _clear = null!;
    private TextBlock _feedback = null!;
    private readonly Button? _edit;
    private readonly Border _badgeFrame;
    private DaysCountdownState _state = new();
    private long _stamp = long.MinValue;
    private DateOnly? _renderedToday;
    private bool _syncEditor;
    private bool _draftChanged;
    private bool _saving;
    private bool _loaded;
    private int _writeVersion;

    public DaysCountdownCard(string path, string instanceId, bool expanded, Action expand)
        : base(path, expanded, "倒计日", "\uE787", tickSeconds: 5)
    {
        _store = new DaysCountdownStore(path, instanceId);
        UiKit.SetAutomationId(this, expanded ? "MoreCardDaysExpanded" : "MoreCardDaysCompact");
        UiKit.SetAutomationId(_name, "MoreCardDaysName");
        UiKit.SetAutomationId(_days, "MoreCardDaysNumber");
        UiKit.SetAutomationId(_dateLine, "MoreCardDaysDateLine");
        CardDesign.Accent(_days);
        CardDesign.Accent(_calendarMonth);
        _calendarIcon.Width = _calendarIcon.Height = expanded ? 50 : 33;
        _calendarIcon.VerticalAlignment = VerticalAlignment.Center;
        _calendarIcon.HorizontalAlignment = HorizontalAlignment.Center;
        _calendarMonth.HorizontalAlignment = HorizontalAlignment.Center;
        _calendarDay.HorizontalAlignment = HorizontalAlignment.Center;

        var calendarBadge = new Grid { Width = expanded ? 56 : 36, Height = expanded ? 61 : 40 };
        var dateStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 0 };
        if (!expanded) _calendarDay.FontSize = 16;
        dateStack.Children.Add(_calendarMonth);
        dateStack.Children.Add(_calendarDay);
        var binding = new Border { Height=3, CornerRadius=new CornerRadius(2), Margin=new Thickness(5,2,5,0), Background=UiKit.Solid(0xF28160), VerticalAlignment=VerticalAlignment.Top };
        calendarBadge.Children.Add(binding);
        calendarBadge.Children.Add(dateStack);
        calendarBadge.Children.Add(_calendarIcon);
        var badgeFrame = _badgeFrame = Surface(calendarBadge, 0, expanded ? 13 : 10);
        badgeFrame.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAccessibilityView(badgeFrame, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);

        var main = Columns(expanded ? 14 : 8);
        main.ColumnDefinitions.Add(FillColumn());
        main.ColumnDefinitions.Add(AutoColumn());
        var readout = new StackPanel { Spacing = expanded ? 3 : 0, VerticalAlignment = VerticalAlignment.Center };
        readout.Children.Add(expanded ? CardBrand.Leading(_context,"days-countdown-card",20) : _context);
        readout.Children.Add(_days);
        readout.Children.Add(_name);
        main.Children.Add(readout);
        Grid.SetColumn(badgeFrame, 1);
        main.Children.Add(badgeFrame);

        if (expanded)
        {
            AllowTwoLines(_name);
            var hero = new StackPanel { Spacing = 8 };
            hero.Children.Add(main);
            hero.Children.Add(_dateLine);
            Body.Children.Add(Surface(hero, 14, 14));
            BuildEditor();
        }
        else
        {
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            Body.Children.Add(main);
            var foot = Columns(5);
            foot.ColumnDefinitions.Add(FillColumn());
            foot.ColumnDefinitions.Add(AutoColumn());
            _edit = ActionButton("设置", "MoreCardDaysEdit", "设置倒计日");
            _edit.Style = UiKit.ResourceStyle("SubtleButtonStyle") ?? _edit.Style;
            _edit.Padding = new Thickness(7, 1, 7, 1);
            _edit.Click += (_, _) => expand();
            foot.Children.Add(_dateLine);
            Grid.SetColumn(_edit, 1);
            foot.Children.Add(_edit);
            Body.Children.Add(foot);
            Tapped += (_, e) =>
            {
                for (var node = e.OriginalSource as DependencyObject; node is not null && node != this;
                    node = VisualTreeHelper.GetParent(node))
                    if (node is Button) return;
                e.Handled = true;
                expand();
            };
        }
        Render(DateOnly.FromDateTime(DateTime.Today));
    }

    private void BuildEditor()
    {
        _titleInput = new TextBox()
        {
            Header = "目标名称",
            PlaceholderText = "例如：毕业典礼",
            MaxLength = DaysCountdownStore.TitleLimit,
            MinWidth = 0,
        };
        _dateInput = new CalendarDatePicker()
        {
            Header = "目标日期",
            PlaceholderText = "选择日期",
            DateFormat = "{year.full} 年 {month.integer} 月 {day.integer} 日",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinWidth = 0,
        };
        _save = ActionButton("保存", "MoreCardDaysSave", "保存倒计日");
        _clear = ActionButton("清除", "MoreCardDaysClear", "清除倒计日");
        _feedback = Label("", 12, secondary: true);

        UiKit.SetAutomationId(_titleInput, "MoreCardDaysTitleInput");
        UiKit.SetAutomationId(_dateInput, "MoreCardDaysTargetDate");
        UiKit.SetAutomationId(_feedback, "MoreCardDaysSaveStatus");
        AutomationProperties.SetLiveSetting(_feedback, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        _dateInput.MinDate = PickerDate(new DateOnly(1900, 1, 1));
        _dateInput.MaxDate = PickerDate(new DateOnly(2199, 12, 31));
        _titleInput.TextChanged += (_, _) => OnEditorChanged();
        _dateInput.DateChanged += (_, _) => OnEditorChanged();
        _save.Style = UiKit.ResourceStyle("AccentButtonStyle") ?? _save.Style;
        _save.Click += async (_, _) => await SaveAsync(clear: false);
        _clear.Click += async (_, _) => await SaveAsync(clear: true);
        AllowTwoLines(_feedback);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(_save);
        actions.Children.Add(_clear);
        var editor = new StackPanel { Spacing = 10 };
        editor.Children.Add(Label("编辑目标", 13, true));
        editor.Children.Add(_titleInput);
        editor.Children.Add(_dateInput);
        editor.Children.Add(actions);
        editor.Children.Add(_feedback);
        Body.Children.Add(Surface(editor, 14, 14));
        SetFeedback("");
        SyncEditor();
    }

    private static DateTimeOffset PickerDate(DateOnly date) => new(date.ToDateTime(new TimeOnly(12, 0)));

    private void OnEditorChanged()
    {
        if (_syncEditor) return;
        _draftChanged = true;
        SetFeedback("");
        UpdateActions();
    }

    private void SyncEditor()
    {
        if (!ExpandedMode) return;
        _syncEditor = true;
        try
        {
            _titleInput.Text = _state.Title ?? "";
            _dateInput.Date = _state.TargetDate is { Year: >= 1900 and <= 2199 } target ? PickerDate(target) : null;
            _draftChanged = false;
        }
        finally { _syncEditor = false; }
        UpdateActions();
    }

    private void UpdateActions()
    {
        if(!ExpandedMode) return;
        _save.IsEnabled = !_saving && _dateInput.Date.HasValue && _draftChanged;
        _clear.IsEnabled = !_saving && _state.TargetDate.HasValue;
        _titleInput.IsEnabled = _loaded && !_saving;
        _dateInput.IsEnabled = _loaded && !_saving;
    }

    private void SetFeedback(string message)
    {
        _feedback.Text = message;
        _feedback.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task SaveAsync(bool clear)
    {
        if (_saving || IsDisposed) return;
        if (!clear && _dateInput.Date is null)
        {
            SetFeedback("请先选择一个日期。");
            return;
        }
        var next = clear ? new DaysCountdownState() : new DaysCountdownState
        {
            Title = _titleInput.Text.Trim(),
            TargetDate = DateOnly.FromDateTime(_dateInput.Date!.Value.DateTime),
        };
        _saving = true;
        _writeVersion++;
        UpdateActions();
        try
        {
            await _store.SaveAsync(next);
            if (IsDisposed) return;
            _stamp = _store.Stamp;
            _state = next;
            SyncEditor();
            Render(DateOnly.FromDateTime(DateTime.Today));
            SetFeedback(clear ? "已清除日期。" : "已保存目标。");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (!IsDisposed) SetFeedback("无法保存，请稍后重试。");
        }
        finally
        {
            _saving = false;
            if (!IsDisposed) UpdateActions();
        }
    }

    protected override async Task RefreshDataAsync(bool firstLoad)
    {
        if (_saving) return;
        var stamp = await Task.Run(() => _store.Stamp);
        if (!IsActive || IsDisposed || _saving) return;
        var changed = stamp != _stamp;
        if (changed)
        {
            var version = _writeVersion;
            var state = await _store.LoadAsync();
            if (!IsActive || IsDisposed || _saving || _writeVersion != version) return;
            _loaded = true;
            _stamp = stamp;
            _state = state;
            if (!_draftChanged) SyncEditor();
        }
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (changed || _renderedToday != today) { Render(today); if(!firstLoad) CardBrand.Emphasize(_days); }
    }

    protected override void AdaptWidth(double width)
    {
        if(ExpandedMode) return;
        _context.Visibility=Pocket?Visibility.Collapsed:Visibility.Visible;
        _badgeFrame.Visibility=Pocket && (_days.Text.Length>4 || width<142)?Visibility.Collapsed:Visibility.Visible;
        _days.FontSize=Pocket?(_days.Text.Length>8?16:21):_days.Text.Length>6?23:29;
        if(_edit!=null){_edit.MinHeight=Pocket?26:32;_edit.MinWidth=0;}
    }

    private void Render(DateOnly today)
    {
        var previous = _days.Text;
        _renderedToday = today;
        var remaining = _state.DaysUntil(today);
        var date = _state.TargetDate;
        var hasDate = date.HasValue;
        var label = !hasDate ? "还没有目标日期" : string.IsNullOrWhiteSpace(_state.Title) ? "我的目标" : _state.Title;
        _name.Text = label;
        ToolTipService.SetToolTip(_name, label);

        _context.Text = remaining switch { > 0 => "距离目标还有", < 0 => "目标已过", 0 => "目标日", _ => "倒计日" };
        _days.Text = remaining switch
        {
            null => "待设置", 0 => "就是今天",
            _ => $"{Math.Abs(remaining.Value).ToString("N0", CultureInfo.InvariantCulture)} 天",
        };
        if (previous != _days.Text) PlayMotion(_days, 210);
        if(ExpandedMode)_days.FontSize=42; else AdaptWidth(ActualWidth - Padding.Left - Padding.Right);
        UiKit.SetAutomationName(_days, $"{_context.Text}，{_days.Text}");
        _dateLine.Text = date is { } target
            ? target.ToString(ExpandedMode ? "yyyy 年 M 月 d 日" : "yyyy.MM.dd", CultureInfo.InvariantCulture)
            : ExpandedMode ? "设置目标日期后，这里会显示还有几天。" : "添加目标日期";
        _calendarMonth.Text = date is { } monthDate ? $"{monthDate.Month}月" : "";
        _calendarDay.Text = date is { } dayDate ? dayDate.Day.ToString(CultureInfo.InvariantCulture) : "";
        _calendarIcon.Visibility = hasDate ? Visibility.Collapsed : Visibility.Visible;
        _calendarMonth.Visibility = _calendarDay.Visibility = hasDate ? Visibility.Visible : Visibility.Collapsed;
        if (_edit is not null)
        {
            _edit.Content = hasDate ? "编辑" : "设置";
            UiKit.SetAutomationName(_edit, hasDate ? "编辑倒计日" : "设置倒计日");
        }
    }
}