using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using EssExplorer.App.ViewModels;

namespace EssExplorer.App.Views;

/// <summary>
/// One small chart for the Timeline: a 2 px line with 8 px dots in the theme's accent colour, against
/// hours played. The y axis runs from 0 to the series maximum. Hovering a dot shows its save and value;
/// the list under each chart gives every value for the keyboard and screen readers.
/// Colours come from theme resources, so it follows Light and Dark.
/// </summary>
public sealed class LineChart : Control
{
    public static readonly StyledProperty<SeriesChart?> ChartProperty =
        AvaloniaProperty.Register<LineChart, SeriesChart?>(nameof(Chart));

    private const double DotRadius = 4;
    private const double HitRadius = 12;

    static LineChart()
    {
        AffectsRender<LineChart>(ChartProperty);
        FocusableProperty.OverrideDefaultValue<LineChart>(true);
    }

    public LineChart() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public SeriesChart? Chart
    {
        get => GetValue(ChartProperty);
        set => SetValue(ChartProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == ChartProperty)
        {
            AutomationProperties.SetName(this, Chart?.Description ?? "");
        }
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (Chart is not { Points.Count: > 0 } chart)
        {
            return;
        }

        var accent = Brush("SystemControlHighlightAccentBrush", Brushes.SteelBlue);
        var muted = Brush("SystemControlForegroundBaseMediumBrush", Brushes.Gray);
        var grid = new Pen(Brush("SystemControlForegroundBaseLowBrush", Brushes.LightGray), 1);
        var surface = Brush("SystemControlBackgroundAltHighBrush", Brushes.White);

        var layout = ChartLayout.For(chart, Bounds.Size);
        var (left, right) = (ChartLayout.Left, Bounds.Width - ChartLayout.Right);
        var top = layout.Y(layout.MaxValue);
        var baseline = layout.Y(0);

        // Recessive grid: baseline, top line at the maximum, and an hour tick every few hours.
        context.DrawLine(grid, new Point(left, baseline), new Point(right, baseline));
        context.DrawLine(grid, new Point(left, top), new Point(right, top));
        Text(context, Formats.Number(layout.MaxValue), new Point(left - 6, top), muted, alignRight: true);
        Text(context, "0", new Point(left - 6, baseline), muted, alignRight: true);
        var step = TickStep(chart.MaxHours, layout.PlotWidth);
        for (var t = 0.0; t <= chart.MaxHours; t += step)
        {
            Text(context, $"{t.ToString(CultureInfo.CurrentCulture)} h", new Point(layout.X(t), Bounds.Height - ChartLayout.Bottom + 12), muted, alignRight: false, centre: true);
        }

        // No line across an unreadable save, or a save without this value.
        var line = new Pen(accent, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        for (var i = 1; i < chart.Points.Count; i++)
        {
            if (!chart.Points[i].AfterGap)
            {
                context.DrawLine(line, layout.At(chart.Points[i - 1]), layout.At(chart.Points[i]));
            }
        }

        // Dots with a 2 px ring in the surface colour, so overlapping dots stay apart.
        var ring = new Pen(surface, 2);
        foreach (var p in chart.Points)
        {
            context.DrawEllipse(accent, ring, layout.At(p), DotRadius, DotRadius);
        }
    }

    /// <summary>Hours between axis labels: the smallest round step that leaves room for each label.</summary>
    public static double TickStep(double maxHours, double plotWidth)
    {
        const double MinLabelSpacing = 56;
        var steps = new[] { 1.0, 2, 5 };
        for (var scale = 1.0; ; scale *= 10)
        {
            foreach (var s in steps)
            {
                var step = s * scale;
                if (plotWidth <= 0 || maxHours <= 0 || plotWidth * step / maxHours >= MinLabelSpacing || step >= maxHours)
                {
                    return step;
                }
            }
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerMoved(e);
        var tip = Nearest(e.GetPosition(this)) is { } p
            ? $"{p.Save}, {p.Hours.ToString("0.0", CultureInfo.CurrentCulture)} h: {Chart!.Name} {Formats.Number(p.Value)}"
            : null;
        ToolTip.SetTip(this, tip);
        ToolTip.SetIsOpen(this, tip is not null);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        ToolTip.SetIsOpen(this, false);
    }

    /// <summary>The dot nearest the pointer, within <see cref="HitRadius"/>.</summary>
    private ChartPoint? Nearest(Point at) =>
        Chart is { Points.Count: > 0 } chart ? ChartLayout.For(chart, Bounds.Size).Nearest(chart.Points, at, HitRadius) : null;

    private IBrush Brush(string key, IBrush fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : fallback;

    private static void Text(DrawingContext context, string text, Point at, IBrush brush, bool alignRight, bool centre = false)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 12, brush);
        var x = alignRight ? at.X - formatted.Width : centre ? at.X - (formatted.Width / 2) : at.X;
        context.DrawText(formatted, new Point(x, at.Y - (formatted.Height / 2)));
    }
}

/// <summary>
/// Where a chart's values fall in a control of the given size: hours played across from 0 to
/// <see cref="MaxHours"/>, values up from 0 to <see cref="MaxValue"/>, inside fixed margins for the labels.
/// </summary>
internal readonly record struct ChartLayout(double Width, double Height, double MaxHours, double MaxValue)
{
    public const double Left = 48;
    public const double Right = 20;
    public const double Top = 10;
    public const double Bottom = 24;

    /// <summary>The layout for <paramref name="chart"/>; a chart whose values are all 0 or less gets a y axis to 1.</summary>
    public static ChartLayout For(SeriesChart chart, Size size)
    {
        ArgumentNullException.ThrowIfNull(chart);
        return new(size.Width, size.Height, chart.MaxHours, chart.MaxValue > 0 ? chart.MaxValue : 1);
    }

    public double PlotWidth => Width - Left - Right;

    public double PlotHeight => Height - Top - Bottom;

    public double X(double hours) => Left + (PlotWidth * hours / MaxHours);

    public double Y(double value) => Top + (PlotHeight * (1 - (value / MaxValue)));

    public Point At(ChartPoint point) => new(X(point.Hours), Y(point.Value));

    /// <summary>The dot nearest <paramref name="pointer"/>, if no more than <paramref name="radius"/> away.</summary>
    public ChartPoint? Nearest(IEnumerable<ChartPoint> points, Point pointer, double radius)
    {
        var layout = this;
        return HitTest.Nearest(points, layout.At, pointer, radius);
    }
}
