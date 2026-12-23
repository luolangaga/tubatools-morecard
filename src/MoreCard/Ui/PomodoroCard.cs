using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Shapes;
using MoreCard.Core.Routines;

namespace MoreCard.Ui;

internal sealed class PomodoroCard : RoutineCard<FocusLog>
{
    private readonly ProgressRing _ring=new(){ IsIndeterminate=false,IsActive=true,Minimum=0,Maximum=100,Value=0 };
    private readonly Ellipse _echo=new(){ Stroke=UiKit.AccentText,StrokeThickness=1.5,Opacity=0,IsHitTestVisible=false };
    private readonly Grid _dial=new();
    private readonly FrameworkElement _tomato;
    private readonly TextBlock _time=Label("25:00",25,true);
    private readonly TextBlock _today=Label("今日专注 0 分钟",12,secondary:true);
    private readonly TextBlock _phase=Label("准备专注",11,secondary:true);
    private readonly Button _toggle;
    private readonly Button? _reset;
    private readonly ComboBox? _length;
    private readonly FontIcon _mark=new(){Glyph="\uE916",FontSize=18,Foreground=UiKit.AccentText};
    private readonly int[] _lengths=[5,15,25,45,60];
    private bool _sync;
    private int _seen=-1;
    private long _lastSecond=-1;
    private int _lastTodayMinutes=-1;

    public PomodoroCard(string path,string instanceId,bool expanded,Action expand)
        :base(path,instanceId,"pomodoro",expanded,"番茄专注","\uE916",expand,.4)
    {
        var hero=Columns(expanded?12:6);
        hero.ColumnDefinitions.Add(AutoColumn()); hero.ColumnDefinitions.Add(FillColumn());
        _dial.Width=_dial.Height=expanded?72:42;
        _ring.Width=_ring.Height=expanded?62:36;
        _mark.FontSize=expanded?23:13;
        _dial.Children.Add(new Ellipse { Stroke=UiKit.CardStroke, StrokeThickness=3, Margin=new Thickness(expanded?6:4) });
        _tomato=CardBrand.Mark("pomodoro-card",expanded?34:21);
        _ring.Foreground=UiKit.Solid(0xE66B72);
        _dial.Children.Add(_ring); _dial.Children.Add(_tomato); _dial.Children.Add(_mark); _dial.Children.Add(_echo);
        var words=new StackPanel {Spacing=0,VerticalAlignment=VerticalAlignment.Center};
        if(expanded) words.Children.Add(_phase);
        words.Children.Add(_time); words.Children.Add(_today);
        UiKit.SetAutomationId(_ring,"MoreCardFocusRing"); UiKit.SetAutomationName(_ring,"本轮专注进度");
        UiKit.SetAutomationId(_time,"MoreCardFocusRemaining"); UiKit.SetAutomationId(_today,"MoreCardFocusToday");
        _time.FontFamily=new Microsoft.UI.Xaml.Media.FontFamily("Segoe UI Variable Display"); Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(_time,FontNumeralAlignment.Tabular);
        hero.Children.Add(_dial); Grid.SetColumn(words,1); hero.Children.Add(words);
        Body.Spacing=expanded?8:2;
        Body.Children.Add(hero);
        _toggle=ActionButton("开始专注","MoreCardFocusToggle");
        _toggle.Style=UiKit.ResourceStyle("AccentButtonStyle") ?? _toggle.Style;
        _toggle.MinWidth=0; _toggle.MinHeight=26; _toggle.Padding=new Thickness(8,1,8,1);
        _toggle.IsEnabled=false;
        _toggle.Click+=async (_,_)=>{
            var observed=State; if(observed is null)return;
            var expectedRunning=observed.StartedUtc is not null;
            var now=DateTimeOffset.UtcNow;
            await Change(s=>expectedRunning ? s.Pause(now,TimeZoneInfo.Local) : s.Start(now));
        };
        if(expanded)
        {
            _reset=IconAction("\uE777","MoreCardFocusReset","结束本轮，保留已专注的时间");
            _reset.Click+=async (_,_)=>await Change(s=>s.Reset(DateTimeOffset.UtcNow,TimeZoneInfo.Local));
            Body.Children.Add(Pair(_toggle,_reset));
            _length=new ComboBox { ItemsSource=_lengths.Select(n=>$"{n} 分钟").ToArray(),MinWidth=0,HorizontalAlignment=HorizontalAlignment.Stretch };
            UiKit.SetAutomationId(_length,"MoreCardFocusLength"); UiKit.SetAutomationName(_length,"每轮时长");
            _length.SelectionChanged+=async (_,_)=>{
                if(!_sync&&_length.SelectedIndex>=0 && State is { } current)
                {
                    var minutes=_lengths[_length.SelectedIndex];
                    if(current.Minutes!=minutes) await Change(s=>s.Length(minutes));
                }
            };
            Body.Children.Add(Pair(Label("每轮时长",13,true),_length));
        }
        else Body.Children.Add(Pair(_toggle,OpenDetails("MoreCardFocusDetails","专注设置与统计")));
        EndLayout();
    }
    protected override void AdaptWidth(double width)
    {
        if(ExpandedMode) return;
        _dial.Width=_dial.Height=Pocket?32:42; _ring.Width=_ring.Height=Pocket?28:36;
        if(_lastTodayMinutes>=0) _today.Text=Pocket?$"今日 {_lastTodayMinutes} 分钟":$"今日专注 {_lastTodayMinutes} 分钟";
        _dial.Visibility=width<96?Visibility.Collapsed:Visibility.Visible;
        _today.FontSize=width<135?10:12; _time.FontSize=width<135?20:25;
    }
    protected override void Show(FocusLog s)
    {
        _toggle.IsEnabled=true;
        var active=s.StartedUtc is not null; var ended=s.Finished;
        WidgetTimer.Interval=TimeSpan.FromSeconds(active ? (MotionSettings.AnimationsEnabled ? .4 : 1) : 5);
        _toggle.Content=active?"暂停":ended?"再来一轮":s.RemainingTicks<s.Duration?"继续专注":"开始专注";
        UiKit.SetAutomationName(_toggle,(string)_toggle.Content);
        _phase.Text=active?"专注中":ended?"完成一轮":s.RemainingTicks<s.Duration?"已暂停":"准备专注";
        _tomato.Visibility=ended?Visibility.Collapsed:Visibility.Visible;_mark.Visibility=ended?Visibility.Visible:Visibility.Collapsed;
        _mark.Glyph=ended?"\uE73E":active?"\uE916":"\uE823";
        if(_length is not null)
        {
            _sync=true; _length.SelectedIndex=Array.IndexOf(_lengths,s.Minutes); _sync=false;
            _length.IsEnabled=!active && (s.Finished||s.RemainingTicks==s.Duration);
        }
        if(_reset is not null) _reset.IsEnabled=active||s.RemainingTicks<s.Duration;
        if(_seen>=0&&s.Completed>_seen&&ended) Celebrate();
        _seen=s.Completed; _lastSecond=-1; Clock(s,DateTimeOffset.UtcNow);
    }
    private void Clock(FocusLog s,DateTimeOffset now)
    {
        var left=s.Left(now); var second=(long)Math.Ceiling(left/(double)TimeSpan.TicksPerSecond);
        if(second!=_lastSecond){_time.Text=$"{second/60:00}:{second%60:00}"; _lastSecond=second;}
        var val=(1-left/(double)s.Duration)*100;
        if(Math.Abs(_ring.Value-val)>.007 || left==0) _ring.Value=Math.Clamp(val,0,100);
        var today=s.TodayMinutes(now,TimeZoneInfo.Local); if(today!=_lastTodayMinutes){_lastTodayMinutes=today;_today.Text=Pocket?$"今日 {today} 分钟":$"今日专注 {today} 分钟";}
    }
    protected override void OnWidgetTick(DateTimeOffset now,double seconds)
    {
        if(State is not { } s) return;
        Clock(s,now);
        if(!Saving&&s.StartedUtc.HasValue&&s.Left(now)==0) _=Change(x=>x.Settle(now,TimeZoneInfo.Local));
    }
    private void Celebrate()
    {
        if(!IsActive||!MotionSettings.AnimationsEnabled||!_echo.IsLoaded) return;
        var v=ElementCompositionPreview.GetElementVisual(_echo);
        v.CenterPoint=new((float)_echo.ActualWidth/2,(float)_echo.ActualHeight/2,0);
        var scale=v.Compositor.CreateVector3KeyFrameAnimation(); scale.Duration=TimeSpan.FromMilliseconds(680);
        scale.InsertKeyFrame(0,new(.56f,.56f,1)); scale.InsertKeyFrame(1,Vector3.One);
        var fade=v.Compositor.CreateScalarKeyFrameAnimation(); fade.Duration=scale.Duration;
        fade.InsertKeyFrame(0,0); fade.InsertKeyFrame(.24f,.75f); fade.InsertKeyFrame(1,0);
        v.StartAnimation("Scale",scale); v.StartAnimation("Opacity",fade); PlayMotion(_mark,360,true);
    }
    protected override void OnDeactivated()
    {
        base.OnDeactivated();
        if(!_echo.IsLoaded) return;
        var v=ElementCompositionPreview.GetElementVisual(_echo);
        v.StopAnimation("Scale");v.StopAnimation("Opacity");v.Scale=Vector3.One;v.Opacity=0;
    }
}
