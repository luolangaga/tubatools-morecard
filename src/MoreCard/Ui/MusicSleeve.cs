using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace MoreCard.Ui;

/// <summary>One album jacket, not a set of nested player cards. The two pigment
/// stops are derived from the current thumbnail and are never recycled across tracks.</summary>
internal sealed class MusicSleeve : Grid
{
    private Color _pigment = UiKit.Color(0x7967DC);
    private readonly GradientStop _start = new() { Offset=0 };
    private readonly GradientStop _end = new() { Offset=1 };
    private readonly Border _skin = new() { IsHitTestVisible=false };
    private readonly bool _large;
    private readonly Border _previous=new() {IsHitTestVisible=false};
    private readonly GradientStop _prevStart=new(){Offset=0},_prevEnd=new(){Offset=1};
    public event Action<Color,bool,bool>? PaletteChanged;
    private readonly AccessibilitySettings _contrast = new();
    internal MusicSleeve(bool large)
    {
        _large=large; CornerRadius=new(large?12:8);
        var wash=new LinearGradientBrush {
            StartPoint=new Point(0,0),EndPoint=new Point(1,.85),
            GradientStops={_start,_end}};
        _skin.Background=wash; _skin.CornerRadius=CornerRadius;
        Children.Add(_skin);
        _previous.Background=new LinearGradientBrush{StartPoint=new(0,0),EndPoint=new(1,.85),GradientStops={_prevStart,_prevEnd}};
        _previous.CornerRadius=CornerRadius; Children.Add(_previous);
        Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(_previous).Opacity=0;
        ActualThemeChanged+=(_,_)=>Recolor(); Loaded+=(_,_)=>Recolor();
        Recolor();
    }
    internal void ResetColor() => SetColor(UiKit.Color(0x7967DC));
    internal void SetColor(Color c) { _pigment=c; Recolor(); }
    private void Recolor()
    {
        bool light=ActualTheme==ElementTheme.Light;
        byte basis=light?(byte)249:(byte)23;
        PaletteChanged?.Invoke(_pigment,light,_contrast.HighContrast);
        if (_contrast.HighContrast) { _skin.Opacity=0; return; }
        _skin.Opacity=1;
        Color Tone(float weight) => Color.FromArgb(255,(byte)(basis*(1-weight)+_pigment.R*weight),
            (byte)(basis*(1-weight)+_pigment.G*weight),(byte)(basis*(1-weight)+_pigment.B*weight));
        var nextStart=Tone(light?(_large?.29f:.19f):(_large?.48f:.36f));var nextEnd=Tone(light?.025f:.075f);
        var oldStart=_start.Color;var oldEnd=_end.Color;

        _start.Color=nextStart;_end.Color=nextEnd;
        if (!IsLoaded || !CardDesign.Motion || oldStart.A==0 || oldStart.Equals(nextStart)) return;
        var v=Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(_previous);
        _prevStart.Color=oldStart;_prevEnd.Color=oldEnd;
        var alpha=v.Compositor.CreateScalarKeyFrameAnimation();
        alpha.Duration=TimeSpan.FromMilliseconds(260);alpha.InsertKeyFrame(0,1);alpha.InsertKeyFrame(1,0);
        v.Opacity=0;v.StartAnimation("Opacity",alpha);
    }
    internal static async Task<Color?> SampleAsync(IRandomAccessStream stream)
    {
        // Decode only an 8x8 thumbnail for pigment: fixed memory, one calculation
        // per track, nothing in the visualizer callback. No external network access.
        stream.Seek(0);
        var dec=await BitmapDecoder.CreateAsync(stream);
        var pixel=await dec.GetPixelDataAsync(BitmapPixelFormat.Rgba8,BitmapAlphaMode.Straight,
            new BitmapTransform{ ScaledWidth=8,ScaledHeight=8,InterpolationMode=BitmapInterpolationMode.Linear },
            ExifOrientationMode.RespectExifOrientation,ColorManagementMode.DoNotColorManage);
        var buf=pixel.DetachPixelData(); double rr=0,gg=0,bb=0,wt=0;
        for(int i=0;i+3<buf.Length;i+=4) {
            if(buf[i+3]<96)continue;
            var hi=Math.Max(buf[i], Math.Max(buf[i+1],buf[i+2]));
            var lo=Math.Min(buf[i], Math.Min(buf[i+1],buf[i+2]));
            double w=.08+(hi-lo)/255.0;
            if(hi<32 || lo>225)w*=.22;
            rr+=buf[i]*w;gg+=buf[i+1]*w;bb+=buf[i+2]*w;wt+=w;
        }
        return wt<=0?null:Color.FromArgb(255,(byte)(rr/wt),(byte)(gg/wt),(byte)(bb/wt));
    }
}
