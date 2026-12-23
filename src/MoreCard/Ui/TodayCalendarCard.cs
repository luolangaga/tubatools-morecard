using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;
using MoreCard.Core.Routines;

namespace MoreCard.Ui;

internal sealed class TodayCalendarCard : RoutineCard<AgendaBook>
{
    private static readonly string[] Names=["日","一","二","三","四","五","六"];
    private DateOnly _selected=DateOnly.FromDateTime(DateTime.Today);
    private DateOnly _today=DateOnly.FromDateTime(DateTime.Today);
    private readonly TextBlock _day=Label("",28,true), _heading=Label("",14,true), _preview=Label("",12,secondary:true);
    private readonly TextBlock _weekRange=Label("",12,true), _listTitle=Label("",13,true);
    private readonly StackPanel _list=new(){Spacing=4};
    private readonly StackPanel _week=new(){Spacing=2};
    private readonly SheetTurn _turn;
    private readonly Border _paper;
    private readonly Button? _todayButton, _commit;
    private readonly TextBox? _input;
    private Guid? _editing;
    private DateOnly? _lastPaint;
    private AgendaBook? _lastBook;

    public TodayCalendarCard(string path,string instanceId,bool expanded,Action expand)
        :base(path,instanceId,"agenda",expanded,"今日日历","\uE787",expand,4)
    {
        _day.Foreground=UiKit.AccentText;
        UiKit.SetAutomationId(_day,"MoreCardCalendarDay");
        // The backing remains still while the date leaf turns from its top/bottom edge.
        var leaf=new Grid();
        leaf.Children.Add(new Border{VerticalAlignment=VerticalAlignment.Top,Height=3,Margin=new Thickness(2,0,2,0),CornerRadius=new CornerRadius(2),Background=UiKit.Gradient((0,UiKit.Color(0xA797ED)),(1,UiKit.Color(0x8167D5)))});
        _day.Margin=new Thickness(3,3,3,0); leaf.Children.Add(_day);
        _day.HorizontalAlignment=HorizontalAlignment.Center;
        _paper=Surface(leaf,expanded?6:2,7); _paper.MinWidth=expanded?60:36;
        _paper.VerticalAlignment=VerticalAlignment.Center;
        var sheet=new Grid(); sheet.Children.Add(new Border {CornerRadius=new CornerRadius(7),Background=UiKit.CardStroke,Margin=new Thickness(0,3,0,-2)});
        sheet.Children.Add(_paper); _turn=new SheetTurn(_paper);
        var hero=Columns(expanded?12:7); hero.ColumnDefinitions.Add(AutoColumn()); hero.ColumnDefinitions.Add(FillColumn());
        var words=new StackPanel {Spacing=2,VerticalAlignment=VerticalAlignment.Center};
        words.Children.Add(expanded?CardBrand.Leading(_heading,"today-calendar-card",28):_heading); words.Children.Add(_preview);
        hero.Children.Add(sheet); Grid.SetColumn(words,1); hero.Children.Add(words);
        if(!expanded)
        {
            Body.Children.Add(hero);
            var open=ActionButton("一周安排","MoreCardCalendarOpen","展开一周安排");
            open.Style=UiKit.ResourceStyle("SubtleButtonStyle")??open.Style; open.MinHeight=26; open.MinWidth=0;
            open.Padding=new Thickness(4,1,4,1); open.HorizontalAlignment=HorizontalAlignment.Stretch;
            open.Click+=(_,_)=>expand(); Body.Children.Add(open);
            // Click the date leaf or its text, not just the named details button.
            hero.Background=UiKit.Solid(0,0); hero.Tapped+=(_,e)=>{e.Handled=true;expand();};
            Body.Spacing=2;
        }
        else
        {
            Body.Children.Add(hero);
            var older=IconAction("\uE76B","MoreCardCalendarPreviousWeek","上一周");
            var newer=IconAction("\uE76C","MoreCardCalendarNextWeek","下一周");
            _todayButton=ActionButton("今天","MoreCardCalendarToday");
            _todayButton.MinWidth=0; _todayButton.Click+=(_,_)=>Choose(DateOnly.FromDateTime(DateTime.Today));
            older.Click+=(_,_)=>Offset(-7); newer.Click+=(_,_)=>Offset(7);
            var nav=new StackPanel {Orientation=Orientation.Horizontal,Spacing=1,Children={older,_todayButton,newer}};
            Body.Children.Add(Pair(_weekRange,nav)); Body.Children.Add(_week);
            Body.Children.Add(_listTitle); Body.Children.Add(_list);
            _input=new TextBox {PlaceholderText="写一条当天安排",MaxLength=AgendaBook.MaxText,MinWidth=0};
            UiKit.SetAutomationId(_input,"MoreCardCalendarInput"); UiKit.SetAutomationName(_input,"当天的本地安排");
            _input.KeyDown+=async (_,e)=>{if(e.Key==VirtualKey.Enter){e.Handled=true; await Save();} else if(e.Key==VirtualKey.Escape){ResetEditor();e.Handled=true;}};
            _commit=ActionButton("添加","MoreCardCalendarSave");
            _commit.Style=UiKit.ResourceStyle("AccentButtonStyle")??_commit.Style;
            _commit.Click+=async (_,_)=>await Save();
            _input.TextChanged+=(_,_)=>{_commit.IsEnabled=!string.IsNullOrWhiteSpace(_input.Text);};
            _commit.IsEnabled=false; Body.Children.Add(Pair(_input,_commit));
        }
        EndLayout();
    }
    private void Offset(int days)
    {
        var value=_selected.DayNumber+days;
        if(value>=DateOnly.FromDateTime(new DateTime(1900,1,1)).DayNumber && value<=DateOnly.FromDateTime(new DateTime(2199,12,31)).DayNumber)
            Choose(DateOnly.FromDayNumber(value));
    }
    private void Choose(DateOnly d)
    {
        if(d==_selected || State is null) return;
        var forward=d>_selected; _selected=d; ResetEditor(); Note(""); Show(State);
        _turn.Play(forward,MotionSettings.AnimationsEnabled);
    }
    private void ResetEditor()
    {
        _editing=null;
        if(_input is not null) _input.Text="";
        if(_commit is not null) _commit.Content="添加";
    }
    private async Task Save()
    {
        if(_input is null||State is null||Saving||string.IsNullOrWhiteSpace(_input.Text)) return;
        var date=_selected; var text=_input.Text; var id=_editing;
        if(id is null && (State.Items.Count(x=>x.Date==date)>=AgendaBook.MaxPerDay || State.Items.Length>=AgendaBook.MaxItems))
        {Note("已达到可保存的安排数量。");return;}
        if(await Change(s=>s.Save(date,text,id)) && date==_selected && _input.Text==text) ResetEditor();
    }
    protected override void AdaptWidth(double width)
    {
        _day.FontSize=ExpandedMode?32:width<140?20:27;
        _preview.Visibility=!ExpandedMode&&width<96?Visibility.Collapsed:Visibility.Visible;
    }
    protected override void Show(AgendaBook state)
    {
        if(ReferenceEquals(_lastBook,state)&&_lastPaint==_selected) return;
        _lastBook=state; _lastPaint=_selected;
        var d=_selected; var entries=state.Items.Where(x=>x.Date==d).ToArray();
        _day.Text=$"{d.Day:00}"; _heading.Text=$"{d.Month}月 · 周{Names[(int)d.DayOfWeek]}";
        _preview.Text=entries.FirstOrDefault()?.Title ?? (d==_today?"今天暂无安排":"当天暂无安排");
        ToolTipService.SetToolTip(_preview,_preview.Text);
        if(!ExpandedMode) return;
        var monday=AgendaBook.Monday(d); var sunday=monday.AddDays(6);
        _weekRange.Text=$"{monday.Month}/{monday.Day} – {sunday.Month}/{sunday.Day}";
        _todayButton!.IsEnabled=d!=_today;
        _week.Children.Clear();
        for(int i=0;i<7;i++){
            var day=monday.AddDays(i); var selected=day==d;
            var items=state.Items.Where(x=>x.Date==day).ToArray();
            var row=ActionButton("","MoreCardCalendarWeek"+i,$"{day.Month}月{day.Day}日 周{Names[(int)day.DayOfWeek]}，{items.Length}条安排");
            row.Style=UiKit.ResourceStyle("SubtleButtonStyle")??row.Style;
            row.MinWidth=0; row.MinHeight=30; row.HorizontalAlignment=HorizontalAlignment.Stretch; row.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            row.Padding=new Thickness(8,2,8,2); row.CornerRadius=new CornerRadius(6);
            var lab=Label($"周{Names[(int)day.DayOfWeek]}  {day.Day:00}",12,selected);
            var brief=Label(items.FirstOrDefault()?.Title??(day==_today?"今天":"—"),12,secondary:true);
            var inside=Columns(7); inside.ColumnDefinitions.Add(AutoColumn()); inside.ColumnDefinitions.Add(FillColumn());
            if(selected){CardDesign.Accent(lab);row.Background=UiKit.Solid(0x9281D3,38);}
            inside.Children.Add(lab); Grid.SetColumn(brief,1); inside.Children.Add(brief); row.Content=inside;
            row.Click+=(_,_)=>Choose(day); _week.Children.Add(row);
        }
        _listTitle.Text=$"{d.Month}月{d.Day}日的安排"; _list.Children.Clear();
        if(entries.Length==0) _list.Children.Add(Label("留白的一天。",12,secondary:true));
        foreach(var item in entries)
        {
            var title=Label(item.Title,13); AllowTwoLines(title);
            var actions=IconAction("\uE712","MoreCardCalendarActions","操作："+item.Title);
            var menu=new MenuFlyout(); var edit=new MenuFlyoutItem{Text="编辑"}; var remove=new MenuFlyoutItem{Text="删除"};
            edit.Click+=(_,_)=>{_editing=item.Id; _input!.Text=item.Title; _commit!.Content="保存"; _input.Focus(FocusState.Programmatic);};
            remove.Click+=async (_,_)=>{if(await Change(s=>s.Delete(item.Id)) && _editing==item.Id)ResetEditor();};
            menu.Items.Add(edit);menu.Items.Add(remove);actions.Flyout=menu; _list.Children.Add(Pair(title,actions));
        }
    }
    protected override void OnWidgetTick(DateTimeOffset now,double seconds)
    {
        var date=DateOnly.FromDateTime(now.LocalDateTime);
        if(date==_today) return;
        bool follow=_selected==_today; _today=date; _lastPaint=null;
        if(follow) { _selected=date;ResetEditor(); } if(State is { } s)Show(s);
    }
    protected override void OnDeactivated(){base.OnDeactivated();_turn.Stop();}
}
