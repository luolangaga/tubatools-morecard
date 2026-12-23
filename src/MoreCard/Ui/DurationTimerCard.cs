using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using MoreCard.Core.Duration;

namespace MoreCard.Ui;

internal sealed class DurationTimerCard : EverydayCard
{
    private readonly DurationTimerSession _session;
    private readonly TextBlock _value = Label("05:00", 32, true);
    private readonly TextBlock _phase = Label("准备开始", 12, secondary: true);
    private readonly ProgressBar _progress = new() { Minimum = 0, Maximum = 1, Value = 1, MinWidth = 0, Height = 4 };
    private readonly Button _primary = ActionButton("开始", "MoreCardDurationPrimary", "开始倒计时");
    private readonly Button _reset = ActionButton("重置", "MoreCardDurationReset", "重置倒计时");
    private readonly Grid _clockLine;
    private readonly Grid _commands = Columns(4);
    private readonly StackPanel? _settings;
    private readonly List<Control> _settingsControls = [];
    private NumberBox? _hours;
    private NumberBox? _minutes;
    private NumberBox? _seconds;
    private DurationTimerPhase? _visiblePhase;
    private int _loadedDuration;
    private bool _busy;
    private string? _error;

    public DurationTimerCard(string path, string instanceId, bool expanded, Action expand)
        : base(path, expanded, "倒计时", "\uE916", .25)
    {
        _session = DurationTimerSession.ForWidget(path, instanceId);
        _value.FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Segoe UI Variable Display");
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(_value, Microsoft.UI.Xaml.FontNumeralAlignment.Tabular);
        _value.HorizontalAlignment = HorizontalAlignment.Center;
        _value.FontSize = expanded ? 52 : 33;
        _phase.HorizontalAlignment = HorizontalAlignment.Center;
        _progress.Foreground = UiKit.Gradient((0,UiKit.Color(0x65CFBF)),(1,UiKit.Color(0x32899F)));
        UiKit.SetAutomationId(_value, "MoreCardDurationRemaining");
        UiKit.SetAutomationId(_phase, "MoreCardDurationStatus");
        AutomationProperties.SetLiveSetting(_phase, AutomationLiveSetting.Polite);
        UiKit.SetAutomationId(_progress, "MoreCardDurationProgress");
        UiKit.SetAutomationName(_progress, "剩余倒计时进度");

        var readout = new StackPanel { Spacing = expanded ? 7 : 2 };
        var clock=new StackPanel {Spacing=0,VerticalAlignment=VerticalAlignment.Center};
        _value.HorizontalAlignment=HorizontalAlignment.Left; _phase.HorizontalAlignment=HorizontalAlignment.Left;
        clock.Children.Add(_phase); clock.Children.Add(_value);
        readout.Children.Add(_clockLine=CardBrand.Leading(clock,"timer-card",expanded?68:37));
        readout.Children.Add(_progress);
        Body.Children.Add(expanded ? Surface(readout, 15) : readout);

        _commands.ColumnDefinitions.Add(FillColumn());
        _commands.ColumnDefinitions.Add(AutoColumn());
        _primary.HorizontalAlignment = HorizontalAlignment.Stretch;
        _primary.Style = UiKit.ResourceStyle("AccentButtonStyle") ?? _primary.Style;
        _primary.Padding = new Thickness(5, 0, 5, 0);
        _primary.MinWidth = 0;
        _commands.Children.Add(_primary);
        Grid.SetColumn(_reset, 1);
        _commands.Children.Add(_reset);
        _primary.Click += async (_, _) =>
        {
            var expected = _visiblePhase;
            await ChangeAsync((old, now) =>
            {
                var state = DurationTimerLogic.Snapshot(old, now);
                // A last-millisecond pause press must not start a new timer after zero.
                return expected == DurationTimerPhase.Running && state.Phase == DurationTimerPhase.Finished
                    ? state : DurationTimerLogic.Primary(state, now);
            });
        };
        _reset.Click += async (_, _) => await ChangeAsync(DurationTimerLogic.Reset);

        if (!expanded)
        {
            Body.Spacing = 4;
            UseToolbarIcon(_reset, "\uE72C", "重置倒计时");
            var settings = ActionButton("", "MoreCardDurationExpand", "展开倒计时设置");
            UseToolbarIcon(settings, "\uE8A7", "展开倒计时设置");
            settings.Click += (_, _) => expand();
            _commands.ColumnDefinitions.Add(AutoColumn());
            Grid.SetColumn(settings, 2);
            _commands.Children.Add(settings);
        }
        else
        {
            _commands.MaxWidth = 400;
            _commands.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        Body.Children.Add(_commands);

        if (expanded)
        {
            _settings = new StackPanel { Spacing = 9 };
            _settings.Children.Add(Label("设置时长", 15, true));
            var presets = Columns(4);
            foreach (var (shortLabel, seconds) in new[] { ("1 分", 60), ("5 分", 300), ("10 分", 600), ("25 分", 1500) })
            {
                presets.ColumnDefinitions.Add(FillColumn());
                var preset = ActionButton(shortLabel, $"MoreCardDurationPreset{seconds}", $"设置为 {seconds / 60} 分钟");
                preset.Padding = new Thickness(3, 0, 3, 0);
                preset.MinWidth = 0;
                preset.HorizontalAlignment = HorizontalAlignment.Stretch;
                preset.Click += async (_, _) => await ChangeAsync((old, now) => DurationTimerLogic.SetDuration(old, now, seconds));
                Grid.SetColumn(preset, presets.Children.Count);
                presets.Children.Add(preset);
                _settingsControls.Add(preset);
            }
            _settings.Children.Add(presets);

            var fields = Columns(6);
            // Construction of native NumberBox templates can exceed a frame when all
            // three are realized together. Reserve their final positions; materialize
            // one input per UI turn, only after this expanded view is actually loaded.
            for(int i=0;i<3;i++)fields.ColumnDefinitions.Add(FillColumn());
            fields.MinHeight=56;
            var forming=Label("正在准备时间输入框…",12,secondary:true);
            forming.VerticalAlignment=VerticalAlignment.Center;Grid.SetColumnSpan(forming,3);
            fields.Children.Add(forming);
            int fieldIndex=0;bool queued=false;
            void Schedule(){
                if(queued || fieldIndex>=3 || !fields.IsLoaded || IsDisposed)return;
                queued=true;
                if(!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>{
                    queued=false;if(!fields.IsLoaded||IsDisposed)return;
                    int i=fieldIndex++;var field=i switch{
                        0=>_hours=NumberField("时","MoreCardDurationHours",23),
                        1=>_minutes=NumberField("分","MoreCardDurationMinutes",59),
                        _=>_seconds=NumberField("秒","MoreCardDurationSeconds",59)};
                    if(i==0) fields.Children.Remove(forming);
                    field.IsEnabled=false;Grid.SetColumn(field,i);fields.Children.Add(field);_settingsControls.Add(field);
                    if(fieldIndex<3) Schedule();
                    else {_loadedDuration=-1;RenderCurrent();}
                }))queued=false;
            }
            fields.Loaded+=(_,_)=>Schedule();
            _settings.Children.Add(fields);
            var apply = ActionButton("应用自定义时长", "MoreCardDurationApply");
            apply.HorizontalAlignment = HorizontalAlignment.Left;
            apply.Click += async (_, _) =>
            {
                if(_hours is null || _minutes is null || _seconds is null)return;
                var h = _hours.Value;
                var m = _minutes!.Value;
                var s = _seconds!.Value;
                if (!WholeRange(h, 23) || !WholeRange(m, 59) || !WholeRange(s, 59) || (h + m + s) == 0)
                {
                    _error = "时长至少 1 秒，请输入有效整数";
                    RenderCurrent();
                    return;
                }
                var duration = (int)h * 3600 + (int)m * 60 + (int)s;
                await ChangeAsync((old, now) => DurationTimerLogic.SetDuration(old, now, duration));
            };
            _settings.Children.Add(apply);
            _settingsControls.Add(apply);
            _settings.Children.Add(Label("运行或暂停时，先重置再更改时长。", 12, secondary: true));
            Body.Children.Add(Surface(_settings));
        }
        _primary.IsEnabled = _reset.IsEnabled = false;
        foreach (var control in _settingsControls) control.IsEnabled = false;
    }

    protected override void AdaptWidth(double width)
    {
        if (ExpandedMode) return;
        bool hours=_value.Text.Length>5;
        _value.FontSize=Pocket?(hours?22:26):width>=136?33:27;
        // The numeric readout takes priority over its ornamental stopwatch.
        var badge=(FrameworkElement)_clockLine.Children[0];
        badge.Visibility=Pocket && hours?Visibility.Collapsed:Visibility.Visible;
        badge.Width=badge.Height=Pocket?27:37;
        _phase.Visibility=Pocket?Visibility.Collapsed:Visibility.Visible;
        ToolTipService.SetToolTip(_value,_phase.Text);

    }

    protected override void OnActivated()
    {
        base.OnActivated();
        RenderCurrent();
    }

    protected override Task RefreshDataAsync(bool firstLoad) => LoadAndRenderAsync();

    protected override void OnWidgetTick(DateTimeOffset now, double seconds) => RenderCurrent(now);

    private async Task LoadAndRenderAsync()
    {
        try { await _session.LoadAsync(); }
        catch { _error = "暂时无法读取计时状态"; }
        if (IsActive && !IsDisposed) RenderCurrent();
    }

    private async Task ChangeAsync(Func<DurationTimerState, DateTimeOffset, DurationTimerState> transition)
    {
        if (_busy || !IsActive || IsDisposed) return;
        _busy = true;
        _error = null;
        RenderCurrent();
        try { await _session.ChangeAsync(transition); }
        catch { _error = "保存失败，请重试"; }
        finally
        {
            _busy = false;
            if (IsActive && !IsDisposed) RenderCurrent();
        }
    }

    private void RenderCurrent(DateTimeOffset? displayedAt = null)
    {
        if (_session.Current is not { } state)
        {
            if (_error is not null && _phase.Text != _error) _phase.Text = _error;
            return;
        }
        var now = displayedAt ?? DateTimeOffset.UtcNow;
        var display = DurationTimerLogic.Snapshot(state, now);
        var remaining = DurationTimerLogic.Remaining(display, now);
        var time = DurationTimerLogic.Format(remaining);
        if (_value.Text != time) { var formatChanged = (time.Length > 5) != (_value.Text.Length > 5); _value.Text = time; if(formatChanged && !ExpandedMode) AdaptWidth(ActualWidth-Padding.Left-Padding.Right); }
        var status = _error ?? (display.Phase switch
        {
            DurationTimerPhase.Running => "计时中",
            DurationTimerPhase.Paused => "已暂停",
            DurationTimerPhase.Finished => "时间到",
            _ => "准备开始"
        });
        if (_phase.Text != status)
        {
            _phase.Text = status;
            _phase.Foreground = display.Phase == DurationTimerPhase.Finished && _error is null ? UiKit.AccentText : UiKit.SecondaryText;
        }
        _progress.Value = Math.Clamp(remaining.TotalSeconds / display.TotalSeconds, 0, 1);

        if (_visiblePhase != display.Phase)
        {
            var wasRunning = _visiblePhase == DurationTimerPhase.Running;
            _visiblePhase = display.Phase;
            var caption = display.Phase switch
            {
                DurationTimerPhase.Running => "暂停",
                DurationTimerPhase.Paused => "继续",
                DurationTimerPhase.Finished => "再计一次",
                _ => "开始"
            };
            _primary.Content = caption;
            UiKit.SetAutomationName(_primary, caption + "倒计时");
            if (wasRunning && display.Phase == DurationTimerPhase.Finished && IsActive)
                PlayMotion(_value, 250, punch: true);
        }

        _primary.IsEnabled = !_busy;
        _reset.IsEnabled = !_busy && display.Phase != DurationTimerPhase.Ready;
        if (_settings is null) return;
        foreach (var control in _settingsControls)
            control.IsEnabled = _seconds!=null && !_busy && (display.Phase is DurationTimerPhase.Ready or DurationTimerPhase.Finished);
        if(_hours==null || _minutes==null || _seconds==null) return;
        if (_loadedDuration == display.TotalSeconds) return;
        _loadedDuration = display.TotalSeconds;
        _hours!.Value = _loadedDuration / 3600;
        _minutes!.Value = _loadedDuration / 60 % 60;
        _seconds!.Value = _loadedDuration % 60;
    }

    private static NumberBox NumberField(string unit, string id, int max)
    {
        var field = new NumberBox
        {
            Header = unit, Minimum = 0, Maximum = max, SmallChange = 1, MinWidth = 0,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden, Value = 0
        };
        UiKit.SetAutomationId(field, id);
        UiKit.SetAutomationName(field, $"时长（{unit}）");
        return field;
    }

    private static bool WholeRange(double value, int max) =>
        double.IsFinite(value) && value >= 0 && value <= max && value == Math.Truncate(value);

    private static void UseToolbarIcon(Button button, string glyph, string label)
    {
        button.Content = new FontIcon { Glyph = glyph, FontSize = 14 };
        button.Style = UiKit.ResourceStyle("SubtleButtonStyle") ?? button.Style;
        button.Padding = new Thickness(0);
        button.MinWidth = 0;
        button.Width = 29;
        UiKit.SetAutomationName(button, label);
        ToolTipService.SetToolTip(button, label);
    }
}
