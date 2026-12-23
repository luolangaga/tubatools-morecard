using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace MoreCard.Ui;

/// <summary>Small reusable effect pool. Only compositor properties change after a knock.</summary>
internal sealed class WoodenFishImpact : Canvas
{
    private readonly RectangleGeometry _clip = new();
    private readonly Burst?[] _pool = new Burst?[3];
    private int _next;

    internal WoodenFishImpact()
    {
        IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        Clip = _clip;
        SizeChanged += (_, e) => _clip.Rect = new Rect(0, 0, e.NewSize.Width, e.NewSize.Height);
    }

    internal void Strike(Point point, int combo)
    {
        if (ActualWidth < 16 || ActualHeight < 16) return;
        var burst = _pool[_next] ??= new Burst(this);
        _next = (_next + 1) % _pool.Length;
        burst.Play(this, point, combo);
    }

    internal void Reset()
    {
        foreach (var burst in _pool) burst?.Reset();
        _next = 0;
    }

    private sealed class Burst
    {
        private readonly Sprite _bloom;
        private readonly Sprite _outer;
        private readonly Sprite _inner;
        private readonly Sprite[] _embers;
        private readonly Sprite _merit;
        private readonly TextBlock _meritText;
        private readonly Sprite[] _all;

        internal Burst(Canvas parent)
        {
            var glow = new RadialGradientBrush();
            glow.GradientStops.Add(new GradientStop { Color = UiKit.Color(0xFFDB9C, 210), Offset = 0 });
            glow.GradientStops.Add(new GradientStop { Color = UiKit.Color(0xE8884D, 84), Offset = .42 });
            glow.GradientStops.Add(new GradientStop { Color = UiKit.Color(0xE8884D, 0), Offset = 1 });
            _bloom = Sprite.Add(parent, new Ellipse { Fill = glow }, 46, 46);
            _outer = Sprite.Add(parent, new Ellipse { Stroke = UiKit.Solid(0xFFD196), StrokeThickness = 1.1 }, 44, 44);
            _inner = Sprite.Add(parent, new Ellipse { Stroke = UiKit.Solid(0xFFF0C9), StrokeThickness = 1.45 }, 32, 32);
            _embers = Enumerable.Range(0, 10).Select(i =>
            {
                var length = i % 3 == 0 ? 7 : 4;
                return Sprite.Add(parent, new Rectangle { RadiusX = 1.5, RadiusY = 1.5,
                    Fill = i % 2 == 0 ? UiKit.Solid(0xFFF0CF) : UiKit.Solid(0xEE9A52) },
                    length, i % 3 == 0 ? 2.5 : 2);
            }).ToArray();
            _meritText = UiKit.Text("+1", 15, true, UiKit.AccentText);
            _meritText.TextAlignment = TextAlignment.Center;
            _merit = Sprite.Add(parent, new Border
            {
                Child = _meritText,
                CornerRadius = new CornerRadius(10),
                Background = UiKit.CardBackground,
                BorderBrush = UiKit.CardStroke,
                BorderThickness = new Thickness(1)
            }, 56, 26);
            _all = [_bloom, _outer, _inner, .. _embers, _merit];
        }

        internal void Play(Canvas parent, Point point, int combo)
        {
            Reset();
            var x = (float)Math.Clamp(point.X, 4, parent.ActualWidth - 4);
            var y = (float)Math.Clamp(point.Y, 4, parent.ActualHeight - 4);
            var strength = 1f + Math.Min(7, combo - 1) * .045f;
            var center = new Vector3(x, y, 0);
            _bloom.Place(center);
            _bloom.Animate(255, new Vector3(.28f), new Vector3(1.85f * strength), .62f, .12f);
            _inner.Place(center);
            _inner.Animate(375, new Vector3(.38f), new Vector3(2.55f * strength), .9f, .28f);
            _outer.Place(center);
            _outer.Animate(505, new Vector3(.25f), new Vector3(2.4f * strength), .64f, .3f);
            var phase = combo * .36f;
            for (var i = 0; i < _embers.Length; i++)
            {
                var theta = i * MathF.Tau / _embers.Length + phase + (i % 2 == 0 ? -.13f : .17f);
                var radial = new Vector3(MathF.Cos(theta), MathF.Sin(theta), 0);
                var range = 26 + (i * 19 % 28);
                var ember = _embers[i];
                ember.Place(center + radial * 7, theta);
                ember.Animate(330 + (i * 31 % 160), Vector3.One, new Vector3(.34f, .68f, 1),
                    i % 2 == 0 ? 1f : .82f, .34f, radial * range * strength + new Vector3(0, 6, 0));
            }

            var labelX = (float)Math.Clamp(x + (x > parent.ActualWidth * .62 ? -27 : 24), 28, Math.Max(28, parent.ActualWidth - 28));
            var labelY = (float)Math.Clamp(y - 10, 34, Math.Max(34, parent.ActualHeight - 15));
            _merit.Place(new Vector3(labelX, labelY, 0));
            _meritText.Text = combo > 1 ? $"+1 ×{Math.Min(combo, 99)}" : "+1";
            _meritText.FontSize = combo > 1 ? 12 : 15;
            _merit.Animate(630, new Vector3(.85f), Vector3.One, 1f, .37f, new Vector3(0, -20, 0));
        }

        internal void Reset()
        {
            foreach (var sprite in _all) sprite.Reset();
        }
    }

    private sealed class Sprite(FrameworkElement element, double width, double height)
    {
        private Visual? _visual;
        private Visual Visual => _visual ??= ElementCompositionPreview.GetElementVisual(element);

        internal static Sprite Add(Canvas parent, FrameworkElement element, double width, double height)
        {
            element.Width = width;
            element.Height = height;
            parent.Children.Add(element);
            AutomationProperties.SetAccessibilityView(element, AccessibilityView.Raw);
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            var sprite = new Sprite(element, width, height);
            sprite.Visual.Opacity = 0;
            sprite.Visual.CenterPoint = new Vector3((float)(width / 2), (float)(height / 2), 0);
            return sprite;
        }

        internal void Place(Vector3 center, float angle = 0)
        {
            SetLeft(element, center.X - width / 2);
            SetTop(element, center.Y - height / 2);
            Visual.RotationAngle = angle;
        }

        internal void Animate(int milliseconds, Vector3 from, Vector3 to, float opacity,
            float sustainUntil, Vector3 displacement = default)
        {
            var compositor = Visual.Compositor;
            var duration = TimeSpan.FromMilliseconds(milliseconds);
            using var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(.16f, 1), new Vector2(.3f, 1));
            using var scale = compositor.CreateVector3KeyFrameAnimation();
            scale.Duration = duration;
            scale.InsertKeyFrame(0, new Vector3(from.X, from.Y, 1));
            scale.InsertKeyFrame(1, new Vector3(to.X, to.Y, 1), ease);
            Visual.StartAnimation("Scale", scale);

            using var fade = compositor.CreateScalarKeyFrameAnimation();
            fade.Duration = duration;
            fade.InsertKeyFrame(0, opacity);
            fade.InsertKeyFrame(sustainUntil, opacity * .74f);
            fade.InsertKeyFrame(1, 0);
            Visual.StartAnimation("Opacity", fade);

            if (displacement == default) return;
            using var fly = compositor.CreateVector3KeyFrameAnimation();
            fly.Duration = duration;
            fly.InsertKeyFrame(0, Vector3.Zero);
            fly.InsertKeyFrame(1, displacement, ease);
            Visual.StartAnimation("Translation", fly);
        }

        internal void Reset()
        {
            Visual.StopAnimation("Opacity");
            Visual.StopAnimation("Scale");
            Visual.StopAnimation("Translation");
            Visual.Opacity = 0;
            Visual.Scale = Vector3.One;
            element.Translation = Vector3.Zero;
        }
    }
}