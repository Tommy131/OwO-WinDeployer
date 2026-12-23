using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using OwOWinDeployer.App.Services.Pets;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>Something to eat or drink, drawn for this app in a square of 48 units.</summary>
public sealed class SnackPicture : Viewbox
{
    public const double Unit = 48;
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(Snack?), typeof(SnackPicture), new PropertyMetadata(null, (d, _) => ((SnackPicture)d).Build()));

    private readonly record struct Piece(string Path, string? Fill, string? Edge, double Width);
    private static readonly Dictionary<Snack, Piece[]> Drawings = new()
    {
        [Snack.Seeds] = new Piece[]
        {
            new("M 16,8 C 24,15 25,29 16,38 C 7,29 8,15 16,8 Z", "#4A4038", "#FFFFFF", 2.5), new("M 16,13 L 16,33 M 12.5,17 L 12.5,29 M 19.5,17 L 19.5,29", null, "#D9CDBE", 1.6),
            new("M 33,12 C 41,19 42,33 33,42 C 24,33 25,19 33,12 Z", "#4A4038", "#FFFFFF", 2.5), new("M 33,17 L 33,37 M 29.5,21 L 29.5,33 M 36.5,21 L 36.5,33", null, "#D9CDBE", 1.6),
        },
        [Snack.Berry] = new Piece[]
        {
            new("M 24,44 C 12,37 6,27 8,19 C 10,12 18,11 24,15 C 30,11 38,12 40,19 C 42,27 36,37 24,44 Z", "#E8384F", "#FFFFFF", 2.5),
            new("M 16,22 L 16,24.5 M 24,21 L 24,23.5 M 32,22 L 32,24.5 M 19.5,29 L 19.5,31.5 M 28.5,29 L 28.5,31.5 M 24,35.5 L 24,38", null, "#FFE08A", 2.2),
            new("M 24,16 C 19,17 14,16 12,12 C 17,12 19,11 21,8 C 22,6 23,5 24,3 C 25,5 26,6 27,8 C 29,11 31,12 36,12 C 34,16 29,17 24,16 Z", "#4FA83D", "#FFFFFF", 1.8),
        },
        [Snack.Fish] = new Piece[]
        {
            new("M 5,25 C 11,13 25,12 34,22 L 43,14 C 42,21 42,29 43,36 L 34,28 C 25,38 11,37 5,25 Z", "#8FB4CC", "#FFFFFF", 2.5),
            new("M 17,17 C 20,22 20,28 17,33", null, "#5F87A3", 2), new("M 24,21 L 27,23 M 24,26 L 27,28 M 30,23 L 32,25", null, "#5F87A3", 1.8), new("M 10,23.5 A 1.9,1.9 0 1 1 13.8,23.5 A 1.9,1.9 0 1 1 10,23.5 Z", "#243743", null, 0),
        },
        [Snack.Greens] = new Piece[]
        {
            new("M 21,40 C 15,34 14,27 17,22 C 6,24 4,15 9,10 C 14,5 21,8 22,15 Z", "#5DB548", "#FFFFFF", 2.2), new("M 27,40 C 33,34 34,27 31,22 C 42,24 44,15 39,10 C 34,5 27,8 26,15 Z", "#5DB548", "#FFFFFF", 2.2),
            new("M 24,24 C 14,20 14,6 24,4 C 34,6 34,20 24,24 Z", "#79CB5E", "#FFFFFF", 2.2), new("M 24,9 L 24,30 M 13,13 L 20,26 M 35,13 L 28,26", null, "#E9F7DF", 1.8),
            new("M 17,27 C 20,25 28,25 31,27 C 34,34 31,44 24,44 C 17,44 14,34 17,27 Z", "#F2F8EA", "#B9D8A6", 1.6),
        },
        [Snack.Cookie] = new Piece[]
        {
            new("M 24,5 A 19,19 0 1 0 43,24 C 39,25 36,22 37,18 C 32,19 28,15 30,10 C 27,10 25,8 24,5 Z", "#D9A05B", "#FFFFFF", 2.5),
            new("M 15,16 A 2.6,2.6 0 1 1 20.2,16 A 2.6,2.6 0 1 1 15,16 Z M 24,24 A 2.8,2.8 0 1 1 29.6,24 A 2.8,2.8 0 1 1 24,24 Z M 13,29 A 2.6,2.6 0 1 1 18.2,29 A 2.6,2.6 0 1 1 13,29 Z M 25,35 A 2.3,2.3 0 1 1 29.6,35 A 2.3,2.3 0 1 1 25,35 Z", "#6B4226", null, 0),
        },
        [Snack.Water] = new Piece[]
        {
            new("M 11,8 L 37,8 L 34,42 C 33.8,43.5 33,44 32,44 L 16,44 C 15,44 14.2,43.5 14,42 Z", "#D8EEFB", "#FFFFFF", 2.5),
            new("M 12.6,19 C 17,16 21,22 25,19 C 29,16 32,20 35.4,18 L 33.4,41 C 33.3,42 32.6,42.4 32,42.4 L 16,42.4 C 15.4,42.4 14.7,42 14.6,41 Z", "#58B4E8", null, 0), new("M 17.5,24 L 18.6,36", null, "#D8EEFB", 2.4),
            new("M 11,8 L 37,8", null, "#A9CFE6", 2),
        },
    };

    public SnackPicture() => IsHitTestVisible = false;

    public Snack? Kind { get => (Snack?)GetValue(KindProperty); set => SetValue(KindProperty, value); }

    private void Build()
    {
        if (Kind is not { } kind) { Child = null; return; }
        var picture = new Canvas { Width = Unit, Height = Unit };
        foreach (var (path, fill, edge, width) in Drawings[kind])
            picture.Children.Add(new Path { Data = Geometry.Parse(path), Fill = Colour(fill), Stroke = Colour(edge), StrokeThickness = width, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round });
        Child = picture;
        static Brush? Colour(string? hex) => hex == null ? null : new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    }
}
