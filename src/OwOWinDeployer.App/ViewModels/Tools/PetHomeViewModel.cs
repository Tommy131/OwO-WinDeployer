using System.Windows;
using System.Windows.Media;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Tools;

/// <summary>One decoration in the album: a picture when it is there, a grey shape and what to do for it when it is not.</summary>
/// <param name="Steps">How far it is, for what is counted.</param>
public sealed record HomePieceRow(string Name, string How, string Steps, bool IsHad, bool IsNew, ImageSource Picture)
{
    public bool HasSteps => Steps.Length > 0;
    public string Spoken => string.Join(", ", new[] { Name, Localizer.T(IsNew ? "pets.home.new" : IsHad ? "pets.home.had" : "pets.home.missing"), How, Steps }.Where(t => t.Length > 0));
}

/// <summary>The decorations of one pet.</summary>
public sealed class PetHomeViewModel
{
    public PetHomeViewModel(PetDesign pet, PetCare care, ICollection<string> seen, bool dark, Color grey)
    {
        var name = care.DisplayName(pet);
        var home = care.Household.Pets.GetValueOrDefault(pet.Id)?.Home;
        var had = home?.Had ?? new();
        var pieces = care.HomePieces(pet.Id);
        Title = Localizer.Format("pets.home.album", name);
        HomeText = PetHomes.TitleOf(pet.Id);
        CountText = CountOf(care, pet.Id);
        Rows = pieces.OrderBy(p => had.TryGetValue(p.Key, out var since) ? since : DateOnly.MaxValue).Select(p =>
        {
            var isHad = had.ContainsKey(p.Key);
            var steps = PetHomes.Progress(home, p);
            var counted = !isHad && p.Need > 1;
            return new HomePieceRow(PetHomes.NameOf(pet.Id, p.Key), How(pet.Id, p, isHad, !isHad && steps >= p.Need, care), counted && steps < p.Need ? $"{steps} / {p.Need}" : "",
                isHad, isHad && !seen.Contains(SeenKey(pet.Id, p.Key)), Picture(pet, p.Key, isHad, dark, grey));
        }).ToList();
    }

    public string Title { get; }
    public string HomeText { get; }
    public string CountText { get; }
    public IReadOnlyList<HomePieceRow> Rows { get; }

    public static string SeenKey(string pet, string piece) => pet + "/" + piece;

    public static string CountOf(PetCare care, string pet)
    {
        var pieces = care.HomePieces(pet);
        var had = care.Household.Pets.GetValueOrDefault(pet)?.Home?.Had;
        return Localizer.Format("pets.home.count", pieces.Count(p => had?.ContainsKey(p.Key) == true), pieces.Count);
    }

    private static string How(string pet, HomePiece piece, bool isHad, bool waits, PetCare care)
    {
        if (waits) return Localizer.T("pets.home.waiting");
        switch (piece.From)
        {
            case HomeSource.Days: return piece.Need == 1 ? Localizer.T("pets.home.how.day") : Localizer.Format("pets.home.how.days", piece.Need);
            case HomeSource.Friend: return Localizer.Format(isHad ? "pets.home.how.friend" : "pets.home.how.friendNext", care.DisplayName(PetLibrary.Get(piece.Counts)), piece.Need);
            case HomeSource.Trip when !isHad: return Localizer.T("pets.home.how.trip");
            default: return Localizer.Format($"pets.home.{PetHomes.HomeOf(pet)}.{piece.Key}.how", piece.Need);
        }
    }

    private static ImageSource Picture(PetDesign pet, string key, bool isHad, bool dark, Color grey)
    {
        var drawing = PetHomeArt.Of(pet.Id).DrawPiece(pet, key, dark);
        if (!isHad)
        {
            var shape = new DrawingBrush(drawing) { Stretch = Stretch.None };
            var fill = new SolidColorBrush(Color.FromArgb(105, grey.R, grey.G, grey.B));
            drawing = new DrawingGroup { OpacityMask = shape, Children = { new GeometryDrawing(fill, null, new RectangleGeometry(drawing.Bounds)) } };
        }
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }
}
