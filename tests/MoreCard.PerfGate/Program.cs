using System.Runtime.InteropServices.WindowsRuntime;
#nullable enable
using System.Reflection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TubaWinUi3.PluginSdk;
using Windows.Foundation;

public class CaptureHost : DispatchProxy
{
    public List<PluginWidgetDefinition> Widgets { get; } = new();

    protected override object? Invoke(MethodInfo? target, object?[]? args)
    {
        if (target?.Name == "RegisterWidget" && args?[0] is PluginWidgetDefinition definition)
        {
            Widgets.Add(definition);
            return null;
        }
        throw new NotSupportedException(target?.Name);
    }
}


internal static partial class Program
{
    static readonly System.Diagnostics.Stopwatch Clock=System.Diagnostics.Stopwatch.StartNew();
    static readonly System.Diagnostics.Process Self=System.Diagnostics.Process.GetCurrentProcess();
    static string output="",phase=""; static List<object> rows=new(); static List<double> intervals=new(), work=new(), renders=new();
    static OwnWindowCadence? cadence;static long last; static double lastFrame; static int frames;
    static Action<double,int>? step;static Exception? pending;
    static string shown=""; static List<object> outliers=new();
    static double T=>Clock.Elapsed.TotalMilliseconds;
    [STAThread] static void Main(string[] args){
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_=>{SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));new Gate.ProbeApp(()=>Run(args));});
    }
    static object Stats(List<double> d){
        var a=d.Order().ToArray();double P(double q)=>a.Length==0?0:Math.Round(a[(int)Math.Clamp(Math.Ceiling(q*a.Length)-1,0,a.Length-1)],3);
        return new{n=a.Length,p50=P(.5),p95=P(.95),p99=P(.99),max=P(1),over16_67=a.Count(v=>v>1000.0/60),over20=a.Count(v=>v>20),over33=a.Count(v=>v>33.4),over100=a.Count(v=>v>100)};
    }
    static void Before(object? s,object a){
        try{var now=System.Diagnostics.Stopwatch.GetTimestamp();if(last!=0){var lag=System.Diagnostics.Stopwatch.GetElapsedTime(last,now).TotalMilliseconds;intervals.Add(lag);if(lag>20)outliers.Add(new{kind="callback",atMs=Math.Round(T-lastFrame,1),ms=Math.Round(lag,1),view=shown,diag=TailSnapshot()});}last=now;var before=T;step?.Invoke(before-lastFrame,frames++);work.Add(T-before);}
        catch(Exception e){pending=e;step=null;}
    }
    static void After(object? s,Microsoft.UI.Xaml.Media.RenderedEventArgs a){ var ms=a.FrameDuration.TotalMilliseconds;renders.Add(ms);if(ms>20)outliers.Add(new{kind="XAML",atMs=Math.Round(T-lastFrame,1),ms=Math.Round(ms,1),view=shown,diag=TailSnapshot()}); }
    static async Task RunFrames(string name,int ms,Action<double,int>? update){
        phase=name;outliers.Clear();intervals.Clear();work.Clear();renders.Clear();frames=0;last=0;step=update;pending=null;lastFrame=T;
        var cpu=Self.TotalProcessorTime;var pause=GC.GetTotalPauseDuration();var gc=new[]{GC.CollectionCount(0),GC.CollectionCount(1),GC.CollectionCount(2)};long alloc=GC.GetTotalAllocatedBytes(false),qpc=System.Diagnostics.Stopwatch.GetTimestamp();
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering+=Before;
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendered+=After;
        try{await Task.Delay(ms);}finally{Microsoft.UI.Xaml.Media.CompositionTarget.Rendering-=Before;Microsoft.UI.Xaml.Media.CompositionTarget.Rendered-=After;step=null;}
        if(pending!=null)throw pending;
        var elapsed=T-lastFrame;var row=new{phase=name,qpc,finishQpc=System.Diagnostics.Stopwatch.GetTimestamp(),elapsed=Math.Round(elapsed,1),cpuMs=Math.Round((Self.TotalProcessorTime-cpu).TotalMilliseconds,1),windowCaptureIntervalsMs=cadence is null?null:Stats(cadence.ForPeriod(qpc,System.Diagnostics.Stopwatch.GetTimestamp())),allocatedBytes=GC.GetTotalAllocatedBytes(false)-alloc,gcPauseMs=(GC.GetTotalPauseDuration()-pause).TotalMilliseconds,gcCollections=new[]{GC.CollectionCount(0)-gc[0],GC.CollectionCount(1)-gc[1],GC.CollectionCount(2)-gc[2]},callbackIntervalsMs=Stats(intervals),xamlRenderDurationMs=Stats(renders),uiWorkMs=Stats(work),diagnostics=TailSnapshot(),outliers=outliers.ToArray()}; rows.Add(row);Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(row));
    }
    static async void Run(string[] args){try{
        output=Path.GetFullPath(args[2]);Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var seed=Path.GetFullPath(args[1]);if(!Directory.Exists(seed))throw new DirectoryNotFoundException("Isolated fixture directory required");
        var fix=Path.Combine(Path.GetDirectoryName(output)!,"fixture-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(fix);
        File.WriteAllText(Path.Combine(fix,"weather-cities.json"),"""{"cities":[],"selected":0,"locationAttempted":true}""");
        double init=T;
        var asm=Assembly.LoadFrom(Path.GetFullPath(args[0]));var plug=(ITubaPlugin)Activator.CreateInstance(asm.GetType("MoreCard.MoreCardPlugin")!)!;
        var cap=DispatchProxy.Create<IPluginHost,CaptureHost>();plug.Register(cap);var defs=((CaptureHost)(object)cap).Widgets;
        var items=defs.ToDictionary(d=>d.Id);double register=T-init;
        var win=new Window{Title="MoreCard / independent render benchmark"};win.AppWindow.IsShownInSwitchers=false;win.AppWindow.Move(new Windows.Graphics.PointInt32(-12000,-12000));win.AppWindow.Resize(new Windows.Graphics.SizeInt32(1250,900));
        var surface=new Grid();win.Content=surface;win.AppWindow.Show(false);await Task.Delay(600);
        if(args.Contains("--own-window-cadence"))cadence=OwnWindowCadence.Open(WinRT.Interop.WindowNative.GetWindowHandle(win));
        if(args.Contains("--tail")) {await TailGate(items,fix,win,surface);return;}
        var cold=new Dictionary<string,double>();var warm=new Dictionary<string,List<double>>();
        IPluginWidgetView New(string key,bool big)=>items[key].CreateView!(new PluginWidgetContext("perf-"+key,fix,big){Expand=()=>{},Collapse=()=>{}});
        for(int pass=0;pass<5;pass++)foreach(var def in defs)foreach(var big in new[]{false,true}){
            string key=def.Id+(big?":big":":small");double began=T;using var v=New(def.Id,big);var e=(FrameworkElement)v.Content;
            var tile=new Grid{Width=big?544:180,Height=big?362:120};tile.Children.Add(e);surface.Children.Add(tile);tile.Measure(new Size(tile.Width,tile.Height));tile.Arrange(new Rect(0,0,tile.Width,tile.Height));surface.UpdateLayout();
            double took=T-began;if(pass==0)cold[key]=Math.Round(took,2);else{if(!warm.TryGetValue(key,out var list))warm[key]=list=new();list.Add(took);}surface.Children.Remove(tile);await Task.Delay(8);
        }
        rows.Add(new{phase="construction",registrationMs=register,cold,warm=warm.ToDictionary(kv=>kv.Key,kv=>Stats(kv.Value))});
        IPluginWidgetView? cur=null;var host=new Grid{Width=360,Height=210};surface.Children.Add(host);
        FrameworkElement Show(string id,bool big=false){shown=id+(big?":big":":small");if(cur!=null){host.Children.Clear();cur.Dispose();}cur=New(id,big);var e=(FrameworkElement)cur.Content;host.Children.Add(e);return e;}
        var track=Show("now-playing-card",true);host.Width=550;host.Height=356;surface.UpdateLayout();await Task.Delay(250);
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var bars=track.GetType().GetField("_levelBars",flags)!.GetValue(track)!;var feed=bars.GetType().GetMethod("Paint")!.CreateDelegate<Samples>(bars);
        var turn=track.GetType().GetField("_turntable",flags)!.GetValue(track)!;turn.GetType().GetMethod("Transport",flags)!.Invoke(turn,new object[]{true,true});
        var signal=new float[16];await RunFrames("vinyl-bars",1750,(ms,i)=>{if(i%2==0){for(int j=0;j<16;j++)signal[j]=(float)(.47+.45*Math.Sin(i*.12+j*.4));feed(signal);}});
        await RunFrames("resize-playing",1750,(ms,i)=>{host.Width=340+84*Math.Sin(ms*.004);host.Height=230+38*Math.Sin(ms*.005);});
        var pet=Show("pet-card");cur!.SetActive(true);host.Width=190;host.Height=142;surface.UpdateLayout();await Task.Delay(230);
        await RunFrames("pet-move",1300,(ms,i)=>{pet.Translation=new((float)(18*Math.Sin(ms*.008)),(float)(12*Math.Cos(ms*.009)),0);});
        var types=new[]{"now-playing-card","weather-card","pet-card","daily-habit-card","wooden-fish-card"};
        int idx=-1;await RunFrames("switch-face",2400,(ms,i)=>{int k=(int)ms/150;if(k!=idx){idx=k;Show(types[k%types.Length],(k/5)%2==1);}});
        var wx=Show("weather-card");cur!.SetActive(true);host.Width=210;host.Height=145;surface.UpdateLayout();await Task.Delay(140);
        var wxt=wx.GetType();var make=wxt.GetMethod("MakePanel",flags)!;var transition=wxt.GetMethod("Transition",flags)!;
        var placeType=make.GetParameters()[0].ParameterType;
        var cities=new[]{"成都","上海","北京"}.Select(n=>Activator.CreateInstance(placeType,n,"演示城市",30d,105d)).ToArray();idx=-1;
        await RunFrames("weather-swipe",1600,(ms,i)=>{int k=(int)ms/390;if(k!=idx){idx=k;transition.Invoke(wx,new object?[]{make.Invoke(wx,new[]{cities[k%cities.Length]}),(k%2==0?1:-1),0d});}});
        var fish=Show("wooden-fish-card");host.Width=210;host.Height=145;surface.UpdateLayout();await Task.Delay(100);
        var impact=fish.GetType().GetField("_impact",flags)!.GetValue(fish)!;var strike=impact.GetType().GetMethod("Strike",flags)!;idx=-1;
        await RunFrames("woodfish-rapid-visual",1200,(ms,i)=>{int k=(int)ms/120;if(k!=idx){idx=k;strike.Invoke(impact,new object[]{new Point(60,48),k+1});}});
        var habit=Show("daily-habit-card",true);cur!.SetActive(true);host.Width=300;host.Height=170;surface.UpdateLayout();await Task.Delay(90);
        ScrollViewer? Scroll(DependencyObject o){ if(o is ScrollViewer sv)return sv;for(int i=0;i<Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(o);i++){var a=Scroll(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(o,i));if(a!=null)return a;}return null;}
        var sc=Scroll(habit)??throw new Exception("Missing active expanded scroll host");
        await RunFrames("habit-scroll",1200,(ms,i)=>sc.ChangeView(null,sc.ScrollableHeight*(.5-.5*Math.Cos(ms*.006)),null,true));
        // Functional smoke: deferred editor must still restore state, enable inputs,
        // commit a long duration, and survive closing between preparation turns.
        var timer=Show("timer-card",true);host.Width=400;host.Height=340;cur!.SetActive(true);surface.UpdateLayout();
        var tt=timer.GetType();var dById=static (DependencyObject n,string id)=>FindId(n,id);
        Button? apply=null;var waitAt=T;
        do{ await Task.Delay(25);apply=(Button?)dById(timer,"MoreCardDurationApply"); }while((apply==null||!apply.IsEnabled)&&T-waitAt<4000);
        if(apply?.IsEnabled!=true)throw new InvalidOperationException("Duration form not ready");
        ((NumberBox)dById(timer,"MoreCardDurationHours")!).Value=1;((NumberBox)dById(timer,"MoreCardDurationMinutes")!).Value=2;((NumberBox)dById(timer,"MoreCardDurationSeconds")!).Value=3;
        var peer=new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(apply);
        ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke)).Invoke();
        var label=(TextBlock)dById(timer,"MoreCardDurationRemaining")!;waitAt=T;
        while(!label.Text.EndsWith("1:02:03",StringComparison.Ordinal)&&T-waitAt<4000)await Task.Delay(25);
        if(!label.Text.EndsWith("1:02:03",StringComparison.Ordinal))throw new InvalidOperationException("Duration setting was not applied: "+label.Text);
        rows.Add(new{phase="timer-form-edit",result="PASS",readout=label.Text});
        Show("timer-card",true);Show("pet-card"); // unload a not-yet-materialized editor
        // A rapidly discarded pet pane must not hydrate after unload. A sustained
        // pane must hydrate *all* original actions and persist an actual feeding.
        var petDetails=Show("pet-card",true);host.Width=520;host.Height=320;cur!.SetActive(true);surface.UpdateLayout();
        var petAt=T;Button? feedPet=null;var petText=(TextBlock?)FindId(petDetails,"PetBigMessage");
        while(T-petAt<4000){
            feedPet=FindId(petDetails,"PetBigAction_feed") as Button;
            if(feedPet is not null && FindId(petDetails,"PetBigBuySnack") is Button && petText is not null && petText.Text!="正在唤醒小猫…")break;
            await Task.Delay(15);
        }
        if(feedPet is null || FindId(petDetails,"PetBigBuySnack") is not Button) throw new Exception("Pet actions/shop not hydrated");
        var petReady=T-petAt;var petPeer=new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(feedPet);
        ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)petPeer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke)).Invoke();
        var saved=Path.Combine(fix,"pet.json");
        var saveAt=T;while(!File.Exists(saved)&&T-saveAt<3000)await Task.Delay(20);
        if(!File.Exists(saved))throw new Exception("Real pet Feed did not persist in isolated fixture");
        rows.Add(new{phase="pet-form-feed",result="PASS",readyMs=Math.Round(petReady,1)});
        Show("pet-card",true);Show("timer-card");
        host.Children.Clear();cur?.Dispose();surface.Children.Clear();
        var city=asm.GetType("MoreCard.Core.Weather.CitySearchIndex")!;
        var find=city.GetMethod("FindAsync",BindingFlags.NonPublic|BindingFlags.Static)!;
        var samples=new List<object>();int run=0;
        foreach(var key in new[]{"北京","beijing","bei jing","上海","shanghai","重庆","成都","chengdu","新加坡","singapore","北京","错误的城市名称"}){
            double st=T;var qt=(Task)find.Invoke(null,new object[]{key,CancellationToken.None})!;await qt;
            var list=(System.Collections.IEnumerable)qt.GetType().GetProperty("Result")!.GetValue(qt)!;
            var names=list.Cast<object>().Select(x=>(string)x.GetType().GetProperty("Name")!.GetValue(x)!).ToArray();
            samples.Add(new{index=run++,key,names,ms=T-st});
        }
        rows.Add(new{phase="city-index",samples});
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);File.WriteAllText(output,System.Text.Json.JsonSerializer.Serialize(new{qpcFrequency=System.Diagnostics.Stopwatch.Frequency,rows},new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine("PASS "+output);cadence?.Dispose();win.Close();Environment.Exit(0);
    }catch(Exception e){Console.Error.WriteLine(e);Environment.Exit(1);}}
    static FrameworkElement? FindId(DependencyObject o,string id){
        if(o is FrameworkElement fe && Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(fe)==id)return fe;
        for(int i=0;i<Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(o);i++){
            var found=FindId(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(o,i),id);if(found!=null)return found;
        }
        return null;
    }
    delegate void Samples(ReadOnlySpan<float> v);
}
namespace Gate {
public partial class ProbeApp : Application {
    readonly Action verify;
    public ProbeApp(Action verify) { this.verify=verify; InitializeComponent(); }
    protected override void OnLaunched(LaunchActivatedEventArgs args) { DispatcherQueue.GetForCurrentThread().TryEnqueue(()=>verify()); }
}}
