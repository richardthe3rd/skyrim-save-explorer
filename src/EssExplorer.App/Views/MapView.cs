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

    private const double Cell = 4096; // world units per exterior cell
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

            for (var gx = Math.Ceiling(f.X0 / Cell / 10) * 10; gx * Cell <= f.X1; gx += 10)
            {
                context.DrawLine(grid, f.P(gx * Cell, f.Y0), f.P(gx * Cell, f.Y1));
            }

            for (var gy = Math.Ceiling(f.Y0 / Cell / 10) * 10; gy * Cell <= f.Y1; gy += 10)
            {
                context.DrawLine(grid, f.P(f.X0, gy * Cell), f.P(f.X1, gy * Cell));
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

        static double Distance(Point a, Point b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));
        var candidates = Visible(map).Select(m => (Text: m.Describe(), At: f.P(m.X, m.Y)))
            .Concat(map.ShowTrail ? map.Trail.Select(t => (Text: t.Describe(), At: f.P(t.X, t.Y))) : [])
            .Concat(map.Here is { } h ? [(Text: "This save", At: f.P(h.X, h.Y))] : [])
            .Select(c => (c.Text, D: Distance(c.At, at)))
            .Where(c => c.D <= HitRadius)
            .OrderBy(c => c.D)
            .ToList();
        if (candidates.Count == 0)
        {
            return null;
        }

        var cellX = Math.Floor(f.WorldX(at.X) / Cell);
        var cellY = Math.Floor(f.WorldY(at.Y) / Cell);
        return candidates[0].Text + string.Format(CultureInfo.CurrentCulture, " (cell {0}, {1})", cellX, cellY);
    }

    /// <summary>World bounds of everything plotted, padded 6 %, fitted into the control with north up.</summary>
    private MapFrame? Frame()
    {
        if (Map is not { } map)
        {
            return null;
        }

        var xs = map.Markers.Select(m => m.X).Concat(map.Trail.Select(t => t.X)).ToList();
        var ys = map.Markers.Select(m => m.Y).Concat(map.Trail.Select(t => t.Y)).ToList();
        if (map.Here is { } here)
        {
            xs.Add(here.X);
            ys.Add(here.Y);
        }

        if (xs.Count == 0 || Bounds.Width < 10 || Bounds.Height < 10)
        {
            return null;
        }

        double x0 = xs.Min(), x1 = xs.Max(), y0 = ys.Min(), y1 = ys.Max();
        var pad = Math.Max(Math.Max(x1 - x0, y1 - y0) * 0.06, Cell);
        x0 -= pad;
        x1 += pad;
        y0 -= pad;
        y1 += pad;
        var scale = Math.Min(Bounds.Width / (x1 - x0), Bounds.Height / (y1 - y0));
        var w = (x1 - x0) * scale;
        var h = (y1 - y0) * scale;
        return new MapFrame(x0, x1, y0, y1, scale, new Point((Bounds.Width - w) / 2, (Bounds.Height - h) / 2), w, h);
    }

    private IBrush Brush(string key, IBrush fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : fallback;

    private sealed record MapFrame(double X0, double X1, double Y0, double Y1, double Scale, Point Origin, double Width, double Height)
    {
        public Point P(double x, double y) => new(Origin.X + ((x - X0) * Scale), Origin.Y + ((Y1 - y) * Scale));

        public double WorldX(double screen) => X0 + ((screen - Origin.X) / Scale);

        public double WorldY(double screen) => Y1 - ((screen - Origin.Y) / Scale);
    }
}
