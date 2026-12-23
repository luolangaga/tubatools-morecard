using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using MoreCard.Core.Media;
using Windows.Foundation;

namespace MoreCard.Ui;

/// <summary>Each detected beat launches its own one-way wave. The strictly bounded
/// pool is local visual state; every emitted wave moves out and dies, never shrinks.</summary>
internal sealed class MusicRippleLayer : Canvas
{
    private const int PoolSize = 3;
    private readonly Wave[] _waves = new Wave[PoolSize];
    private float _previous;
    private long _lastStart = long.MinValue / 2;

    private sealed class Wave(Ellipse outline, Visual visual)
    {
        public Ellipse Outline { get; } = outline;
        public Visual Visual { get; } = visual;
        public long Start { get; set; } = -1;
        public double Strength { get; set; }
    }

    public MusicRippleLayer()
    {
        IsHitTestVisible = false;
        for (var i = 0; i < PoolSize; i++)
        {
            var outline = new Ellipse
            {
                Width = 1,
                Height = 1,
                Stroke = UiKit.AccentText,
                Visibility = Visibility.Collapsed
            };
            var visual=ElementCompositionPreview.GetElementVisual(outline); visual.Opacity=0;
            _waves[i] = new Wave(outline, visual);
            Children.Add(outline);
        }
    }

    public void Paint(float pulse, long now, Point center, double cover, Rect safeViewport)
    {
        var clearance = Math.Min(
            Math.Min(center.X - safeViewport.Left, safeViewport.Right - center.X),
            Math.Min(center.Y - safeViewport.Top, safeViewport.Bottom - center.Y));
        if (cover <= 0 || !double.IsFinite(clearance) || clearance <= 0)
        {
            Reset();
            return;
        }
        // Full circumference including conservative stroke allowance must fit.
        // Budget the whole journey up front so no bright arc rests against an edge.
        var maxStroke = Math.Clamp(cover * .072, 1.3, 4.7);
        var maxRatio = Math.Min(1.68, 2 * (clearance - 2) / (cover + maxStroke));
        if (maxRatio <= .78)
        {
            Reset();
            return;
        }
        foreach(var wave in _waves)
            if(wave.Start>=0 && now-wave.Start>=RipplePose.LifetimeMilliseconds) Hide(wave);
        if (pulse >= .22f && pulse - _previous >= .075f && now - _lastStart >= 145)
        {
            var wave=_waves.FirstOrDefault(x=>x.Start<0)??_waves.MinBy(x=>x.Start)!;
            wave.Start=now;wave.Strength=Math.Sqrt(Math.Clamp(pulse,0,1));
            wave.Outline.Width=wave.Outline.Height=cover;
            wave.Outline.StrokeThickness=Math.Clamp(cover*.045,1.1,3.1);
            SetLeft(wave.Outline,center.X-cover/2);SetTop(wave.Outline,center.Y-cover/2);
            wave.Outline.Visibility=Visibility.Visible;
            var v=wave.Visual;v.CenterPoint=new((float)cover*.5f,(float)cover*.5f,0);
            var scale=v.Compositor.CreateVector3KeyFrameAnimation();var fade=v.Compositor.CreateScalarKeyFrameAnimation();
            scale.Duration=fade.Duration=TimeSpan.FromMilliseconds(RipplePose.LifetimeMilliseconds);
            for(int i=0;i<=8;i++) {
                float t=i/8f;var pose=RipplePose.At(t,wave.Strength,maxRatio);
                float d=(float)pose.DiameterRatio;
                scale.InsertKeyFrame(t,new Vector3(d,d,1));fade.InsertKeyFrame(t,(float)pose.Opacity);
            }
            v.StartAnimation("Scale",scale);v.StartAnimation("Opacity",fade);_lastStart=now;
        }
        _previous=pulse;
    }

    public void Reset()
    {
        _previous = 0;
        _lastStart = long.MinValue / 2;
        foreach (var wave in _waves) Hide(wave);
    }

    private static void Hide(Wave wave)
    {
        if(wave.Start<0)return;
        wave.Start=-1; wave.Visual.StopAnimation("Scale");wave.Visual.StopAnimation("Opacity"); wave.Visual.Opacity=0;
        wave.Outline.Visibility=Visibility.Collapsed;
    }
}

internal sealed class MusicLevelBars : Grid
{
    private readonly float[] _levels;
    private CompositionColorBrush[] _inks=[];
    private Visual[] _bars=[];
    private readonly bool _expanded;
    private ContainerVisual? _rail;
    private CompositionRoundedRectangleGeometry? _geometry;
    private (Windows.UI.Color Pigment,bool Light,bool Contrast)? _palette;
    public MusicLevelBars(int count,bool expanded)
    {
        _expanded=expanded;
        _levels=new float[expanded?48:30];
        Height=expanded?51:29; VerticalAlignment=VerticalAlignment.Bottom;
        Opacity=expanded?.35:.32; IsHitTestVisible=false; Visibility=Visibility.Collapsed;
        SizeChanged+=(_,_)=>ArrangeRail();
    }
    private void EnsureRail()
    {
        if(_rail!=null)return;
        var c=ElementCompositionPreview.GetElementVisual(this).Compositor;
        _rail=c.CreateContainerVisual();
        _geometry=c.CreateRoundedRectangleGeometry();
        var interp=c.CreateVector3KeyFrameAnimation();interp.Target="Scale";interp.Duration=TimeSpan.FromMilliseconds(48);
        interp.InsertExpressionKeyFrame(1,"this.FinalValue");var set=c.CreateImplicitAnimationCollection();set["Scale"]=interp;
        var n=_levels.Length;_bars=new Visual[n];_inks=new CompositionColorBrush[n];
        for(int i=0;i<n;i++){
            _inks[i]=c.CreateColorBrush(UiKit.Color(0x8877D9));
            var shape=c.CreateSpriteShape(_geometry);shape.FillBrush=_inks[i];
            var v=c.CreateShapeVisual();v.Shapes.Add(shape);v.Scale=new(1,0,1);v.ImplicitAnimations=set;
            _bars[i]=v;_rail.Children.InsertAtTop(v);
        }
        ElementCompositionPreview.SetElementChildVisual(this,_rail);
        ArrangeRail();
        if(_palette is {} p) PaintTint(p.Pigment,p.Light,p.Contrast);
    }
    private void ArrangeRail(){
        if(_rail==null||_geometry==null)return;
        float w=(float)ActualWidth,h=(float)ActualHeight;int n=_bars.Length;
        if(w<=0||h<=0)return;
        float step=w/n, gap=Math.Min(_expanded?3f:2f,step*.45f);
        float bw=Math.Max(.2f,step-gap);_rail.Size=new(w,h);
        _geometry.Size=new(bw,h);_geometry.CornerRadius=new(Math.Min(2f,bw*.5f),2);
        for(int i=0;i<n;i++){var v=_bars[i];v.Size=new(bw,h);v.Offset=new(i*step+gap*.5f,0,0);v.CenterPoint=new(bw*.5f,h,0);}
    }
    internal void SetTint(Windows.UI.Color pigment,bool light,bool highContrast){
        _palette=(pigment,light,highContrast);
        if(_rail!=null)PaintTint(pigment,light,highContrast);
    }
    private void PaintTint(Windows.UI.Color pigment,bool light,bool highContrast){
        for(int i=0;i<_inks.Length;i++) {
            float t=.18f+.40f*i/Math.Max(1,_inks.Length-1);
            var ink=light?UiKit.Color(0x51439C):UiKit.Color(0xBCB5FF);
            byte Mix(byte a,byte b)=>(byte)Math.Clamp(a*(1-t)+b*t,0,255);
            _inks[i].Color=highContrast && UiKit.AccentFill is SolidColorBrush accent ? accent.Color :
                Windows.UI.Color.FromArgb(255,Mix(ink.R,pigment.R),Mix(ink.G,pigment.G),Mix(ink.B,pigment.B));
        }
    }
    public void Paint(ReadOnlySpan<float> readings)
    {
        if(_rail==null){
            bool signal=false;foreach(float v in readings){if(float.IsFinite(v)&&v>.012f){signal=true;break;}}
            if(!signal)return;
            EnsureRail();
        }
        for (int i=0;i<_levels.Length;i++)
        {
            float s=0;
            if(readings.Length>0) {
                var position=i*(readings.Length-1f)/Math.Max(1,_levels.Length-1);
                int lo=(int)position,hi=Math.Min(lo+1,readings.Length-1);
                float a=float.IsFinite(readings[lo])?readings[lo]:0,b=float.IsFinite(readings[hi])?readings[hi]:0;
                s=Math.Clamp(a+(b-a)*(position-lo),0,1);
            }
            var old=_levels[i]; var next=old+(s-old)*(s>=old?.78f:.34f);
            if (next<.012f) next=0;
            if (next==old || (next!=0 && Math.Abs(next-old)<.003f)) continue;
            _levels[i]=next; _bars[i].Scale=new(1,next,1);
        }
    }
    public void Clear()
    {
        for (int i=0;i<_bars.Length;i++) {
            if (_levels[i]==0) continue;
            _levels[i]=0; _bars[i].Scale=new(1,0,1);
        }
    }
}
