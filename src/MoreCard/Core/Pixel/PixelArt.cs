namespace MoreCard.Core.Pixel;

/// <summary>Serializable 16×16 pixel artwork. Each row is 16 palette keys from <see cref="PixelPalette.Keys"/>.</summary>
public sealed record PixelState
{
    public int Version { get; init; } = 1;
    public int Size { get; init; } = PixelPalette.Size;
    public List<string> Rows { get; init; } = [];
}

/// <summary>Fixed 16-color palette. Key '0' means empty (the paper background shows through).</summary>
public static class PixelPalette
{
    public const int Size = 16;
    public const char Empty = '0';
    public const string Keys = "0123456789ABCDEF";

    public static readonly uint[] Rgb =
    [
        0x000000, // 0 empty
        0x2B2233, // 1 ink
        0xFFFFFF, // 2 white
        0xF39C5E, // 3 orange
        0xD3744D, // 4 caramel
        0xFFF1DE, // 5 cream
        0xEF8BA2, // 6 pink
        0xE5484D, // 7 tomato red
        0xFFD166, // 8 lemon
        0xA7E35B, // 9 lime
        0x35B779, // A forest green
        0x2FC8C0, // B mint
        0x58A6FF, // C sky blue
        0x9B7BFF, // D grape purple
        0x8A5A3C, // E cocoa brown
        0x9AA4B2  // F cloud gray
    ];

    public static readonly string[] Names =
    [
        "橡皮", "墨黑", "纯白", "橘猫", "焦糖", "奶油", "樱花粉", "番茄红",
        "柠檬黄", "青柠", "森林绿", "薄荷", "天空蓝", "葡萄紫", "可可棕", "云灰"
    ];

    public static bool IsKey(char key) => Keys.IndexOf(key) >= 0;
    public static bool IsColor(char key) => key != Empty && IsKey(key);

    public static uint RgbOf(char key)
    {
        var index = Keys.IndexOf(key);
        return index >= 0 ? Rgb[index] : 0;
    }

    public static string NameOf(char key)
    {
        var index = Keys.IndexOf(key);
        return index >= 0 ? Names[index] : Names[0];
    }
}

/// <summary>Pure grid operations for the pixel pad: default art, parsing, Bresenham lines and symmetric inspiration.</summary>
public static class PixelArt
{
    public const int Size = PixelPalette.Size;

    /// <summary>Default artwork: the orange mosaic kitten, redrawn as a 16×16 sprite.</summary>
    public static readonly string[] DefaultRows =
    [
        "0000000000000000",
        "0011000000001100",
        "0133100000013310",
        "0133310000133310",
        "0133333333333310",
        "1333333333333331",
        "1333333333333331",
        "1333213333123331",
        "1333113333113331",
        "1333333333333331",
        "1366333333336631",
        "1333555665553331",
        "1333555555553331",
        "0013333883333100",
        "0001111111111000",
        "0000000000000000"
    ];

    private static readonly char[] InspirationKeys = ['1', '3', '4', '6', '7', '8', '9', 'A', 'B', 'C', 'D', 'E', 'F'];

    public static string[] BlankRows() => Enumerable.Repeat(new string(PixelPalette.Empty, Size), Size).ToArray();

    public static PixelState CreateDefault() => new() { Rows = [.. DefaultRows] };

    public static PixelState CreateBlank() => new() { Rows = [.. BlankRows()] };

    public static char[,] Clone(char[,] grid)
    {
        if (grid.GetLength(0) != Size || grid.GetLength(1) != Size)
            throw new ArgumentException("Pixel grid must be 16×16.", nameof(grid));
        var copy = new char[Size, Size];
        Array.Copy(grid, copy, grid.Length);
        return copy;
    }

    public static char[,] GridFromRows(IEnumerable<string>? rows)
    {
        var grid = new char[Size, Size];
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
                grid[y, x] = PixelPalette.Empty;

        if (rows is null) return grid;
        var yIndex = 0;
        foreach (var row in rows)
        {
            if (yIndex >= Size) break;
            if (!string.IsNullOrEmpty(row))
            {
                var limit = Math.Min(Size, row.Length);
                for (var x = 0; x < limit; x++)
                {
                    var key = row[x];
                    if (PixelPalette.IsKey(key)) grid[yIndex, x] = key;
                }
            }
            yIndex++;
        }
        return grid;
    }

    public static List<string> RowsFromGrid(char[,] grid)
    {
        if (grid.GetLength(0) != Size || grid.GetLength(1) != Size)
            throw new ArgumentException("Pixel grid must be 16×16.", nameof(grid));
        var rows = new List<string>(Size);
        var buffer = new char[Size];
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                var key = grid[y, x];
                buffer[x] = PixelPalette.IsKey(key) ? key : PixelPalette.Empty;
            }
            rows.Add(new string(buffer));
        }
        return rows;
    }

    public static PixelState StateFromGrid(char[,] grid) => new() { Rows = RowsFromGrid(grid) };

    public static int CountFilled(char[,] grid)
    {
        var count = 0;
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
                if (PixelPalette.IsColor(grid[y, x])) count++;
        return count;
    }

    /// <summary>Bresenham line points clipped to the 16×16 board, including both endpoints.</summary>
    public static IEnumerable<(int X, int Y)> Line(int x0, int y0, int x1, int y1)
    {
        var dx = Math.Abs(x1 - x0);
        var sx = x0 < x1 ? 1 : -1;
        var dy = -Math.Abs(y1 - y0);
        var sy = y0 < y1 ? 1 : -1;
        var error = dx + dy;
        while (true)
        {
            if (x0 is >= 0 and < Size && y0 is >= 0 and < Size) yield return (x0, y0);
            if (x0 == x1 && y0 == y1) yield break;
            var e2 = 2 * error;
            if (e2 >= dy)
            {
                if (x0 == x1) break;
                error += dy;
                x0 += sx;
            }
            if (e2 <= dx)
            {
                if (y0 == y1) break;
                error += dx;
                y0 += sy;
            }
        }
    }

    /// <summary>Random left-right mirrored doodle used by the inspiration button.</summary>
    public static char[,] GenerateSymmetric(Random rng, double density = 0.4)
    {
        ArgumentNullException.ThrowIfNull(rng);
        density = Math.Clamp(density, 0, 1);
        var grid = new char[Size, Size];
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size / 2; x++)
            {
                var key = rng.NextDouble() < density
                    ? InspirationKeys[rng.Next(InspirationKeys.Length)]
                    : PixelPalette.Empty;
                grid[y, x] = key;
                grid[y, Size - 1 - x] = key;
            }
        }
        return grid;
    }
}