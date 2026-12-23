using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Pets;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>A picture of a pet as a file, for notifications.</summary>
public static class PetPortrait
{
    private const int Side = 192;

    /// <summary>Null when it cannot be written; the notification then shows the icon of the app.</summary>
    public static string? File(PetDesign design)
    {
        try
        {
            var picture = new PetPreview { Design = design, Width = Side, Height = Side };
            picture.Measure(new Size(Side, Side));
            picture.Arrange(new Rect(0, 0, Side, Side));
            picture.UpdateLayout();
            var pixels = new RenderTargetBitmap(Side, Side, 96, 96, PixelFormats.Pbgra32);
            pixels.Render(picture);
            var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(pixels) } };
            Directory.CreateDirectory(AppPaths.IconCache);
            var file = Path.Combine(AppPaths.IconCache, $"pet-{design.Id}.png");   // the id is checked, so it is safe in a name
            using var stream = System.IO.File.Create(file);
            png.Save(stream);
            return file;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
