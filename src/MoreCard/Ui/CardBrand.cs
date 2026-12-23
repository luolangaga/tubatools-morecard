using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Hosting;
using System.Numerics;
namespace MoreCard.Ui;

// Original geometry, same silhouette in the package picker and both widget faces.
// Cache only a factory per UI thread; a WinUI element cannot have two parents.
internal static partial class CardBrand
{
    [ThreadStatic] private static Dictionary<string,DataTemplate>? _templates;
    internal static FrameworkElement Mark(string id,double size)
    {
        if(size<=48){
            var ink=BitmapMark(id,size);
            if(ink is not null)return ink;
        }
        var cache=_templates??=new();
        if(!cache.TryGetValue(id,out var template))
        {
            var shapes=Shapes(id);
            template=(DataTemplate)XamlReader.Load("<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><Canvas Width='48' Height='48'>"+shapes+"</Canvas></DataTemplate>");
            cache[id]=template;
        }
        var mark=new Viewbox {Child=(UIElement)template.LoadContent(),Width=size,Height=size,Stretch=Stretch.Uniform,
            IsHitTestVisible=false,HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center };
        AutomationProperties.SetAccessibilityView(mark,AccessibilityView.Raw);
        AutomationProperties.SetAutomationId(mark,"MoreCardBrand-"+id);
        return mark;
    }

    // The picker artwork is the same original 192px mark: a single cached
    // bitmap is pixel-dense through 400% for these sizes. Keep the vector path
    // for larger art and as a real fallback. Embedded, never a disk/URL lookup.
    [ThreadStatic] private static Dictionary<string,BitmapImage>? _bitmaps;
    private static FrameworkElement? BitmapMark(string id,double size)
    {
        var map=_bitmaps??=new(StringComparer.Ordinal);
        if(!map.TryGetValue(id,out var src)){
            try {
                using var stream=typeof(CardBrand).Assembly.GetManifestResourceStream("MoreCard.Brand."+id+".png");
                if(stream==null)return null;
                using var memory=stream.AsRandomAccessStream();src=new BitmapImage();src.SetSource(memory);map[id]=src;
            }catch{return null;}
        }
        var image=new Image{Source=src,Width=size,Height=size,Stretch=Stretch.Uniform,IsHitTestVisible=false,
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        AutomationProperties.SetAccessibilityView(image,AccessibilityView.Raw);
        AutomationProperties.SetAutomationId(image,"MoreCardBrand-"+id);return image;
    }
    internal static Grid Leading(FrameworkElement item,string id,double size)
    {
        var row=new Grid {ColumnSpacing=6,VerticalAlignment=VerticalAlignment.Center};
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        row.Children.Add(Mark(id,size)); Grid.SetColumn(item,1);row.Children.Add(item); return row;
    }
    internal static FrameworkElement Hero(string id,string label,string? line=null)
    {
        var txt=new StackPanel {Spacing=0,VerticalAlignment=VerticalAlignment.Center};
        var caption=UiKit.Text(label,16,true); caption.ClearValue(TextBlock.ForegroundProperty);CardDesign.Ink(caption,"TextFillColorPrimaryBrush");
        caption.TextTrimming=TextTrimming.CharacterEllipsis;txt.Children.Add(caption);
        if(line is not null){var body=UiKit.Text(line,11);body.ClearValue(TextBlock.ForegroundProperty);CardDesign.Ink(body,"TextFillColorSecondaryBrush");body.TextWrapping=TextWrapping.Wrap;body.MaxLines=2; txt.Children.Add(body);}
        return Leading(txt,id,40);
    }
    internal static FrameworkElement EmptyMedia(string id,string? hint)
    {
        if(hint is null)return Mark(id,44);
        var stack=new StackPanel{Spacing=5,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(10)};
        stack.Children.Add(Mark(id,52));
        var note=UiKit.Text(hint,12,false,wrap:true);note.TextAlignment=TextAlignment.Center; note.MaxLines=3;
        note.ClearValue(TextBlock.ForegroundProperty);CardDesign.Ink(note,"TextFillColorSecondaryBrush");
        stack.Children.Add(note);return stack;
    }
    // Finite spring-lift, interruption takes current compositor value. No animation
    // on timers, no captured desktop, no per-frame allocations or layout writes.
    internal static void PressFeedback(Button button)
    {
        Visual? pressedVisual=null;
        button.RegisterPropertyChangedCallback(Microsoft.UI.Xaml.Controls.Primitives.ButtonBase.IsPressedProperty, (sender,_) =>
        {
            var b=(Button)sender;
            if (!b.IsLoaded || !CardDesign.Motion) return;
            var v=pressedVisual??=ElementCompositionPreview.GetElementVisual(b);
            v.CenterPoint=new((float)b.ActualWidth/2,(float)b.ActualHeight/2,0);
            var a=v.Compositor.CreateVector3KeyFrameAnimation();
            a.Duration=TimeSpan.FromMilliseconds(b.IsPressed?68:170);
            a.InsertExpressionKeyFrame(0,"this.StartingValue");
            a.InsertKeyFrame(1,b.IsPressed ? new Vector3(.969f,.969f,1) : Vector3.One,
                v.Compositor.CreateCubicBezierEasingFunction(new(.18f,.7f),new(.24f,1)));
            v.StartAnimation("Scale",a);
        });
        button.Unloaded+=(_,_)=>{if(pressedVisual is not {} v)return;v.StopAnimation("Scale");v.Scale=Vector3.One;pressedVisual=null;};
    }
    internal static void MediaReveal(FrameworkElement item)
    {
        if(!item.IsLoaded||!CardDesign.Motion)return;
        var v=ElementCompositionPreview.GetElementVisual(item);var c=v.Compositor;
        v.CenterPoint=new((float)item.ActualWidth/2,(float)item.ActualHeight/2,0);
        var s=c.CreateVector3KeyFrameAnimation();s.Duration=TimeSpan.FromMilliseconds(240);
        s.InsertKeyFrame(0,new(1.018f,1.018f,1));s.InsertKeyFrame(1,Vector3.One,c.CreateCubicBezierEasingFunction(new(.15f,.8f),new(.3f,1)));
        var f=c.CreateScalarKeyFrameAnimation();f.Duration=s.Duration;f.InsertKeyFrame(0,.72f);f.InsertKeyFrame(1,1);
        v.StartAnimation("Scale",s);v.StartAnimation("Opacity",f);
    }
    internal static void Emphasize(FrameworkElement item)
    {
        if(!item.IsLoaded||!CardDesign.Motion)return;
        var v=ElementCompositionPreview.GetElementVisual(item);
        v.CenterPoint=new((float)item.ActualWidth/2,(float)item.ActualHeight/2,0);
        var a=v.Compositor.CreateVector3KeyFrameAnimation();
        a.Duration=TimeSpan.FromMilliseconds(245);a.InsertExpressionKeyFrame(0,"this.StartingValue");
        a.InsertKeyFrame(.28f,new Vector3(.95f,.95f,1));a.InsertKeyFrame(.68f,new Vector3(1.025f,1.025f,1));a.InsertKeyFrame(1,Vector3.One);
        v.StartAnimation("Scale",a);
    }
}
