using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OwOWinDeployer.App.Services.Software;

/// <summary>Loads pictures that are only shown small. Decoded at their own size, the icons of the whole catalog take
/// about 100 MB, although none is shown larger than 56 units.</summary>
public static class SmallImage
{
    /// <summary>Enough pixels for the largest icon on a screen at 225 %.</summary>
    public const int IconSide = 128;

    /// <summary>The picture (frozen), its longer side at most <paramref name="side"/> pixels; smaller ones stay as they
    /// are. Null when it cannot be read. Safe to call on a background thread.</summary>
    public static ImageSource? Load(string path, int side = IconSide)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);      // read at once, so that the file is not locked
            // Only the header is read here.
            var own = BitmapDecoder.Create(new MemoryStream(bytes), BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            // One side is enough: the other follows in proportion.
            if (Math.Max(own.PixelWidth, own.PixelHeight) > side)
                if (own.PixelWidth >= own.PixelHeight) bmp.DecodePixelWidth = side; else bmp.DecodePixelHeight = side;
            bmp.StreamSource = new MemoryStream(bytes);
            bmp.EndInit();
            bmp.StreamSource = null;
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }
}
