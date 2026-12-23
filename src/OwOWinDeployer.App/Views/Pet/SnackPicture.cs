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
        [Snack.Meat] = new Piece[]
        {
            new("M 8,20 C 10,10 24,7 33,11 C 42,15 44,27 37,33 C 30,39 17,40 11,34 C 7,30 7,25 8,20 Z", "#D8574F", "#FFFFFF", 2.5),
            new("M 13,21 C 17,15 27,13 34,17 M 13,28 C 19,23 29,22 37,26 M 18,34 C 22,31 28,31 32,32", null, "#F6C3B8", 2.4),
        },
        [Snack.Cricket] = new Piece[]
        {
            new("M 30,25 L 40,13 L 43,33 M 27,29 L 33,39 M 21,29 L 19,39 M 14,27 L 9,36", null, "#5E4426", 2.6),
            new("M 8,22 C 10,16 18,15 26,17 C 35,19 41,24 40,28 C 38,32 24,33 14,30 C 9,28 7,26 8,22 Z", "#9A7340", "#FFFFFF", 2.2),
            new("M 17,18 C 26,17 36,21 39,26 C 32,27 22,25 17,18 Z", "#7A5730", null, 0),
            new("M 10.6,21.5 A 1.9,1.9 0 1 1 14.4,21.5 A 1.9,1.9 0 1 1 10.6,21.5 Z", "#2A1D10", null, 0),
            new("M 10,17 C 8,10 13,6 19,5 M 13,16 C 14,10 20,9 25,9", null, "#5E4426", 1.6),
        },
        [Snack.Moth] = new Piece[]
        {
            new("M 23,20 C 14,6 3,9 5,18 C 6,25 15,28 23,26 Z", "#CDB592", "#FFFFFF", 2.2),
            new("M 25,20 C 34,6 45,9 43,18 C 42,25 33,28 25,26 Z", "#CDB592", "#FFFFFF", 2.2),
            new("M 23,26 C 14,27 9,34 14,39 C 19,42 23,35 23.5,29 Z", "#B99A70", "#FFFFFF", 2),
            new("M 25,26 C 34,27 39,34 34,39 C 29,42 25,35 24.5,29 Z", "#B99A70", "#FFFFFF", 2),
            new("M 10,18 A 3,3 0 1 1 16,18 A 3,3 0 1 1 10,18 Z M 32,18 A 3,3 0 1 1 38,18 A 3,3 0 1 1 32,18 Z", "#7D5F3B", null, 0),
            new("M 11.8,18 A 1.2,1.2 0 1 1 14.2,18 A 1.2,1.2 0 1 1 11.8,18 Z M 33.8,18 A 1.2,1.2 0 1 1 36.2,18 A 1.2,1.2 0 1 1 33.8,18 Z", "#F2E6D2", null, 0),
            new("M 24,15 C 27,15 27,34 24,37 C 21,34 21,15 24,15 Z", "#6F5434", "#FFFFFF", 1.4),
            new("M 23,15 C 21,10 18,8 15,8 M 25,15 C 27,10 30,8 33,8", null, "#6F5434", 1.7),
        },
        [Snack.Mealworm] = new Piece[]
        {
            new("M 8,31 C 9,19 18,22 23,26 C 28,30 34,29 35,20", null, "#FFFFFF", 13),
            new("M 8,31 C 9,19 18,22 23,26 C 28,30 34,29 35,20", null, "#DDA548", 9),
            new("M 9,24 L 14,28 M 15,20.5 L 16.5,27 M 22,22 L 19.5,28 M 27.5,24.5 L 26,31 M 31,22.5 L 35,28", null, "#B47C2B", 1.7),
            new("M 30.4,18 A 4.6,4.6 0 1 1 39.6,18 A 4.6,4.6 0 1 1 30.4,18 Z", "#A86C22", null, 0),
            new("M 32.6,17 A 1,1 0 1 1 34.6,17 A 1,1 0 1 1 32.6,17 Z M 36,17 A 1,1 0 1 1 38,17 A 1,1 0 1 1 36,17 Z", "#2A1D10", null, 0),
        },
        [Snack.Millet] = new Piece[]
        {
            new("M 24,22 C 25,32 23,38 19,45", null, "#A58A3C", 3),
            new("M 19.8,8 A 4.2,4.2 0 1 1 28.2,8 A 4.2,4.2 0 1 1 19.8,8 Z", "#F3D36F", "#C99A2E", 1),
            new("M 14,13 A 4,4 0 1 1 22,13 A 4,4 0 1 1 14,13 Z", "#E9C04E", "#C99A2E", 1),
            new("M 26,13 A 4,4 0 1 1 34,13 A 4,4 0 1 1 26,13 Z", "#F3D36F", "#C99A2E", 1),
            new("M 19.6,16 A 4.4,4.4 0 1 1 28.4,16 A 4.4,4.4 0 1 1 19.6,16 Z", "#E9C04E", "#C99A2E", 1),
            new("M 12.8,21 A 4.2,4.2 0 1 1 21.2,21 A 4.2,4.2 0 1 1 12.8,21 Z", "#F3D36F", "#C99A2E", 1),
            new("M 26.8,21 A 4.2,4.2 0 1 1 35.2,21 A 4.2,4.2 0 1 1 26.8,21 Z", "#E9C04E", "#C99A2E", 1),
            new("M 19.4,24 A 4.6,4.6 0 1 1 28.6,24 A 4.6,4.6 0 1 1 19.4,24 Z", "#F3D36F", "#C99A2E", 1),
            new("M 14.5,29 A 4,4 0 1 1 22.5,29 A 4,4 0 1 1 14.5,29 Z", "#E9C04E", "#C99A2E", 1),
            new("M 25.5,29 A 4,4 0 1 1 33.5,29 A 4,4 0 1 1 25.5,29 Z", "#F3D36F", "#C99A2E", 1),
            new("M 19.8,32 A 4.2,4.2 0 1 1 28.2,32 A 4.2,4.2 0 1 1 19.8,32 Z", "#E9C04E", "#C99A2E", 1),
            new("M 22,38 C 28,33 35,33 39,36 C 34,40 27,41 21,41 Z", "#7DB24A", "#FFFFFF", 1.6),
        },
        [Snack.Carrot] = new Piece[]
        {
            new("M 31,17 C 29,9 33,5 37,4 C 37,8 37,10 36,12 C 39,9 43,10 45,12 C 42,17 37,19 32,18 Z", "#58AE43", "#FFFFFF", 1.8),
            new("M 34,16 C 38,21 34,28 26,34 C 19,39 10,44 6,43 C 5,38 11,29 17,22 C 23,15 30,12 34,16 Z", "#F08A35", "#FFFFFF", 2.5),
            new("M 25,18 L 29,23 M 19,25 L 22,28 M 24,31 L 26,33 M 14,32 L 17,35", null, "#C9661B", 2),
        },
        [Snack.Apple] = new Piece[]
        {
            new("M 24,15 C 32,9 43,14 41,27 C 39,38 31,45 24,41 C 17,45 9,38 7,27 C 5,14 16,9 24,15 Z", "#E0453F", "#FFFFFF", 2.5),
            new("M 24,16 C 23,11 24,8 27,5", null, "#6B4A2A", 2.8),
            new("M 27,10 C 31,4 38,5 40,8 C 36,12 31,13 27,10 Z", "#63B24A", "#FFFFFF", 1.4),
            new("M 13,22 C 14,19 16,18 18,18", null, "#FFC9C2", 2.8),
        },
        [Snack.Broccoli] = new Piece[]
        {
            new("M 19,26 L 20,40 C 20,45 29,45 29,40 L 30,26 Z", "#A9CF7C", "#FFFFFF", 2.2),
            new("M 24,33 L 24,41 M 21,29 L 17,25 M 28,29 L 32,25", null, "#8DB960", 2),
            new("M 11,28 C 4,27 4,18 10,17 C 9,10 17,7 21,10 C 24,4 34,6 34,12 C 41,11 45,19 40,23 C 41,29 34,31 30,28 C 26,32 21,31 19,28 C 17,31 13,31 11,28 Z", "#4E9E42", "#FFFFFF", 2.4),
            new("M 11.5,21 A 1.5,1.5 0 1 1 14.5,21 A 1.5,1.5 0 1 1 11.5,21 Z M 17.5,16 A 1.5,1.5 0 1 1 20.5,16 A 1.5,1.5 0 1 1 17.5,16 Z M 24.5,12 A 1.5,1.5 0 1 1 27.5,12 A 1.5,1.5 0 1 1 24.5,12 Z M 29.5,18 A 1.5,1.5 0 1 1 32.5,18 A 1.5,1.5 0 1 1 29.5,18 Z M 34.5,20 A 1.5,1.5 0 1 1 37.5,20 A 1.5,1.5 0 1 1 34.5,20 Z M 22.5,22 A 1.5,1.5 0 1 1 25.5,22 A 1.5,1.5 0 1 1 22.5,22 Z M 15.5,25 A 1.5,1.5 0 1 1 18.5,25 A 1.5,1.5 0 1 1 15.5,25 Z M 29.5,25 A 1.5,1.5 0 1 1 32.5,25 A 1.5,1.5 0 1 1 29.5,25 Z", "#8CCB77", null, 0),
        },
        [Snack.Corn] = new Piece[]
        {
            new("M 24,5 C 33,8 35,25 30,38 C 27,43 21,43 18,38 C 13,25 15,8 24,5 Z", "#F6CB3F", "#FFFFFF", 2.4),
            new("M 20,10 L 20,38 M 24,7 L 24,40 M 28,10 L 28,38 M 17,15 L 31,15 M 16,21 L 32,21 M 16,27 L 32,27 M 17,33 L 31,33", null, "#D99E1E", 1.5),
            new("M 23,44 C 10,43 6,31 11,19 C 17,24 21,33 23,44 Z", "#6FB74E", "#FFFFFF", 2),
            new("M 25,44 C 38,43 42,31 37,19 C 31,24 27,33 25,44 Z", "#5DA540", "#FFFFFF", 2),
        },
        [Snack.Nut] = new Piece[]
        {
            new("M 24,5 C 32,5 35,12 32,19 C 31,22 32,24 34,28 C 38,37 32,44 24,44 C 16,44 10,37 14,28 C 16,24 17,22 16,19 C 13,12 16,5 24,5 Z", "#D8A868", "#FFFFFF", 2.5),
            new("M 20,11 L 20,17 M 27,10 L 27,17 M 19,27 L 18,37 M 24,24 L 24,39 M 30,28 L 30,37 M 20,31.5 L 28,31.5", null, "#A87637", 1.8),
        },
        [Snack.Chicken] = new Piece[]
        {
            new("M 29,30 L 38,39", null, "#FFFFFF", 9),
            new("M 29,30 L 38,39", null, "#F3E6CF", 5.5),
            new("M 34.6,41.5 A 3.4,3.4 0 1 1 41.4,41.5 A 3.4,3.4 0 1 1 34.6,41.5 Z M 38.1,38 A 3.4,3.4 0 1 1 44.9,38 A 3.4,3.4 0 1 1 38.1,38 Z", "#F3E6CF", "#FFFFFF", 1.4),
            new("M 9,12 C 16,4 30,7 34,17 C 37,26 33,33 27,34 C 16,36 6,28 6,20 C 6,17 7,14 9,12 Z", "#DE9A4F", "#FFFFFF", 2.5),
            new("M 13,16 C 17,11 23,11 27,14", null, "#F6C98B", 2.8),
            new("M 15,27 C 19,30 24,31 28,29", null, "#B87430", 2),
        },
        [Snack.Shrimp] = new Piece[]
        {
            new("M 36,34 L 45,36 L 41,41 L 44,46 L 34,42 Z", "#E8694D", "#FFFFFF", 1.8),
            new("M 37,37 C 26,44 8,40 7,25 C 6,12 20,5 32,11 C 36,13 37,18 33,20 C 28,17 19,17 19,25 C 19,32 30,32 37,37 Z", "#F58E70", "#FFFFFF", 2.5),
            new("M 11,17 L 20,21 M 8,26 L 19,26 M 12,35 L 20,29.5 M 22,40 L 24,32 M 20,9 L 24,18", null, "#D65F43", 1.9),
            new("M 28.5,14.6 A 1.5,1.5 0 1 1 31.5,14.6 A 1.5,1.5 0 1 1 28.5,14.6 Z", "#3A1F18", null, 0),
            new("M 33,12 C 38,8 42,9 45,12 M 32,11 C 35,6 39,4 43,5", null, "#E8694D", 1.6),
        },
        [Snack.Can] = new Piece[]
        {
            new("M 7,20 L 7,36 C 7,42 41,42 41,36 L 41,20 Z", "#4C8FC4", "#FFFFFF", 2.4),
            new("M 7,25 C 12,30 36,30 41,25 L 41,34 C 36,39 12,39 7,34 Z", "#F6D36B", null, 0),
            new("M 15,32.5 C 18,28.5 25,28.5 29,31.8 L 33,29 L 33,36 L 29,33.4 C 25,36.5 18,36.5 15,32.5 Z", "#3E6F9B", null, 0),
            new("M 7,19 C 7,12 41,12 41,19 C 41,26 7,26 7,19 Z", "#D7DEE4", "#FFFFFF", 2),
            new("M 11,19 C 11,14.5 37,14.5 37,19 C 37,23.5 11,23.5 11,19 Z", "#C9785C", null, 0),
            new("M 15,18.5 C 18,16.5 22,18.5 25,17 M 23,20.5 C 27,19 31,20 33,18.5", null, "#E6A48C", 1.8),
        },
        [Snack.CatGrass] = new Piece[]
        {
            new("M 23,30 C 21,20 17,12 9,8 C 15,17 17,24 18,31 Z", "#6DBB4C", "#FFFFFF", 1.6),
            new("M 25,30 C 27,20 31,12 40,8 C 34,17 31,24 30,31 Z", "#6DBB4C", "#FFFFFF", 1.6),
            new("M 21,31 C 20,18 21,9 24,3 C 27,9 28,18 27,31 Z", "#86CE62", "#FFFFFF", 1.6),
            new("M 17,31 C 14,25 10,21 5,20 C 9,25 11,28 12,32 Z M 31,31 C 34,25 38,21 43,20 C 39,25 37,28 36,32 Z", "#57A33B", "#FFFFFF", 1.4),
            new("M 9,29 L 39,29 L 36,44 C 35.7,45 35,45.5 34,45.5 L 14,45.5 C 13,45.5 12.3,45 12,44 Z", "#E2A06B", "#FFFFFF", 2.4),
            new("M 10,34 L 38,34", null, "#C47F48", 2),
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
