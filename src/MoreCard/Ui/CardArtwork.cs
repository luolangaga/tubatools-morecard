using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace MoreCard.Ui;

internal static class CardArtwork
{
    private const string Ns = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    public static FrameworkElement Fish(bool expanded)
    {
        // Original vector art: a lacquered wooden fish, carved mouth and an angled mallet.
        var art = CachedWidgetArt.Create("fish","""
            <Canvas xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Width="174" Height="119" IsHitTestVisible="False">
              <Ellipse Canvas.Left="22" Canvas.Top="97" Width="122" Height="13" Fill="#24432922"/>
              <Path Data="M 26,66 C 27,44 51,31 80,32 C 111,31 137,46 145,65 C 156,88 135,103 107,103 L 64,103 C 37,103 20,91 26,66 Z" Stroke="#A8482A" StrokeThickness="1.4">
                <Path.Fill><LinearGradientBrush StartPoint="0,0" EndPoint="0.7,1"><GradientStop Color="#FFC27C" Offset="0"/><GradientStop Color="#D77548" Offset=".45"/><GradientStop Color="#923C28" Offset="1"/></LinearGradientBrush></Path.Fill>
              </Path>
              <Path Data="M 34,61 C 44,43 74,39 97,44 M 39,69 C 49,57 67,53 80,55 M 43,84 C 51,94 73,97 94,96" Stroke="#45FFF2D6" StrokeThickness="2.5" StrokeStartLineCap="Round" StrokeEndLineCap="Round"/>
              <Path Data="M 70,75 C 88,60 117,61 143,76 C 125,75 103,79 82,86 C 75,88 67,82 70,75 Z" Fill="#542C25"/>
              <Path Data="M 81,85 C 97,80 120,75 140,76" Stroke="#FCA765" StrokeThickness="2.4" StrokeStartLineCap="Round" StrokeEndLineCap="Round"/>
              <Ellipse Canvas.Left="54" Canvas.Top="59" Width="5" Height="5" Fill="#74432B"/>
              <Canvas Width="174" Height="119">
              <Path Data="M 131,40 L 164,13" Stroke="#9B5437" StrokeThickness="8" StrokeStartLineCap="Round" StrokeEndLineCap="Round"/>
              <Path Data="M 131,39 L 163,12" Stroke="#F2AF67" StrokeThickness="4" StrokeStartLineCap="Round" StrokeEndLineCap="Round"/>
              <Ellipse Canvas.Left="113" Canvas.Top="33" Width="24" Height="18" Fill="#874830"/>
              <Ellipse Canvas.Left="113" Canvas.Top="31" Width="23" Height="17" Fill="#F4AD67"/>
              </Canvas>
            </Canvas>
            """);
        return new Viewbox { Child = art, Width = expanded ? 158 : 125, Height = expanded ? 106 : 83, IsHitTestVisible = false };
    }

    internal static void Strike(FrameworkElement art)
    {
        if (!CardDesign.Motion || art is not Viewbox { Child: Canvas canvas } ||
            canvas.Children.LastOrDefault() is not Canvas mallet) return;
        var v=Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(mallet);
        v.CenterPoint=new(163,13,0);
        var a=v.Compositor.CreateScalarKeyFrameAnimation();
        var damp=v.Compositor.CreateCubicBezierEasingFunction(new(.16f,1),new(.3f,1));
        a.Duration=TimeSpan.FromMilliseconds(215);
        a.InsertKeyFrame(0,7); a.InsertKeyFrame(.23f,-14); a.InsertKeyFrame(.59f,3,damp); a.InsertKeyFrame(1,0,damp);
        v.StartAnimation("RotationAngleInDegrees",a);
    }

    public static FrameworkElement Weather(int? code, bool day)
    {
        var isSun = code is null or 0 or 1 or 2;
        var rain = code is >= 51 and <= 67 or >= 80 and <= 82 or >= 95 and <= 99;
        var snow = code is >= 71 and <= 77 or 85 or 86;
        var sun = !isSun ? "" : day
            ? "<Path Data='M 75,5 L 75,11 M 95,14 L 91,19 M 103,33 L 97,33 M 57,14 L 61,19' Stroke='#FFB54C' StrokeThickness='3' StrokeStartLineCap='Round' StrokeEndLineCap='Round'/><Ellipse Canvas.Left='59' Canvas.Top='18' Width='33' Height='33' Fill='#FFB44E'/>"
            : "<Path Data='M 79,14 C 65,15 58,27 64,39 C 70,51 87,51 94,41 C 80,42 70,27 79,14 Z' Fill='#8F9BFF'/>";
        var cloud = code is 0 ? "" : """
            <Path Data="M 24,60 C 17,52 24,41 34,41 C 37,28 53,23 63,33 C 70,32 77,37 78,44 C 92,43 96,60 82,64 L 35,64 C 29,64 25,63 24,60 Z" Stroke="#8199B8" StrokeThickness="1">
              <Path.Fill><LinearGradientBrush StartPoint="0,0" EndPoint="0,1"><GradientStop Color="#FFFFFFFF" Offset="0"/><GradientStop Color="#A5C1E5" Offset="1"/></LinearGradientBrush></Path.Fill>
            </Path>
            """;
        var drops = rain
            ? "<Path Data='M 44,72 L 40,81 M 58,72 L 54,81 M 72,72 L 68,81' Stroke='#418EF2' StrokeThickness='3.5' StrokeStartLineCap='Round' StrokeEndLineCap='Round'/>"
            : snow ? "<Ellipse Canvas.Left='41' Canvas.Top='73' Width='5' Height='5' Fill='#83B4F2'/><Ellipse Canvas.Left='54' Canvas.Top='78' Width='5' Height='5' Fill='#83B4F2'/><Ellipse Canvas.Left='68' Canvas.Top='73' Width='5' Height='5' Fill='#83B4F2'/>" : "";
        return CachedWidgetArt.Create($"weather-{isSun}-{day}-{rain}-{snow}-{code is 0}",$"<Canvas xmlns='{Ns}' Width='110' Height='89' IsHitTestVisible='False'>{sun}{cloud}{drops}</Canvas>");
    }
}
