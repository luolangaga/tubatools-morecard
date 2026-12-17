using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace MoreCard.Ui;

internal static class UiKit
{
    public static Color Color(uint rgb, byte alpha = 255) =>
        Windows.UI.Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    public static SolidColorBrush Solid(uint rgb, byte alpha = 255) => new(Color(rgb, alpha));

    public static Brush? ThemeBrush(string key)
    {
        try
        {
            return Application.Current.Resources.TryGetValue(key, out var value) ? value as Brush : null;
        }
        catch
        {
            return null;
        }
    }

    public static Brush PrimaryText => ThemeBrush("TextFillColorPrimaryBrush") ?? Solid(0xFFFFFF);
    public static Brush SecondaryText => ThemeBrush("TextFillColorSecondaryBrush") ?? Solid(0xFFFFFF, 170);
    public static Brush TertiaryText => ThemeBrush("TextFillColorTertiaryBrush") ?? Solid(0xFFFFFF, 120);
    public static Brush CardBackground => ThemeBrush("CardBackgroundFillColorDefaultBrush") ?? Solid(0xFFFFFF, 24);
    public static Brush CardStroke => ThemeBrush("CardStrokeColorDefaultBrush") ?? Solid(0xFFFFFF, 42);
    public static Brush SubtleBackground => ThemeBrush("SubtleFillColorSecondaryBrush") ?? Solid(0xFFFFFF, 18);
    public static Brush AccentText => ThemeBrush("AccentTextFillColorPrimaryBrush")
                                      ?? ThemeBrush("AccentTextFillColorSecondaryBrush")
                                      ?? Solid(0x7BB8FF);
    public static Brush AccentFill => ThemeBrush("AccentFillColorDefaultBrush") ?? Solid(0x2B73DD);

    public static Style? ResourceStyle(string key)
    {
        try { return Application.Current.Resources.TryGetValue(key, out var value) ? value as Style : null; }
        catch { return null; }
    }

    public static TextBlock Text(string text, double size = 14, bool semibold = false,
        Brush? foreground = null, bool wrap = false)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = size,
            FontWeight = semibold ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = foreground ?? PrimaryText,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    public static LinearGradientBrush Gradient(params (double Offset, Color Color)[] stops)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(1, 1)
        };
        foreach (var (offset, color) in stops)
            brush.GradientStops.Add(new GradientStop { Offset = offset, Color = color });
        return brush;
    }

    public static Border Pill(string text, Color background, Color foreground, double fontSize = 12)
    {
        return new Border
        {
            Background = new SolidColorBrush(background),
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(10, 4, 10, 4),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = text,
                FontSize = fontSize,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(foreground),
                VerticalAlignment = VerticalAlignment.Center
            }
        };
    }

    public static void SetAutomationId(FrameworkElement element, string id) =>
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(element, id);

    public static void SetAutomationName(FrameworkElement element, string name) =>
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(element, name);

    public static double RoundStat(double value) => Math.Round(value, MidpointRounding.AwayFromZero);
}
