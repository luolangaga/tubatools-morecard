using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI;
using Windows.Foundation;
using Windows.UI;

namespace MoreCard.Ui;

/// <summary>
/// Original 26×24 pixel mosaic kitten. Every cell is a tiny XAML rectangle, so it scales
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

    private readonly Canvas _face = new() { Width = Columns, Height = Rows };
    private readonly CompositeTransform _motion = new();
    private bool? _eyesClosed;

    public MosaicCatArt(double width = 292, double height = 268)
    {
        Width = width;
        Height = height;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        RenderTransformOrigin = new Point(0.5, 0.95);
        RenderTransform = _motion;
        IsHitTestVisible = false;

        var stage = new Grid { Width = Columns, Height = Rows, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

        // A subtle stepped shadow made of the same mosaic cells keeps the silhouette grounded.
        var shadow = new Canvas { Width = Columns, Height = Rows, Opacity = 0.42 };
        for (var x = 5; x <= 20; x++)
            AddCell(shadow, x, 23, 1.05, 1.05, Color.FromArgb(255, 22, 18, 34));
        for (var x = 7; x <= 18; x++)
            AddCell(shadow, x, 22, 1.05, 1.05, Color.FromArgb(255, 22, 18, 34));
        stage.Children.Add(shadow);

        var body = new Canvas { Width = Columns, Height = Rows };
        for (var row = 0; row < Sprite.Length; row++)
        {
            for (var col = 0; col < Sprite[row].Length; col++)
            {
                var key = Sprite[row][col];
                if (key == '.' || !Palette.TryGetValue(key, out var color)) continue;
                AddCell(body, col, row, 1.018, 1.018, color);
            }
        }
        stage.Children.Add(body);
        stage.Children.Add(_face);

        Children.Add(new Viewbox
        {
            Stretch = Stretch.Uniform,
            Child = stage,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(1)
        });
        SetEyesClosed(false);
    }

    private static void AddCell(Canvas canvas, int column, int row, double width, double height, Color color)
    {
        var rect = new Rectangle
        {
            Width = width,
            Height = height,
            Fill = new SolidColorBrush(color),
            RadiusX = 0.045,
            RadiusY = 0.045
        };
        Canvas.SetLeft(rect, column);
        Canvas.SetTop(rect, row);
        canvas.Children.Add(rect);
    }

    public void SetEyesClosed(bool closed)
    {
        if (_eyesClosed == closed) return;
        _eyesClosed = closed;
        _face.Children.Clear();
        if (!closed) return;

        // Replace the 2×2 eyes with two soft horizontal lid lines.
        foreach (var start in new[] { 9, 16 })
        {
            for (var col = start; col <= start + 1; col++)
            {
                AddCell(_face, col, 10, 1.02, 1.02, Palette['M']);
                AddCell(_face, col, 11, 1.02, 1.02, Palette['O']);
            }
        }
    }

    public void SetPose(double scaleX, double scaleY, double offsetX, double offsetY, double rotationDegrees)
    {
        _motion.ScaleX = scaleX;
        _motion.ScaleY = scaleY;
        _motion.TranslateX = offsetX;
        _motion.TranslateY = offsetY;
        _motion.Rotation = rotationDegrees;
    }
}
