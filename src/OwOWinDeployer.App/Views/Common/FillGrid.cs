using System.Windows;
using System.Windows.Controls;

namespace OwOWinDeployer.App.Views.Common;

/// <summary>Lays out equal tiles that always fill the width: as many columns as fit, each as wide as the space allows, and
/// every tile of a row as high as the highest. Prefers a number of columns that leaves no gap in the last row.</summary>
public sealed class FillGrid : Panel
{
    public static readonly DependencyProperty MinTileProperty = Register(nameof(MinTile), 220.0);
    public static readonly DependencyProperty GapProperty = Register(nameof(Gap), 12.0);

    /// <summary>Below this width a tile gets a column less.</summary>
    public double MinTile { get => (double)GetValue(MinTileProperty); set => SetValue(MinTileProperty, value); }
    public double Gap { get => (double)GetValue(GapProperty); set => SetValue(GapProperty, value); }

    private static DependencyProperty Register(string name, double value)
        => DependencyProperty.Register(name, typeof(double), typeof(FillGrid), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static int Columns(double width, int count, double minTile, double gap)
    {
        if (count < 2 || double.IsInfinity(width)) return Math.Max(1, count);
        var fit = Math.Clamp((int)((width + gap) / (minTile + gap)), 1, count);
        // One or two columns less look better than a last row with a hole in it, but not a page of very wide tiles.
        for (var columns = fit; columns >= Math.Max(2, fit - 2); columns--)
            if (count % columns == 0) return columns;
        return fit;
    }

    private List<UIElement> Shown => InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed).ToList();

    protected override Size MeasureOverride(Size available)
    {
        var shown = Shown;
        if (shown.Count == 0) return new Size();
        var columns = Columns(available.Width, shown.Count, MinTile, Gap);
        var tile = double.IsInfinity(available.Width) ? MinTile : Math.Max(0, (available.Width - Gap * (columns - 1)) / columns);
        double height = 0;
        foreach (var row in shown.Chunk(columns))
        {
            foreach (var child in row) child.Measure(new Size(tile, double.PositiveInfinity));
            height += row.Max(c => c.DesiredSize.Height) + Gap;
        }
        return new Size(columns * tile + (columns - 1) * Gap, height - Gap);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var shown = Shown;
        if (shown.Count == 0) return final;
        var columns = Columns(final.Width, shown.Count, MinTile, Gap);
        var tile = (final.Width - Gap * (columns - 1)) / columns;
        double y = 0;
        foreach (var row in shown.Chunk(columns))
        {
            var height = row.Max(c => c.DesiredSize.Height);
            for (var i = 0; i < row.Length; i++) row[i].Arrange(new Rect(i * (tile + Gap), y, tile, height));
            y += height + Gap;
        }
        return final;
    }
}
