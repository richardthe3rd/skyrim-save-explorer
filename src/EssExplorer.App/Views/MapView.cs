using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using EssExplorer.App.ViewModels;
using EssExplorer.Core.Explorer;

namespace EssExplorer.App.Views;

/// <summary>
/// Draws the Map tab: an optional picture, gridlines every 10 cells, map markers, the save trail and
/// this save's position, scaled to fit with north up. Colours come from theme resources (MapMarkerBrush,
/// MapTrailBrush in App.axaml, a validated blue and orange pair); marks also differ by shape, so colour is
/// never the only cue: markers are circles (hollow when not shown, ringed when the location is cleared), saves are squares, this save a
/// cross, and the marker picked on the World tab a thick orange ring.
/// </summary>
public sealed class MapView : Control
{
    public static readonly StyledProperty<MapViewModel?> MapProperty =
        AvaloniaProperty.Register<MapView, MapViewModel?>(nameof(Map));

    private const double HitRadius = 10;

    static MapView()
    {
        AffectsRender<MapView>(MapProperty);
        FocusableProperty.OverrideDefaultValue<MapView>(true);
    }

    public MapView() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public MapViewModel? Map
    {
        get => GetValue(MapProperty);
        set => SetValue(MapProperty, value);
    }

    /// <summary>Redraw after a toggle, a slider or the trail changed.</summary>
    public void Refresh() => InvalidateVisual();

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (Map is not { } map || Frame() is not { } f)
        {
            return;
        }

        var surface = Brush("SystemControlBackgroundBaseLowBrush", Brushes.WhiteSmoke);
        var ink = Brush("SystemControlForegroundBaseHighBrush", Brushes.Black);
        var grid = new Pen(Brush("SystemControlForegroundBaseLowBrush", Brushes.LightGray), 1);
        var marker = Brush("MapMarkerBrush", Brushes.SteelBlue);
        var seen = Brush("SystemControlForegroundBaseMediumBrush", Brushes.Gray);
        var trail = Brush("MapTrailBrush", Brushes.OrangeRed);
        var background = Brush("SystemControlBackgroundAltHighBrush", Brushes.White);

        var area = new Rect(f.Origin, new Size(f.Width, f.Height));
        context.FillRectangle(surface, area, 6);
        using (context.PushClip(area))
        {
            if (map.Image.Image is { } image)
            {
                // Placed in world units, not relative to the fitted area, so it does not move between saves.
                var (west, north, width, height) = map.Image.WorldArea(image.Size.Width, image.Size.Height);
                using (context.PushOpacity(map.Image.Opacity / 100))
                {
                    context.DrawImage(image, new Rect(f.P(west, north), new Size(width * f.Scale, height * f.Scale)));
                }
            }

            for (var gx = Math.Ceiling(f.X0 / MapFrame.Cell / 10) * 10; gx * MapFrame.Cell <= f.X1; gx += 10)
            {
                context.DrawLine(grid, f.P(gx * MapFrame.Cell, f.Y0), f.P(gx * MapFrame.Cell, f.Y1));
            }

            for (var gy = Math.Ceiling(f.Y0 / MapFrame.Cell / 10) * 10; gy * MapFrame.Cell <= f.Y1; gy += 10)
            {
                context.DrawLine(grid, f.P(f.X0, gy * MapFrame.Cell), f.P(f.X1, gy * MapFrame.Cell));
            }

            if (map.ShowTrail && map.Trail.Count > 0)
            {
                var dashed = new Pen(trail, 2, new DashStyle([3, 2], 0));
                for (var i = 1; i < map.Trail.Count; i++)
                {
                    context.DrawLine(dashed, f.P(map.Trail[i - 1].X, map.Trail[i - 1].Y), f.P(map.Trail[i].X, map.Trail[i].Y));
                }

                var ring = new Pen(background, 1.5);
                foreach (var t in map.Trail)
                {
                    var c = f.P(t.X, t.Y);
                    context.DrawRectangle(trail, ring, new Rect(c.X - 4, c.Y - 4, 8, 8));
                }
            }

            var outline = new Pen(ink, 1);
            var dotRing = new Pen(background, 1.5);
            foreach (var m in Visible(map))
            {
                var c = f.P(m.X, m.Y);
                switch (m.Flag)
                {
                    case 3:
                        context.DrawEllipse(marker, dotRing, c, 5, 5);
                        break;
                    case 1:
                        context.DrawEllipse(seen, dotRing, c, 4, 4);
                        break;
                    default:
                        context.DrawEllipse(null, outline, c, 4, 4);
                        break;
                }

                if (m.Cleared is not null)
                {
                    // A cleared location's marker: a ring around the dot, so the cue is shape as well as colour.
                    context.DrawEllipse(null, outline, c, 8, 8);
                }
            }

            if (map.Selected is { } picked && Visible(map).Contains(picked))
            {
                var c = f.P(picked.X, picked.Y);
                context.DrawEllipse(null, new Pen(background, 5), c, 13, 13);
                context.DrawEllipse(null, new Pen(trail, 3), c, 13, 13);
            }

            if (map.Here is { } here)
            {
                var c = f.P(here.X, here.Y);
                var cross = new Pen(trail, 3, lineCap: PenLineCap.Round);
                context.DrawLine(cross, new Point(c.X - 9, c.Y), new Point(c.X + 9, c.Y));
                context.DrawLine(cross, new Point(c.X, c.Y - 9), new Point(c.X, c.Y + 9));
            }
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerMoved(e);
        var tip = Describe(e.GetPosition(this));
        ToolTip.SetTip(this, tip);
        ToolTip.SetIsOpen(this, tip is not null);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        ToolTip.SetIsOpen(this, false);
    }

    private static IEnumerable<MapMarker> Visible(MapViewModel map) =>
        map.Markers.Where(m => m.Flag switch { 3 => map.ShowDiscovered, 1 => map.ShowSeen, _ => map.ShowHidden }
            && (!map.OnlyCleared || m.Cleared is not null));

    private string? Describe(Point at)
    {
        if (Map is not { } map || Frame() is not { } f)
        {
            return null;
        }

        var candidates = Visible(map).Select(m => (Text: m.Describe(), m.X, m.Y))
            .Concat(map.ShowTrail ? map.Trail.Select(t => (Text: t.Describe(), t.X, t.Y)) : [])
            .Concat(map.Here is { } h ? [(Text: "This save", h.X, h.Y)] : [])
            .Select(c => new Tip(c.Text, f.P(c.X, c.Y)));
        return HitTest.Nearest(candidates, c => c.At, at, HitRadius) is { } nearest
            ? nearest.Text + string.Format(CultureInfo.CurrentCulture, " (cell {0}, {1})", f.CellX(at.X), f.CellY(at.Y))
            : null;
    }

    private sealed record Tip(string Text, Point At);

    /// <summary>World bounds of everything plotted, padded 6 %, fitted into the control with north up.</summary>
    private MapFrame? Frame()
    {
        if (Map is not { } map)
        {
            return null;
        }

        var points = map.Markers.Select(m => (m.X, m.Y)).Concat(map.Trail.Select(t => (t.X, t.Y)))
            .Concat(map.Here is { } here ? [(here.X, here.Y)] : []);
        return MapFrame.Fit(points, Bounds.Size);
    }

    private IBrush Brush(string key, IBrush fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : fallback;
}

/// <summary>
/// The world area shown on the map, fitted into a control with north up: world X grows to the right,
/// world Y grows up the screen.
/// </summary>
internal sealed record MapFrame(double X0, double X1, double Y0, double Y1, double Scale, Point Origin, double Width, double Height)
{
    /// <summary>World units per exterior cell.</summary>
    public const double Cell = 4096;

    /// <summary>
    /// The frame for <paramref name="points"/> (world X, Y): their bounds padded by 6 % of the larger
    /// side and at least one cell, scaled to fit <paramref name="size"/> and centred in it. None when there
    /// is nothing to plot or the control is under 10 px either way.
    /// </summary>
    public static MapFrame? Fit(IEnumerable<(double X, double Y)> points, Size size)
    {
        ArgumentNullException.ThrowIfNull(points);
        var list = points.ToList();
        if (list.Count == 0 || size.Width < 10 || size.Height < 10)
        {
            return null;
        }

        double x0 = list.Min(p => p.X), x1 = list.Max(p => p.X), y0 = list.Min(p => p.Y), y1 = list.Max(p => p.Y);
        var pad = Math.Max(Math.Max(x1 - x0, y1 - y0) * 0.06, Cell);
        x0 -= pad;
        x1 += pad;
        y0 -= pad;
        y1 += pad;
        var scale = Math.Min(size.Width / (x1 - x0), size.Height / (y1 - y0));
        var w = (x1 - x0) * scale;
        var h = (y1 - y0) * scale;
        return new MapFrame(x0, x1, y0, y1, scale, new Point((size.Width - w) / 2, (size.Height - h) / 2), w, h);
    }

    /// <summary>The control point for world position (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public Point P(double x, double y) => new(Origin.X + ((x - X0) * Scale), Origin.Y + ((Y1 - y) * Scale));

    public double WorldX(double screen) => X0 + ((screen - Origin.X) / Scale);

    public double WorldY(double screen) => Y1 - ((screen - Origin.Y) / Scale);

    /// <summary>The exterior cell column under control X <paramref name="screen"/>.</summary>
    public double CellX(double screen) => Math.Floor(WorldX(screen) / Cell);

    /// <summary>The exterior cell row under control Y <paramref name="screen"/>.</summary>
    public double CellY(double screen) => Math.Floor(WorldY(screen) / Cell);
}
