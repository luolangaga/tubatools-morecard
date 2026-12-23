using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Windows.UI.ViewManagement;
using MoreCard.Core.Routines;

namespace MoreCard.Ui;

// Common presentation/lifecycle for the three personal-routine widgets.
internal abstract class RoutineCard<T> : EverydayCard where T:class,new()
{
    private readonly RoutineFile<T> _file;
    private readonly TextBlock _status=Label("",11,secondary:true);
    private readonly Action _expand;
    protected T? State { get; private set; }
    protected bool Saving { get; private set; }
    protected readonly UISettings MotionSettings = new();
    protected RoutineCard(string path,string id,string kind,bool expanded,string title,string glyph,Action expand,double interval=2)
        : base(path,expanded,title,glyph,interval)
    {
        _file=RoutineFile<T>.Open(path,kind,id); _expand=expand;
        _status.Visibility=Visibility.Collapsed; AllowTwoLines(_status);
        AutomationProperties.SetLiveSetting(_status,AutomationLiveSetting.Polite);
    }
    protected void EndLayout() => Body.Children.Add(_status);
    protected void Note(string text)
    {
        _status.Text=text; _status.Visibility=text.Length==0?Visibility.Collapsed:Visibility.Visible;
    }
    protected Button IconAction(string glyph,string id,string caption,bool accent=false)
    {
        var b=ActionButton("",id,caption);
        b.Content=new FontIcon { Glyph=glyph,FontSize=14 };
        b.Style=UiKit.ResourceStyle(accent?"AccentButtonStyle":"SubtleButtonStyle") ?? b.Style;
        b.MinWidth=0; b.Width=32; b.MinHeight=0; b.Height=30; b.Padding=new Thickness(0);
        ToolTipService.SetToolTip(b,caption); return b;
    }
    protected Button OpenDetails(string id,string caption)
    {
        var b=IconAction("\uE8A7",id,caption); b.Click+=(_,_)=>_expand(); return b;
    }
    protected static Grid Pair(FrameworkElement leading,FrameworkElement trailing)
    {
        var g=Columns(4); g.ColumnDefinitions.Add(FillColumn()); g.ColumnDefinitions.Add(AutoColumn());
        g.Children.Add(leading); Grid.SetColumn(trailing,1); g.Children.Add(trailing); return g;
    }
    protected virtual Task BeforeRender(T state) => Task.CompletedTask;
    protected override async Task RefreshDataAsync(bool firstLoad)
    {
        if(Saving) return;
        var s=await _file.Read();
        if(!IsActive||IsDisposed||Saving) return;
        var changed=!ReferenceEquals(State,s);
        State=s;
        if(changed||firstLoad) Show(s);
        await BeforeRender(s);
    }
    protected async Task<bool> Change(Func<T,T> edit)
    {
        if(!IsActive||IsDisposed||Saving||State is null) return false;
        Saving=true;
        try
        {
            var previous=State;
            var s=await _file.Change(edit);
            if(!IsActive||IsDisposed) return false;
            State=s; Note(""); Show(s); return !ReferenceEquals(s,previous);
        }
        catch(IOException){ if(IsActive) Note("暂时无法保存，请重试。"); return false; }
        catch(UnauthorizedAccessException){ if(IsActive) Note("此位置无法写入。"); return false; }
        finally{Saving=false;}
    }
    protected abstract void Show(T state);
}

// Finite compositor animation around the paper's bound edge. No dispatcher frame loops.
internal sealed class SheetTurn
{
    private readonly FrameworkElement _sheet;
    public SheetTurn(FrameworkElement sheet) => _sheet=sheet;
    public void Play(bool forward,bool animate)
    {
        if(!_sheet.IsLoaded) return;
        var v=ElementCompositionPreview.GetElementVisual(_sheet); Stop();
        if(!animate) return;
        v.RotationAxis=Vector3.UnitX;
        v.CenterPoint=new Vector3((float)_sheet.ActualWidth/2,forward?0:(float)_sheet.ActualHeight,0);
        var ease=v.Compositor.CreateCubicBezierEasingFunction(new Vector2(.15f,.85f),new Vector2(.25f,1));
        var arc=v.Compositor.CreateScalarKeyFrameAnimation(); arc.Duration=TimeSpan.FromMilliseconds(290);
        arc.InsertKeyFrame(0,forward?-55:55); arc.InsertKeyFrame(1,0,ease);
        var shade=v.Compositor.CreateScalarKeyFrameAnimation(); shade.Duration=arc.Duration;
        shade.InsertKeyFrame(0,.52f); shade.InsertKeyFrame(.72f,.97f,ease); shade.InsertKeyFrame(1,1);
        v.StartAnimation("RotationAngleInDegrees",arc); v.StartAnimation("Opacity",shade);
    }
    public void Stop()
    {
        if(!_sheet.IsLoaded) return;
        var v=ElementCompositionPreview.GetElementVisual(_sheet);
        v.StopAnimation("RotationAngleInDegrees"); v.StopAnimation("Opacity");
        v.RotationAngleInDegrees=0; v.Opacity=1;
    }
}

