#nullable enable
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using TubaWinUi3.PluginSdk;
using Windows.Foundation;

internal sealed class CountedGrid : Grid
{
    internal int MeasureCount,ArrangeCount;
    internal double MeasureMs,ArrangeMs;
    protected override Size MeasureOverride(Size bounds)
    {
        var t=System.Diagnostics.Stopwatch.GetTimestamp();MeasureCount++;
        try{return base.MeasureOverride(bounds);}
        finally{MeasureMs+=System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds;}
    }
    protected override Size ArrangeOverride(Size bounds)
    {
        var t=System.Diagnostics.Stopwatch.GetTimestamp();ArrangeCount++;
        try{return base.ArrangeOverride(bounds);}
        finally{ArrangeMs+=System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds;}
    }
    internal void Reset(){MeasureCount=ArrangeCount=0;MeasureMs=ArrangeMs=0;}
}
internal static partial class Program
{
    static CountedGrid? tailHost; static int layoutEvents,viewChanges,sizeEvents;
    static TimeSpan phasePause,phaseCpu;
    static object? TailSnapshot()=>tailHost is null?null:new {
        parentMeasures=tailHost.MeasureCount,parentArranges=tailHost.ArrangeCount,
        measureMs=Math.Round(tailHost.MeasureMs,2),arrangeMs=Math.Round(tailHost.ArrangeMs,2),
        layoutEvents,viewChanges,sizeEvents,
        pauseMs=(GC.GetTotalPauseDuration()-phasePause).TotalMilliseconds,
        cpuMs=(Self.TotalProcessorTime-phaseCpu).TotalMilliseconds
    };
    static async Task TailGate(Dictionary<string,PluginWidgetDefinition> items,string fixture,Window win,Grid surface)
    {
        var wrapper=tailHost=new CountedGrid{Width=360,Height=240};
        surface.Children.Add(wrapper);
        wrapper.LayoutUpdated+=(_,_)=>layoutEvents++;
        wrapper.SizeChanged+=(_,_)=>sizeEvents++;
        IPluginWidgetView? cur=null;
        FrameworkElement Open(string id,bool big,bool active=true)
        {
            shown=id+(big?":big":":small");
            wrapper.Children.Clear();cur?.Dispose();
            cur=items[id].CreateView!(new PluginWidgetContext("tail-"+id,fixture,big){Expand=()=>{},Collapse=()=>{}});
            var e=(FrameworkElement)cur.Content;wrapper.Children.Add(e);cur.SetActive(active);
            return e;
        }
        async Task Measure(string key,int ms,Action<double,int>? tick)
        {
            wrapper.Reset();layoutEvents=viewChanges=sizeEvents=0;phasePause=GC.GetTotalPauseDuration();phaseCpu=Self.TotalProcessorTime;
            await RunFrames(key,ms,tick);
        }
        async Task Pet(int round)
        {
            wrapper.Width=190;wrapper.Height=142;
            var p=Open("pet-card",false);surface.UpdateLayout();await Task.Delay(230);
            Vector3 Move(double ms)=>new((float)(18*Math.Sin(ms*.008)),(float)(12*Math.Cos(ms*.009)),0);
            await Measure("pet-cold-ui-"+round,1400,(ms,i)=>p.Translation=Move(ms));
            p.Translation=Vector3.Zero;await Task.Delay(250);
            await Measure("pet-warm-ui-"+round,1400,(ms,i)=>p.Translation=Move(ms));
            p.Translation=Vector3.Zero;await Task.Delay(250);
            var v=ElementCompositionPreview.GetElementVisual(p);
            await Measure("pet-warm-compositor-"+round,1400,(ms,i)=>v.Offset=Move(ms));
            v.Offset=Vector3.Zero;
            await Measure("pet-animated-idle-"+round,1150,null);
        }
        ScrollViewer? Scroll(DependencyObject o)
        {
            if(o is ScrollViewer sv)return sv;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(o);i++){var node=Scroll(VisualTreeHelper.GetChild(o,i));if(node is not null)return node;}
            return null;
        }
        async Task Habit(int round)
        {
            wrapper.Width=300;wrapper.Height=170;
            var panel=Open("daily-habit-card",true);surface.UpdateLayout();await Task.Delay(90);
            var sc=Scroll(panel)??throw new Exception("No scrolling habit surface");
            sc.ViewChanged+=(_,_)=>viewChanges++;
            if(sc.ScrollableHeight<1)throw new Exception("Habit probe requires actual scrollable content");
            await Measure("habit-cold-drag-"+round,1400,(ms,i)=>sc.ChangeView(null,sc.ScrollableHeight*(.5-.5*Math.Cos(ms*.006)),null,true));
            await Task.Delay(300);
            await Measure("habit-warm-drag-"+round,1400,(ms,i)=>sc.ChangeView(null,sc.ScrollableHeight*(.5-.5*Math.Cos(ms*.006)),null,true));
            int prior=-1;
            await Measure("habit-native-animate-"+round,1750,(ms,i)=>{int k=(int)(ms/550);if(k==prior)return;prior=k;sc.ChangeView(null,k%2==0?0:sc.ScrollableHeight,null,false);});
        }
        async Task Switch(int round)
        {
            var types=new[]{"now-playing-card","weather-card","pet-card","daily-habit-card","wooden-fish-card"};
            int idx=-1;
            await Measure("rapid-switch-"+round,2400,(ms,i)=>{
                int k=(int)ms/150;if(k==idx)return;idx=k;Open(types[k%types.Length],(k/5)%2==1,false);
            });
        }
        for(int round=1;round<=2;round++){await Pet(round);await Habit(round);await Switch(round);}
        wrapper.Children.Clear();cur?.Dispose();surface.Children.Clear();
        File.WriteAllText(output,System.Text.Json.JsonSerializer.Serialize(new{qpcFrequency=System.Diagnostics.Stopwatch.Frequency,rows},new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine("PASS "+output);win.Close();Environment.Exit(0);
    }
}
