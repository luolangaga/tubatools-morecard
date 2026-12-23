using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace MoreCard.Ui;

// The board draws the outer tile and its drag elevation. Only style the content
// here: a second rounded outer card would make the two surfaces fight.
internal static class CardDesign
{
    [ThreadStatic] private static UISettings? _settings;
    [ThreadStatic] private static Dictionary<string, Style>? _styles;
    internal static bool Motion => (_settings ??= new UISettings()).AnimationsEnabled;

    // A real ThemeResource setter follows the host's per-window RequestedTheme,
    // including an in-place light/dark switch and system contrast themes.
    private static Style StyleFor(string key, string type, string setters)
    {
        var styles = _styles ??= new();
        if (styles.TryGetValue(key, out var cached)) return cached;
        return styles[key] = (Style)XamlReader.Load(
            "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='" + type + "'>" + setters + "</Style>");
    }
    private static string Setter(string property, string resource) =>
        "<Setter Property='" + property + "' Value='{ThemeResource " + resource + "}'/>";
    internal static void Section(Border border) => border.Style = StyleFor("section", "Border",
        Setter("Background","CardBackgroundFillColorDefaultBrush") + Setter("BorderBrush","CardStrokeColorDefaultBrush"));
    internal static void Ink(TextBlock text, string resource) =>
        text.Style = StyleFor("text:" + resource, "TextBlock", Setter("Foreground", resource));
    internal static void Accent(TextBlock text)
    {
        text.ClearValue(TextBlock.ForegroundProperty);
        Ink(text, "AccentTextFillColorPrimaryBrush");
    }
    internal static void InkBadge(Border badge) => badge.Style = StyleFor("badge","Border",
        Setter("Background","SubtleFillColorSecondaryBrush") + Setter("BorderBrush","CardStrokeColorDefaultBrush"));

    internal static Grid PetStage()
    {
        var art = (Grid)CachedWidgetArt.Create("pet-stage","""
            <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" IsHitTestVisible="False" Background="{ThemeResource SubtleFillColorSecondaryBrush}">
              <Viewbox Stretch="Uniform" HorizontalAlignment="Center" VerticalAlignment="Stretch">
                <Canvas Width="166" Height="116">
                  <Path Data="M 16,87 C 42,68 66,74 88,70 C 114,65 136,58 150,70 L 150,96 C 132,102 109,105 83,105 C 51,105 26,98 16,92 Z" Fill="#1597C99C"/>
                  <Ellipse Canvas.Left="126" Canvas.Top="16" Width="15" Height="15" Fill="#44F4CE88"/>
                  <Path Data="M 13,80 Q 14,74 18,72 M 17,82 Q 19,77 23,76 M 140,83 Q 142,78 146,77" Stroke="#5494B89A" StrokeThickness="1.6" StrokeStartLineCap="Round" StrokeEndLineCap="Round"/>
                  <Ellipse Canvas.Left="24" Canvas.Top="88" Width="118" Height="19" Fill="{ThemeResource AccentFillColorDefaultBrush}" Opacity=".08"/>
                  <Ellipse Canvas.Left="38" Canvas.Top="92" Width="90" Height="12" Stroke="{ThemeResource AccentTextFillColorSecondaryBrush}" StrokeThickness="1" Opacity=".24"/>
                </Canvas>
              </Viewbox>
            </Grid>
            """);
        return art;
    }

    // Short, staggered section settle. No frame callback or layout property animation.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement,object> Entered=new();
    private static readonly object AnimationMarker=new();
    internal static void Enter(FrameworkElement element, int order)
    {
        if (!Motion || !element.IsLoaded || element.Visibility != Visibility.Visible) return;
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        Entered.GetValue(element,static _=>AnimationMarker);
        var v = ElementCompositionPreview.GetElementVisual(element);
        var c = v.Compositor;
        var easing = c.CreateCubicBezierEasingFunction(new(.16f,1),new(.3f,1));
        var y = c.CreateVector3KeyFrameAnimation();
        y.Duration = TimeSpan.FromMilliseconds(230 + 24 * Math.Min(order,3));
        y.InsertKeyFrame(0, new Vector3(0, 5 + Math.Min(order,3), 0));
        y.InsertKeyFrame(1, Vector3.Zero, easing);
        v.StartAnimation("Translation", y);
        var f = c.CreateScalarKeyFrameAnimation();
        f.Duration = TimeSpan.FromMilliseconds(150 + 18 * Math.Min(order,3));
        f.InsertKeyFrame(0, .67f);
        f.InsertKeyFrame(1, 1, easing);
        v.StartAnimation("Opacity", f);
    }
    internal static void ResetEnter(FrameworkElement element)
    {
        if (!Entered.Remove(element)) return;
        var v = ElementCompositionPreview.GetElementVisual(element);
        v.StopAnimation("Translation"); v.StopAnimation("Opacity");
        v.Properties.InsertVector3("Translation", Vector3.Zero);
        v.Opacity = 1;
    }
}
