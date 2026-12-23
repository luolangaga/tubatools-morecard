using MoreCard.Core.Pixel;

namespace MoreCard.Core.Tests;

public sealed class PixelArtTests
{
    [Fact]
    public void Default_artwork_is_a_valid_16_by_16_sprite()
    {
        var state = PixelArt.CreateDefault();
        Assert.Equal(16, PixelArt.DefaultRows.Length);
        Assert.Equal(16, state.Rows.Count);
        foreach (var row in state.Rows)
        {
            Assert.Equal(16, row.Length);
            Assert.All(row, c => Assert.True(PixelPalette.IsKey(c)));
        }
        var grid = PixelArt.GridFromRows(state.Rows);
        Assert.True(PixelArt.CountFilled(grid) > 120);
        Assert.Equal('3', grid[5, 5]); // orange fur
        Assert.Equal('1', grid[1, 2]); // ear outline
    }

    [Fact]
    public void Grid_and_rows_round_trip_and_clamp_bad_input()
    {
        var grid = PixelArt.GridFromRows(["XYZ", "13"]);
        Assert.Equal(PixelPalette.Empty, grid[0, 0]);
        Assert.Equal('1', grid[1, 0]);
        Assert.Equal('3', grid[1, 1]);
        Assert.Equal(PixelPalette.Empty, grid[15, 15]);

        var rows = PixelArt.RowsFromGrid(grid);
        Assert.Equal(16, rows.Count);
        Assert.All(rows, r => Assert.Equal(16, r.Length));
        Assert.Equal('3', PixelArt.GridFromRows(rows)[1, 1]);
    }

    [Fact]
    public void Blank_canvas_has_no_filled_pixels_and_invalid_keys_are_cleaned()
    {
        var blank = PixelArt.CreateBlank();
        var grid = PixelArt.GridFromRows(blank.Rows);
        Assert.Equal(0, PixelArt.CountFilled(grid));
        grid[3, 4] = '?';
        Assert.Equal(PixelPalette.Empty, PixelArt.RowsFromGrid(grid)[3][4]);
        grid[3, 4] = 'C';
        Assert.Equal(1, PixelArt.CountFilled(grid));
    }

    [Fact]
    public void Bresenham_line_includes_endpoints_and_has_no_gaps()
    {
        var horizontal = PixelArt.Line(2, 5, 9, 5).ToList();
        Assert.Equal(8, horizontal.Count);
        Assert.Equal((2, 5), horizontal[0]);
        Assert.Equal((9, 5), horizontal[^1]);

        var diagonal = PixelArt.Line(0, 0, 4, 4).ToList();
        Assert.Equal([(0, 0), (1, 1), (2, 2), (3, 3), (4, 4)], diagonal);

        var steep = PixelArt.Line(3, 1, 5, 7).ToList();
        Assert.Contains((3, 1), steep);
        Assert.Contains((5, 7), steep);
        for (var i = 1; i < steep.Count; i++)
        {
            Assert.True(Math.Abs(steep[i].X - steep[i - 1].X) <= 1);
            Assert.True(Math.Abs(steep[i].Y - steep[i - 1].Y) <= 1);
        }
    }

    [Fact]
    public void Line_clips_points_outside_the_board()
    {
        var clipped = PixelArt.Line(-5, 5, 20, 5).ToList();
        Assert.Equal(16, clipped.Count);
        Assert.All(clipped, p => Assert.InRange(p.X, 0, 15));
    }

    [Fact]
    public void Symmetric_inspiration_is_mirrored_and_valid()
    {
        var grid = PixelArt.GenerateSymmetric(new Random(20261218), density: 0.5);
        for (var y = 0; y < 16; y++)
            for (var x = 0; x < 16; x++)
            {
                Assert.True(PixelPalette.IsKey(grid[y, x]));
                Assert.Equal(grid[y, x], grid[y, 15 - x]);
            }
        Assert.True(PixelArt.CountFilled(grid) > 30);

        var sameAgain = PixelArt.GenerateSymmetric(new Random(20261218), density: 0.5);
        Assert.Equal(PixelArt.RowsFromGrid(grid), PixelArt.RowsFromGrid(sameAgain));
    }

    [Fact]
    public void Normalize_falls_back_for_wrong_size_or_missing_rows_but_keeps_blank_canvas()
    {
        Assert.Equal(PixelArt.DefaultRows, PixelStore.Normalize(null).Rows);
        Assert.Equal(PixelArt.DefaultRows, PixelStore.Normalize(new PixelState { Size = 8, Rows = ["0000"] }).Rows);
        Assert.Equal(PixelArt.DefaultRows, PixelStore.Normalize(new PixelState { Rows = [] }).Rows);

        var blankState = PixelArt.CreateBlank();
        var normalized = PixelStore.Normalize(blankState);
        Assert.Equal(16, normalized.Rows.Count);
        Assert.All(normalized.Rows, r => Assert.Equal(new string('0', 16), r));
    }

    [Fact]
    public async Task Store_round_trips_and_quarantines_broken_files()
    {
        using var dir = new TempDirectory();
        var store = new PixelStore(dir.Path);
        var grid = PixelArt.GridFromRows(PixelArt.CreateBlank().Rows);
        grid[0, 0] = '7';
        grid[15, 15] = 'C';
        await store.SaveAsync(grid);

        var loaded = await new PixelStore(dir.Path).LoadAsync();
        var loadedGrid = PixelArt.GridFromRows(loaded.Rows);
        Assert.Equal('7', loadedGrid[0, 0]);
        Assert.Equal('C', loadedGrid[15, 15]);
        Assert.Equal(2, PixelArt.CountFilled(loadedGrid));

        await File.WriteAllTextAsync(store.FilePath, "{{{ broken");
        var recovered = await store.LoadAsync();
        Assert.Equal(PixelArt.DefaultRows, recovered.Rows);
        Assert.False(File.Exists(store.FilePath));
        Assert.Single(Directory.GetFiles(dir.Path, "pixel.corrupt-*.json"));
    }
}