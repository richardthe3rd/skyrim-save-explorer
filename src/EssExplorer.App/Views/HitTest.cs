using Avalonia;

namespace EssExplorer.App.Views;

/// <summary>Finding what the pointer is over on a drawn control.</summary>
internal static class HitTest
{
    /// <summary>
    /// The item drawn nearest <paramref name="pointer"/>, if it is no more than <paramref name="radius"/>
    /// away; the first of equally near items.
    /// </summary>
    public static T? Nearest<T>(IEnumerable<T> items, Func<T, Point> drawnAt, Point pointer, double radius)
        where T : class
    {
        T? best = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var item in items)
        {
            var distance = Point.Distance(drawnAt(item), pointer);
            if (distance <= radius && distance < bestDistance)
            {
                best = item;
                bestDistance = distance;
            }
        }

        return best;
    }
}
