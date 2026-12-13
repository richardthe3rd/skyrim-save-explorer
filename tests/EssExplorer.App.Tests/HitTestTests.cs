using Avalonia;
using EssExplorer.App.ViewModels;
using EssExplorer.App.Views;

namespace EssExplorer.App.Tests;

/// <summary>The geometry behind the Timeline charts and the Map: where things are drawn and what the pointer is over.</summary>
public class HitTestTests
{
    private sealed record Dot(string Name, Point At);

    [Fact]
    public void The_nearest_item_within_the_radius_is_found()
    {
        Dot[] dots = [new("far", new(0, 0)), new("near", new(10, 10)), new("tie", new(14, 10))];

        Assert.Equal("near", HitTest.Nearest(dots, d => d.At, new(12, 10), 5)!.Name); // first of two at 2 px
        Assert.Equal("tie", HitTest.Nearest(dots, d => d.At, new(13, 10), 5)!.Name);
        Assert.Equal("far", HitTest.Nearest(dots, d => d.At, new(3, 4), 5)!.Name); // exactly on the radius
        Assert.Null(HitTest.Nearest(dots, d => d.At, new(3.1, 4), 5));
        Assert.Null(HitTest.Nearest(Array.Empty<Dot>(), d => d.At, new(0, 0), 5));
    }

    [Fact]
    public void Chart_values_run_across_from_0_hours_and_up_from_0()
    {
        // 200 x 100 control: the plot is 132 px wide (48 left, 20 right) and 66 px high (10 top, 24 bottom).
        var chart = new SeriesChart("Gold", [new(0, 0, "Save 1"), new(5, 50, "Save 2"), new(10, 100, "Save 3")], 10);
        var layout = ChartLayout.For(chart, new Size(200, 100));

        Assert.Equal(132, layout.PlotWidth);
        Assert.Equal(66, layout.PlotHeight);
        Assert.Equal(new Point(48, 76), layout.At(chart.Points[0]));
        Assert.Equal(new Point(114, 43), layout.At(chart.Points[1]));
        Assert.Equal(new Point(180, 10), layout.At(chart.Points[2]));
    }

    [Fact]
    public void A_chart_of_zeros_gets_an_axis_to_1()
    {
        var chart = new SeriesChart("Bounty", [new(1, 0, "Save 1"), new(2, 0, "Save 2")], 2);
        var layout = ChartLayout.For(chart, new Size(200, 100));

        Assert.Equal(1, layout.MaxValue);
        Assert.Equal(76, layout.Y(0)); // on the baseline, not NaN
    }

    [Fact]
    public void The_chart_dot_under_the_pointer_is_found()
    {
        var chart = new SeriesChart("Gold", [new(0, 0, "Save 1"), new(5, 50, "Save 2"), new(10, 100, "Save 3")], 10);
        var layout = ChartLayout.For(chart, new Size(200, 100));

        Assert.Equal("Save 2", layout.Nearest(chart.Points, new(120, 40), 12)!.Save);
        Assert.Null(layout.Nearest(chart.Points, new(81, 60), 12)); // between dots
    }

    [Fact]
    public void The_map_fits_the_plotted_area_with_north_up()
    {
        // 10 x 4 cells apart: padded by a cell (6 % of 40960 is less) to 12 x 6 cells, in a 600 x 600 control.
        const double C = MapFrame.Cell;
        var f = MapFrame.Fit([(0, 0), (10 * C, 4 * C)], new Size(600, 600))!;

        Assert.Equal(600 / (12 * C), f.Scale, 12);
        Assert.Equal(new Point(0, 150), f.Origin); // centred top to bottom
        Assert.Equal((600, 300), (f.Width, f.Height));

        var southWest = f.P(0, 0);
        var northEast = f.P(10 * C, 4 * C);
        Assert.Equal(50, southWest.X, 9);
        Assert.Equal(400, southWest.Y, 9);
        Assert.Equal(550, northEast.X, 9);
        Assert.Equal(200, northEast.Y, 9); // north is up
    }

    [Fact]
    public void Map_points_go_back_to_world_positions_and_cells()
    {
        const double C = MapFrame.Cell;
        var f = MapFrame.Fit([(-3 * C, -2 * C), (20 * C, 10 * C)], new Size(800, 500))!;

        foreach (var (x, y) in new[] { (0.0, 0.0), (-2.5 * C, 7.25 * C), (19.9 * C, -1.5 * C) })
        {
            var p = f.P(x, y);
            Assert.Equal(x, f.WorldX(p.X), 6);
            Assert.Equal(y, f.WorldY(p.Y), 6);
        }

        var inCell = f.P((-2 * C) + 1, (5 * C) + 1);
        Assert.Equal((-2, 5), (f.CellX(inCell.X), f.CellY(inCell.Y)));
        var westOfZero = f.P(-1, -1);
        Assert.Equal((-1, -1), (f.CellX(westOfZero.X), f.CellY(westOfZero.Y)));
    }

    [Fact]
    public void A_wide_padding_is_used_for_a_large_area()
    {
        // 100 cells across: 6 % (6 cells) is more than one cell.
        const double C = MapFrame.Cell;
        var f = MapFrame.Fit([(0, 0), (100 * C, 0)], new Size(1000, 1000))!;

        Assert.Equal(-6 * C, f.X0, 6);
        Assert.Equal(106 * C, f.X1, 6);
        Assert.Equal((-6 * C, 6 * C), (f.Y0, f.Y1));
    }

    [Theory]
    [InlineData(0, 600, 600)]
    [InlineData(1, 9, 600)]
    [InlineData(1, 600, 9)]
    public void Nothing_is_fitted_without_points_or_room(int points, double width, double height)
    {
        Assert.Null(MapFrame.Fit(Enumerable.Repeat((0.0, 0.0), points), new Size(width, height)));
    }

    [Fact]
    public void A_single_point_is_centred()
    {
        var f = MapFrame.Fit([(1000, 2000)], new Size(300, 200))!;

        var p = f.P(1000, 2000);
        Assert.Equal(150, p.X, 9);
        Assert.Equal(100, p.Y, 9);
    }
}
