using System.Diagnostics;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;

namespace MoreCard.Ui;

/// <summary>Original turntable on a 200-unit artboard. Rotating ink and label sit
/// below an anchored tonearm. Lighting stays fixed in room space. All playback
/// motion runs on the compositor; no per-frame dispatcher or geometry allocation.</summary>
internal sealed class VinylTurntable : Grid
{
    private const double Period=11.6;
    [ThreadStatic] private static BitmapImage? _vinyl;
    private readonly Grid _rotor=new(){ Width=176,Height=176,IsHitTestVisible=false };
    private readonly Canvas _arm;
    private readonly Ellipse _label;
    private readonly Grid _plain;
    private readonly ImageBrush _cover,_last=new(){Stretch=Stretch.UniformToFill};
    private readonly Ellipse _previous;
    private readonly Stopwatch _spinClock=new();
    private float _seed; private bool _playing,_allow,_spinning,_engaged;
    private bool _animatedOnce; private AnimationController? _controller;
    internal static BitmapImage Texture() {
        if(_vinyl is not null)return _vinyl;
        var map=_vinyl=new BitmapImage();
        // One shared read-only texture per UI dispatcher, not per card/refresh.
        async void Fill() {
            try {
                using var original=typeof(VinylTurntable).Assembly.GetManifestResourceStream("MoreCard.VinylSurface");
                if(original is null)return;
                using var bytes=new MemoryStream();await original.CopyToAsync(bytes);bytes.Position=0;
                using var random=bytes.AsRandomAccessStream();await map.SetSourceAsync(random);
            } catch { /* Graphite fallback still looks like a record without the texture. */ }
        }
        Fill();return map;
    }
    internal VinylTurntable(ImageBrush art,float initial=0)
    {
        _cover=art; _seed=initial; IsHitTestVisible=false;
        var stage=new Canvas{Width=200,Height=200,IsHitTestVisible=false}; Children.Add(new Viewbox{Child=stage,Stretch=Stretch.Uniform});
        var seat=new Grid{Width=176,Height=176,IsHitTestVisible=false}; Canvas.SetLeft(seat,7);Canvas.SetTop(seat,17);
        stage.Children.Add(seat);
        seat.Children.Add(new Ellipse {Fill=UiKit.Solid(0x17191B),Stroke=UiKit.Solid(0x777A78),StrokeThickness=.8});
        seat.Children.Add(new Image{Source=Texture(),Stretch=Stretch.Fill,IsHitTestVisible=false});
        seat.Children.Add(_rotor);
        _plain=new Grid {Width=76,Height=76,IsHitTestVisible=false,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        _plain.Children.Add(new Ellipse{Fill=UiKit.Gradient((0,UiKit.Color(0xD5B184)),(.49,UiKit.Color(0xAC6854)),(1,UiKit.Color(0x7F545A))),Stroke=UiKit.Solid(0x241C1A),StrokeThickness=1.1});
        _plain.Children.Add(new Ellipse{Width=61,Height=61,Stroke=UiKit.Solid(0x503932,86),StrokeThickness=.7});
        _plain.Children.Add(new TextBlock{Text="CE",FontSize=11,CharacterSpacing=130,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,Foreground=UiKit.Solid(0x402D29),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,10,0,0)});
        _plain.Children.Add(new TextBlock{Text="SIDE A",FontSize=6,CharacterSpacing=195,Foreground=UiKit.Solid(0x402D29),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(0,0,0,13)});
        _rotor.Children.Add(_plain);
        _label=new Ellipse{Width=76,Height=76,Fill=art,Stroke=UiKit.Solid(0x0C0D0F,170),StrokeThickness=.85,
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Visibility=art.ImageSource is null?Visibility.Collapsed:Visibility.Visible};
        _rotor.Children.Add(_label);
        _previous=new Ellipse{Width=76,Height=76,Fill=_last,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        _rotor.Children.Add(_previous);ElementCompositionPreview.GetElementVisual(_previous).Opacity=0;
        var etch=new Canvas{Width=176,Height=176,IsHitTestVisible=false};
        var etching=new TextBlock{Text="33 ⅓  ·  STEREO",FontSize=3.3,CharacterSpacing=80,Foreground=UiKit.Solid(0xB9B8B0,112)};
        Canvas.SetLeft(etching,77);Canvas.SetTop(etching,40);etch.Children.Add(etching);_rotor.Children.Add(etch);
        seat.Children.Add(new Ellipse{Width=6.3,Height=6.3,Fill=UiKit.Gradient((0,UiKit.Color(0xFBF8E8)),(.35,UiKit.Color(0xAEB0AA)),(1,UiKit.Color(0x3C4141))),Stroke=UiKit.Solid(0x2D3034),StrokeThickness=.65});
        _arm=(Canvas)XamlReader.Load("""
        <Canvas xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Width="200" Height="200" IsHitTestVisible="False">
          <Path Data="M 169,10 L 170,48 Q 171,52 175,57 L 181,65 L 181,88" Stroke="#6A131519" StrokeThickness="5.8" StrokeEndLineCap="Round"/>
          <Path Data="M 168,10 L 169,47 Q 169,51 173,56 L 179,65 L 179,86" Stroke="#FF474848" StrokeThickness="4.8" StrokeStartLineCap="Round" StrokeEndLineCap="Round"/>
          <Path Data="M 167.5,10 L 168.5,47 Q 168.5,51 172.5,56 L 178.5,65 L 178.5,85" Stroke="#FFE3DED0" StrokeThickness="2.2" StrokeStartLineCap="Round" StrokeEndLineCap="Round"/>
          <Path Data="M 174,81 L 182.5,80 L 184,91 L 181,96 L 177.5,96 L 173.5,89 Z" Fill="#FF4D4F50" Stroke="#FF202223" StrokeThickness="1"/>
          <Path Data="M 176,83 L 181,82 L 181,87 L 176.5,88 Z" Fill="#FFC8B9A2"/>
          <Path Data="M 178,95 L 181,95 L 180,98 Z" Fill="#FFE3B88D"/>
        </Canvas>
        """);
        stage.Children.Add(_arm);
        var pivot=new Ellipse{Width=14,Height=14,Fill=UiKit.Gradient((0,UiKit.Color(0xF0E8D6)),(.45,UiKit.Color(0xB2AB9D)),(1,UiKit.Color(0x656560))),Stroke=UiKit.Solid(0x434747),StrokeThickness=1.2};
        Canvas.SetLeft(pivot,161);Canvas.SetTop(pivot,3);stage.Children.Add(pivot);
        var screw=new Ellipse{Width=4.6,Height=4.6,Fill=UiKit.Solid(0x454749)};
        Canvas.SetLeft(screw,165.7);Canvas.SetTop(screw,7.7);stage.Children.Add(screw);
        var rv=ElementCompositionPreview.GetElementVisual(_rotor);rv.CenterPoint=new(88,88,0);rv.RotationAngleInDegrees=initial;
        ElementCompositionPreview.GetElementVisual(_arm).CenterPoint=new(168,10,0);
        Loaded+=(_,_)=>Apply();
        Unloaded+=(_,_)=>{ PauseRotation(); Arm(false,false); };
    }
    internal void ShowCover(ImageSource bitmap) {
        var previous=_cover.ImageSource; _cover.ImageSource=bitmap;_label.Visibility=Visibility.Visible;
        var vis=ElementCompositionPreview.GetElementVisual(_previous);
        vis.StopAnimation("Opacity");vis.Opacity=0;
        if(previous is null || !IsLoaded || !CardDesign.Motion){_last.ImageSource=null;return;}
        _last.ImageSource=previous;
        var a=vis.Compositor.CreateScalarKeyFrameAnimation();a.Duration=TimeSpan.FromMilliseconds(225);
        a.InsertKeyFrame(0,1);a.InsertKeyFrame(1,0);vis.StartAnimation("Opacity",a);
    }
    internal void ClearPrevious() {
        var vis=ElementCompositionPreview.GetElementVisual(_previous);
        vis.StopAnimation("Opacity");vis.Opacity=0;_last.ImageSource=null;
    }
    internal FrameworkElement Cover => _label;
    internal FrameworkElement Plain => _plain;
    internal float Angle => (_seed+(float)(_spinClock.Elapsed.TotalSeconds*360/Period))%360;
    internal void Transport(bool playing,bool allowMotion) { _playing=playing;_allow=allowMotion;Apply(); }
    private void Apply() {
        var maySpin = IsLoaded && _allow && CardDesign.Motion;
        Arm(_playing && IsLoaded,maySpin);
        if(_playing && maySpin){ if(!_spinning) Spin(); }
        else PauseRotation();
    }
    private void Spin() {
        var v=ElementCompositionPreview.GetElementVisual(_rotor);
        if(_controller!=null) _controller.Resume();
        else {
            var from=Angle; var anim=v.Compositor.CreateScalarKeyFrameAnimation();
            var linear=v.Compositor.CreateLinearEasingFunction();
            anim.InsertKeyFrame(0,from,linear);anim.InsertKeyFrame(1,from+360,linear);
            anim.Duration=TimeSpan.FromSeconds(Period);anim.IterationBehavior=AnimationIterationBehavior.Forever;
            v.StartAnimation("RotationAngleInDegrees",anim);_controller=v.TryGetAnimationController("RotationAngleInDegrees");
        }
        _spinning=true;_spinClock.Start();
    }
    private void PauseRotation() {
        if(!_spinning)return;
        _spinClock.Stop(); _spinning=false;
        if(_controller!=null){_controller.Pause();return;}
        var v=ElementCompositionPreview.GetElementVisual(_rotor);v.StopAnimation("RotationAngleInDegrees");v.RotationAngleInDegrees=Angle;
    }
    private void Arm(bool engage,bool animate) {
        if(_animatedOnce && _engaged==engage)return;
        var v=ElementCompositionPreview.GetElementVisual(_arm); float target=engage?29:0;
        float from=_engaged?29:0;
        _engaged=engage; _animatedOnce=true; v.RotationAngleInDegrees=target;
        if(!animate){v.StopAnimation("RotationAngleInDegrees");return;}
        var a=v.Compositor.CreateScalarKeyFrameAnimation();a.Duration=TimeSpan.FromMilliseconds(engage?430:330);
        var smooth=v.Compositor.CreateCubicBezierEasingFunction(new(.24f,.2f),new(.2f,1));
        a.InsertKeyFrame(0,from);a.InsertKeyFrame(1,target,smooth);v.StartAnimation("RotationAngleInDegrees",a);
    }
}
