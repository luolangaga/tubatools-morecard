using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI;
using Windows.Foundation;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Hosting;
using Windows.UI;

namespace MoreCard.Ui;

/// <summary>
/// Original 26×24 pixel mosaic kitten. Palette layers share two high-density textures; it scales
/// sharply with the window and does not need an image asset or external rendering service.
/// </summary>
internal sealed class MosaicCatArt : Grid
{
    private const int Columns = 26;
    private const int Rows = 24;

    // Palette keys: O outline, M orange, D dark orange, L light orange, C cream,
    // P pink, p light pink, E eye, W eye highlight. '.' is transparent.
    private static readonly string[] Sprite =
    [
        "..........................",
        "..........................",
        "..........................",
        ".....OO............OO.....",
        "....OOOO..........OOOO....",
        "....OOPpOOOOOOOOOOpPOO....",
        "....OOPPMDDMMMMDDMPPOO....",
        "....OOMMMDDMMMMDDMMMOO....",
        "....OMDDMMMMMMMMMMDDMO....",
        "...OMMMMMMMMMMMMMMMMMMOO..",
        "...OMMMMMWEMMMMMWEMMMMMOO.",
        "..LLMMMMMEEMCCMMEEMMMOLLOO",
        "...OMMPPMMCCPPCCMMMPPMOOMO",
        "..LLOMMMMMCODDOCMMMMMOLLMM",
        ".....OOMMMOCCCCOMMMOO..OMM",
        "......OMMMMCCCCMMMMO...OMM",
        "......OMDMCCCCCCMDMO..OMOM",
        ".....OMDMMCCCCCCDMMMO.OMMO",
        ".....OMMMMCCCCCCMMMMOOMOMO",
        "......OMDMCCCCCCMDMMMMODO.",
        "......ODMMCCCCCCDMMODDDO..",
        ".......OCCCCCCCCCCOOOOO...",
        "........LLLLCCLLLL........",
        ".........OOOOOOOO........."
    ];

    private static readonly Dictionary<char, Color> Palette = new()
    {
        ['O'] = Color.FromArgb(255, 0x37, 0x26, 0x40),
        ['M'] = Color.FromArgb(255, 0xF3, 0x9C, 0x5E),
        ['D'] = Color.FromArgb(255, 0xD3, 0x74, 0x4D),
        ['L'] = Color.FromArgb(255, 0xFF, 0xD4, 0x93),
        ['C'] = Color.FromArgb(255, 0xFF, 0xF1, 0xDE),
        ['P'] = Color.FromArgb(255, 0xEF, 0x8B, 0xA2),
        ['p'] = Color.FromArgb(255, 0xFF, 0xB1, 0xBE),
        ['E'] = Color.FromArgb(255, 0x23, 0x30, 0x3B),
        ['W'] = Colors.White
    };

    private readonly Grid _joint = Plane();
    private readonly Grid _tail = Plane();
    private readonly Canvas _lids = new() { Width = Columns, Height = Rows };
    private bool _closed;
    private readonly Visual _lidVisual;
    private string? _motion;
    private static Grid Plane() => new() { Width = Columns, Height = Rows, IsHitTestVisible = false };
    public MosaicCatArt(double width = 292, double height = 268)
    {
        Width = width; Height = height;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        IsHitTestVisible = false;
        var stage = Plane();
        stage.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse {
            Width = 16, Height = 1.4, Margin = new Thickness(0,0,0,.4),
            VerticalAlignment = VerticalAlignment.Bottom,
            Fill = UiKit.Solid(0x211A26,76) });
        // Only the outer right-hand tuft is on the articulated joint; the base
        // stays rooted at the right haunch. Keep silhouette continuous at rest.
        var (coat,tail)=_paint??=BuildPaint();
        _joint.Children.Add(new Image{Source=coat,Stretch=Stretch.Fill,Width=Columns,Height=Rows});
        _tail.Children.Add(new Image{Source=tail,Stretch=Stretch.Fill,Width=Columns,Height=Rows});
        _joint.Children.Add(_tail);
        foreach (var x in new[] { 9,16 })
        {
            Lid(x,10,Palette['M']); Lid(x,11,Palette['O']);
        }
        _lidVisual=ElementCompositionPreview.GetElementVisual(_lids);_lidVisual.Opacity=0;
        _joint.Children.Add(_lids);
        stage.Children.Add(_joint);
        Children.Add(new Viewbox { Stretch = Stretch.Uniform, Child=stage, Margin=new Thickness(1) });
        Unloaded += (_,_) => StopPose();
    }
    // Geometry cannot have two parents. Immutable bitmap sources CAN be shared by
    // compact, expanded and stacked cats on the same UI dispatcher; visuals cannot.
    [ThreadStatic] private static (WriteableBitmap Coat,WriteableBitmap Tail)? _paint;
    private static (WriteableBitmap Coat,WriteableBitmap Tail) BuildPaint()
    {
        const int scale=12;const int stride=Columns*scale*4;
        var coat=new byte[stride*Rows*scale];var tail=new byte[coat.Length];
        for(int y=0;y<Rows;y++)for(int x=0;x<Sprite[y].Length;x++) {
            if(!Palette.TryGetValue(Sprite[y][x],out var c))continue;
            var dst=x>=23 && y>=11 && y<=18?tail:coat;
            for(int dy=0;dy<scale;dy++){
                int pos=(y*scale+dy)*stride+x*scale*4;
                for(int dx=0;dx<scale;dx++){dst[pos++]=c.B;dst[pos++]=c.G;dst[pos++]=c.R;dst[pos++]=255;}
            }
        }
        static WriteableBitmap Texture(byte[] data){
            var bmp=new WriteableBitmap(Columns*scale,Rows*scale);
            using var pixels=bmp.PixelBuffer.AsStream();pixels.Write(data);bmp.Invalidate();return bmp;
        }
        return (Texture(coat),Texture(tail));
    }
    private void Lid(int x,int y,Color c)
    {
        var r = new Rectangle { Width=2.02,Height=1.02,Fill=new SolidColorBrush(c) };
        Canvas.SetLeft(r,x); Canvas.SetTop(r,y); _lids.Children.Add(r);
    }
    public void SetEyesClosed(bool closed)
    {
        if (_closed == closed) return;
        _closed=closed; _lidVisual.Opacity=closed?1:0;
    }
    private readonly record struct Beat(float Time,float Height,float Angle,float Stretch);
    private sealed record Gesture(int Milliseconds,float TailSwing,Beat[] Beats);
    private static readonly Dictionary<string,Gesture> Gestures = new()
    {
        ["idle"]=new(3200,6,[new(0,0,0,0),new(.43f,-.19f,-.7f,.015f),new(.78f,.04f,.3f,-.004f),new(1,0,0,0)]),
        ["watch"]=new(1600,10,[new(0,0,0,0),new(.3f,-.45f,-3,.024f),new(.72f,-.38f,-2.5f,.015f),new(1,0,0,0)]),
        ["nap"]=new(2500,2,[new(0,.12f,1,-.015f),new(.48f,-.05f,1.5f,.014f),new(1,.12f,1,-.015f)]),
        ["eat"]=new(610,5,[new(0,0,0,0),new(.32f,.37f,2,-.045f),new(.65f,-.17f,-1,.018f),new(1,0,0,0)]),
        ["pet"]=new(850,9,[new(0,0,0,0),new(.4f,.16f,-3,-.053f),new(.7f,-.08f,.8f,.012f),new(1,0,0,0)]),
        ["play"]=new(800,14,[new(0,0,0,0),new(.19f,.12f,-2,-.065f),new(.49f,-2.15f,4,.056f),new(.76f,.03f,0,-.047f),new(1,0,0,0)]),
        ["work"]=new(690,7,[new(0,0,0,0),new(.27f,-.48f,4,.022f),new(.66f,.12f,-3,-.025f),new(1,0,0,0)]),
        ["happy"]=new(720,12,[new(0,0,0,0),new(.18f,.1f,0,-.04f),new(.48f,-1.1f,-2,.035f),new(.78f,0,1,-.025f),new(1,0,0,0)]),
        ["nope"]=new(460,2,[new(0,0,0,0),new(.2f,0,-3,0),new(.5f,0,3,0),new(.78f,0,-1,0),new(1,0,0,0)])
    };

    public void SetBehaviour(string mode)
    {
        if (!CardDesign.Motion || !IsLoaded) { if (_motion != null) StopPose(); return; }
        if (_motion == mode) return;
        _motion = mode;
        var gesture=Gestures.GetValueOrDefault(mode,Gestures["idle"]);
        ElementCompositionPreview.SetIsTranslationEnabled(_joint,true);
        var v=ElementCompositionPreview.GetElementVisual(_joint);
        var t=ElementCompositionPreview.GetElementVisual(_tail);
        var c=v.Compositor;
        var easing=c.CreateCubicBezierEasingFunction(new(.35f,0),new(.35f,1));
        v.CenterPoint=new(13,22,0); t.CenterPoint=new(23,18,0);
        var shift=c.CreateVector3KeyFrameAnimation(); var stretch=c.CreateVector3KeyFrameAnimation();
        var angle=c.CreateScalarKeyFrameAnimation(); var wag=c.CreateScalarKeyFrameAnimation();
        foreach(var b in gesture.Beats)
        {
            shift.InsertKeyFrame(b.Time,new Vector3(0,b.Height,0),easing);
            stretch.InsertKeyFrame(b.Time,new Vector3(1-b.Stretch*.62f,1+b.Stretch,1),easing);
            angle.InsertKeyFrame(b.Time,b.Angle,easing);
        }
        wag.InsertKeyFrame(0,0); wag.InsertKeyFrame(.37f,gesture.TailSwing,easing);
        wag.InsertKeyFrame(.75f,-gesture.TailSwing*.55f,easing); wag.InsertKeyFrame(1,0,easing);
        foreach(var a in new KeyFrameAnimation[]{shift,stretch,angle,wag}) {
            a.IterationBehavior=AnimationIterationBehavior.Forever;
            a.Duration=TimeSpan.FromMilliseconds(gesture.Milliseconds);
        }
        v.StartAnimation("Translation",shift); v.StartAnimation("Scale",stretch);
        v.StartAnimation("RotationAngleInDegrees",angle); t.StartAnimation("RotationAngleInDegrees",wag);
    }
    public void StopPose()
    {
        if (_motion is null) return;
        _motion=null;
        var v=ElementCompositionPreview.GetElementVisual(_joint);var t=ElementCompositionPreview.GetElementVisual(_tail);
        v.StopAnimation("Translation"); v.StopAnimation("Scale"); v.StopAnimation("RotationAngleInDegrees");
        t.StopAnimation("RotationAngleInDegrees"); v.Properties.InsertVector3("Translation",Vector3.Zero);
        v.Scale=Vector3.One; v.RotationAngleInDegrees=0; t.RotationAngleInDegrees=0; SetEyesClosed(false);
    }
}
