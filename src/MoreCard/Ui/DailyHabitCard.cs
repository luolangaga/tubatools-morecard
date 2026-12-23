using System.Globalization;
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Windows.System;
using MoreCard.Core.Routines;

namespace MoreCard.Ui;

internal sealed class DailyHabitCard : RoutineCard<HabitBook>
{
    private static readonly string[] Glyphs=["\uE7E9","\uEADA","\uE8F1","\uE73E"];
    private readonly TextBlock _summary=Label("",12,secondary:true);
    private readonly TextBlock _empty=Label("还没有习惯，展开后添加。",12,secondary:true);
    private readonly StackPanel _list=new(){Spacing=5};
    private readonly List<Row> _rows=[];
    private int[] _active=[];
    private int _current=-1;
    private DateOnly _today=Today();
    private readonly Button? _cycle, _add, _archiveMenu;
    private FrameworkElement? _editor;
    private readonly TextBox? _title,_target,_unit,_count;
    private TextBlock? _editorCaption,_validation;
    private Button? _save;
    private int? _editing;
    private int _originalCount;
    private DateOnly _editorDay;

    private sealed class Row
    {
        public int Index;
        public required Grid Layout; public required FontIcon Glyph; public required TextBlock Name,Detail,Streak;
        public required Border Fill; public required Button Plus; public Button? Edit;
        public double Ratio=-1;
    }
    private static DateOnly Today()=>DateOnly.FromDateTime(DateTime.Today);
    public DailyHabitCard(string path,string instanceId,bool expanded,Action expand)
        :base(path,instanceId,"habits",expanded,"每日习惯","\uE73E",expand,3)
    {
        if(expanded)
        {
            _add=ActionButton("＋ 添加习惯","MoreCardHabitAdd");
            _add.MinWidth=0; _add.IsEnabled=false; _add.Click+=(_,_)=>OpenEditor(null);
            Body.Children.Add(Pair(CardBrand.Leading(_summary,"daily-habit-card",28),_add));
            var form=new StackPanel {Spacing=7};_editorCaption=Label("编辑习惯",15,true);form.Children.Add(_editorCaption);
            _title=Input("习惯名称","例如：练琴","MoreCardHabitName",36);
            _target=Input("每日目标","1–9999","MoreCardHabitTarget",4);
            _unit=Input("单位","例如：次、杯、分钟","MoreCardHabitUnit",8);
            _count=Input("今日已完成","0–9999","MoreCardHabitCount",4);
            form.Children.Add(_title);
            var two=Columns(6);two.ColumnDefinitions.Add(FillColumn());two.ColumnDefinitions.Add(FillColumn());
            two.Children.Add(_target);Grid.SetColumn(_unit,1);two.Children.Add(_unit);form.Children.Add(two);
            form.Children.Add(_count);
            _validation=Label("",11,secondary:true);AllowTwoLines(_validation);form.Children.Add(_validation);
            _save=ActionButton("保存","MoreCardHabitSave");_save.Style=UiKit.ResourceStyle("AccentButtonStyle")??_save.Style;
            var cancel=ActionButton("取消","MoreCardHabitCancel");cancel.Click+=(_,_)=>CloseEditor();
            _save.Click+=async (_,_)=>await SaveEditor();form.Children.Add(Pair(_save,cancel));
            form.KeyDown+=async (_,e)=>{if(e.Key==VirtualKey.Escape){CloseEditor();e.Handled=true;}
                else if(e.Key==VirtualKey.Enter && e.OriginalSource is not Button){e.Handled=true;await SaveEditor();}};
            // A collapsed editor never enters the section animation sequence.
            _editor=new StackPanel {Children={Surface(form,10)}};_editor.Visibility=Visibility.Collapsed;Body.Children.Add(_editor);
            Body.Children.Add(_list); _empty.Text="添加第一项习惯，从今天开始。";Body.Children.Add(_empty);
            _archiveMenu=ActionButton("已归档","MoreCardHabitArchived");_archiveMenu.HorizontalAlignment=HorizontalAlignment.Left;
            _archiveMenu.Visibility=Visibility.Collapsed;var restore=new MenuFlyout();_archiveMenu.Flyout=restore;
            restore.Opening+=(_,_)=>{restore.Items.Clear();if(State is not { } state)return;
                for(int i=0;i<state.Tracks.Length;i++){var idx=i;var t=state.Tracks[idx];if(!t.Archived)continue;
                    var item=new MenuFlyoutItem{Text="恢复："+t.Title(idx),IsEnabled=_active.Length<HabitBook.MaxActive};
                    item.Click+=async (_,_)=>await Change(s=>s.Archive(idx,false));restore.Items.Add(item);}};
            Body.Children.Add(_archiveMenu);
        }
        else
        {
            Body.Spacing=1;var row=Make(0,false);_rows.Add(row);_list.Children.Add(row.Layout);Body.Children.Add(_list);Body.Children.Add(_empty);
            _cycle=ActionButton("切换习惯","MoreCardHabitNext");_cycle.Style=UiKit.ResourceStyle("SubtleButtonStyle")??_cycle.Style;
            _cycle.MinWidth=0;_cycle.MinHeight=26;_cycle.Padding=new Thickness(4,0,4,0);
            _cycle.Click+=(_,_)=>{if(_active.Length==0||State is not {} s)return;
                _current=_active[(Array.IndexOf(_active,_current)+1)%_active.Length];row.Ratio=-1;Show(s);PlayMotion(row.Name,170);};
            Body.Children.Add(Pair(_cycle,OpenDetails("MoreCardHabitDetails","展开：添加或编辑习惯")));
        }
        EndLayout();Show(new HabitBook());
    }
    private static TextBox Input(string header,string placeholder,string id,int max)
    {
        var t=new TextBox{Header=header,PlaceholderText=placeholder,MaxLength=max,MinWidth=0};
        UiKit.SetAutomationId(t,id);UiKit.SetAutomationName(t,header);return t;
    }
    private void CloseEditor()
    {
        if(_editor is null)return;_editor.Visibility=Visibility.Collapsed;_editing=null;
    }
    private void OpenEditor(int? idx)
    {
        if(_editor is null || State is not { } s || Saving) return;
        if(idx.HasValue && (idx<0||idx>=s.Tracks.Length||s.Tracks[idx.Value].Archived))return;
        _editing=idx;_editorDay=Today();_validation!.Visibility=Visibility.Collapsed;
        var track=idx.HasValue?s.Tracks[idx.Value]:new HabitTrack();var d=track.Day(_editorDay);
        _title!.Text=idx.HasValue?track.Title(idx.Value):"";
        _unit!.Text=idx.HasValue?track.UnitText(idx.Value):"次";_target!.Text=d.Goal.ToString(CultureInfo.CurrentCulture);
        _originalCount=d.Count;_count!.Text=d.Count.ToString(CultureInfo.CurrentCulture);
        _editorCaption!.Text=idx.HasValue?"编辑习惯":"添加习惯";
        _editor.Visibility=Visibility.Visible;_editor.StartBringIntoView();_title.Focus(FocusState.Programmatic);
        if(idx.HasValue)_title.SelectAll();
    }
    private async Task SaveEditor()
    {
        if(_editor?.Visibility!=Visibility.Visible||Saving||State is null)return;
        var day=Today();if(day!=_editorDay){OpenEditor(_editing);Error("已跨日，请核对今天的次数后保存。");return;}
        var title=_title!.Text.Trim();var unit=_unit!.Text.Trim();
        if(title.Length==0||unit.Length==0){Error("请填写名称和单位。");return;}
        if(!int.TryParse(_target!.Text.Trim(),out var n)||n<1||n>HabitBook.MaxValue){Error("每日目标请输入 1 到 9999 的整数。");return;}
        if(!int.TryParse(_count!.Text.Trim(),out var count)||count<0||count>HabitBook.MaxValue){Error("今日已完成请输入 0 到 9999 的整数。");return;}
        var id=_editing;var changed=await Change(s=>s.SaveHabit(id,title,unit,n,count==_originalCount?null:count,day));
        if(changed)CloseEditor();else if(IsActive&&_editor?.Visibility==Visibility.Visible)Error("没有保存，请检查习惯数量或重试。");
    }
    private void Error(string msg){if(_validation is null)return;_validation.Text=msg;_validation.Visibility=Visibility.Visible;}
    private Row Make(int index,bool expanded)
    {
        var g=new Grid{RowSpacing=2};for(int i=0;i<3;i++)g.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var icon=new FontIcon{FontSize=expanded?17:13,Foreground=UiKit.AccentText,Glyph=Glyphs[Math.Min(3,index)]};
        var title=Label("",expanded?16:13,true);title.VerticalAlignment=VerticalAlignment.Center;
        var head=Columns(4);head.ColumnDefinitions.Add(AutoColumn());head.ColumnDefinitions.Add(FillColumn());
        head.Children.Add(expanded?icon:CardBrand.Mark("daily-habit-card",19));Grid.SetColumn(title,1);head.Children.Add(title);
        var plus=IconAction("\uE710","MoreCardHabitPlus"+index,"打卡",true);
        var amount=Label("",12,true);var streak=Label("",11,secondary:true);
        var left=new StackPanel{Spacing=0,VerticalAlignment=VerticalAlignment.Center,Children={head,amount}};
        var fill=new Border{IsHitTestVisible=false,Background=UiKit.AccentFill,CornerRadius=new CornerRadius(3)};
        var bar=new Border{IsHitTestVisible=false,Height=5,Background=UiKit.CardStroke,CornerRadius=new CornerRadius(3),Child=fill};
        ElementCompositionPreview.GetElementVisual(fill).Scale=new(0,1,1);
        var row=new Row{Index=index,Layout=g,Glyph=icon,Name=title,Detail=amount,Streak=streak,Fill=fill,Plus=plus};
        var actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=2,VerticalAlignment=VerticalAlignment.Center};
        if(expanded)
        {
            var edit=ActionButton("编辑","MoreCardHabitEdit"+index);edit.MinWidth=0;edit.Padding=new Thickness(6,0,6,0);
            edit.Style=UiKit.ResourceStyle("SubtleButtonStyle")??edit.Style;
            edit.Click+=(_,_)=>OpenEditor(index);actions.Children.Add(edit);row.Edit=edit;
            var menu=new MenuFlyout();var undo=new MenuFlyoutItem{Text="撤销一次打卡"};
            undo.Click+=async (_,_)=>{var day=Today();await Change(s=>s.Adjust(index,day,-1));};
            var archive=new MenuFlyoutItem{Text="归档该习惯（保留记录）"};
            archive.Click+=async (_,_)=>await Change(s=>s.Archive(index,true));
            menu.Items.Add(undo);menu.Items.Add(archive);
            var options=IconAction("\uE712","MoreCardHabitOptions"+index,"撤销打卡或归档习惯");options.Flyout=menu;
            menu.Opening+=(_,_)=>undo.IsEnabled=State is {} s && s.Tracks[index].Day(Today()).Count>0;actions.Children.Add(options);
        }
        actions.Children.Add(plus);
        plus.Click+=async (_,_)=>{var idx=expanded?index:_current;var date=Today();if(idx<0)return;
            if(await Change(s=>idx>=s.Tracks.Length||s.Tracks[idx].Day(date).Count>=s.Tracks[idx].Day(date).Goal?s:s.Adjust(idx,date,1))) PlayMotion(plus,205,true);};
        g.Children.Add(Pair(left,actions));Grid.SetRow(bar,1);g.Children.Add(bar);
        Grid.SetRow(streak,2);g.Children.Add(streak);if(!expanded)streak.Visibility=Visibility.Collapsed;
        return row;
    }
    protected override void AdaptWidth(double width)
    {
        if(ExpandedMode)return;foreach(var r in _rows){r.Glyph.Visibility=width<114?Visibility.Collapsed:Visibility.Visible;r.Layout.RowSpacing=Pocket?0:2;}
    }
    protected override void Show(HabitBook s)
    {
        _today=Today();var ids=s.Visible();var revised=!ids.SequenceEqual(_active);_active=ids;
        if(!ids.Contains(_current))_current=ids.Length==0?-1:ids[0];
        _empty.Visibility=ids.Length==0?Visibility.Visible:Visibility.Collapsed;_list.Visibility=ids.Length==0?Visibility.Collapsed:Visibility.Visible;
        if(_cycle is not null)_cycle.IsEnabled=ids.Length>1;
        if(_add is not null)_add.IsEnabled=State!=null&&ids.Length<HabitBook.MaxActive&&s.Tracks.Length<HabitBook.MaxSlots;
        if(_archiveMenu is not null)_archiveMenu.Visibility=ids.Length==s.Tracks.Length?Visibility.Collapsed:Visibility.Visible;
        if(_editing is int edited && !ids.Contains(edited))CloseEditor();
        if(ExpandedMode && revised){_list.Children.Clear();_rows.Clear();foreach(var id in ids){var row=Make(id,true);_rows.Add(row);_list.Children.Add(Surface(row.Layout,9));}}
        _summary.Text=$"今日达标 {ids.Count(i=>{var d=s.Tracks[i].Day(_today);return d.Count>=d.Goal;})} / {ids.Length} 项";
        foreach(var row in _rows)
        {
            var idx=ExpandedMode?row.Index:_current;if(idx<0)continue;
            var t=s.Tracks[idx];var d=t.Day(_today);var title=t.Title(idx);row.Name.Text=title;
            row.Glyph.Glyph=Glyphs[Math.Min(3,idx)];row.Detail.Text=$"{d.Count} / {d.Goal} {t.UnitText(idx)}";
            var streak=t.Streak(_today);row.Streak.Text=streak>0?$"连续 {streak} 天":"完成今日目标，开启连续打卡";
            ToolTipService.SetToolTip(row.Name,title+" · "+row.Streak.Text);
            bool done=d.Count>=d.Goal;row.Plus.IsEnabled=State!=null&&!done;
            if(row.Plus.Content is FontIcon mark)mark.Glyph=done?"\uE73E":"\uE710";
            UiKit.SetAutomationName(row.Plus,title+(done?"已达标":"打卡"));
            if(row.Edit is not null)UiKit.SetAutomationName(row.Edit,"编辑习惯："+title);
            row.Fill.Background=(idx%3) switch {0=>UiKit.Solid(0x36A4B8),1=>UiKit.Solid(0xD78A48),_=>UiKit.Solid(0x8972C7)};
            var ratio=Math.Clamp((double)d.Count/Math.Max(1,d.Goal),0,1);if(Math.Abs(ratio-row.Ratio)<.0001)continue;
            var v=ElementCompositionPreview.GetElementVisual(row.Fill);
            if(row.Ratio>=0&&IsActive&&MotionSettings.AnimationsEnabled&&row.Fill.IsLoaded)
            {
                var a=v.Compositor.CreateVector3KeyFrameAnimation();a.Duration=TimeSpan.FromMilliseconds(230);
                a.InsertExpressionKeyFrame(0,"this.StartingValue");a.InsertKeyFrame(1,new Vector3((float)ratio,1,1),v.Compositor.CreateCubicBezierEasingFunction(new(.15f,.8f),new(.3f,1)));v.StartAnimation("Scale",a);
            }
            else{v.StopAnimation("Scale");v.Scale=new((float)ratio,1,1);}
            row.Ratio=ratio;
        }
    }
    protected override void OnWidgetTick(DateTimeOffset now,double seconds){if(_today!=Today()&&State is {} s)Show(s);}
    protected override void OnDeactivated(){base.OnDeactivated();foreach(var row in _rows){var v=ElementCompositionPreview.GetElementVisual(row.Fill);v.StopAnimation("Scale");v.Scale=new((float)Math.Max(0,row.Ratio),1,1);}}
}
