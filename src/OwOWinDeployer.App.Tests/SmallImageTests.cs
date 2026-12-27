using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OwOWinDeployer.App.Services.Software;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class SmallImageTests
{
    [Theory]
    [InlineData(1024, 1024, 128, 128)]
    [InlineData(1024, 512, 128, 64)]
    [InlineData(512, 1024, 64, 128)]
    [InlineData(48, 32, 48, 32)]          // never made larger
    public void Pictures_AreDecodedNoLargerThanNeeded(int width, int height, int shownWidth, int shownHeight)
    {
        var file = Path.Combine(Path.GetTempPath(), $"owo-icon-{Guid.NewGuid():N}.png");
        try
        {
            var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, new byte[width * height * 4], width * 4)) } };
            using (var stream = File.Create(file)) png.Save(stream);
            var icon = Assert.IsAssignableFrom<BitmapSource>(SmallImage.Load(file));
            Assert.Equal((shownWidth, shownHeight), (icon.PixelWidth, icon.PixelHeight));
            Assert.True(icon.IsFrozen);
        }
        finally { File.Delete(file); }       // it is not locked
    }

    [Fact]
    public void WhatIsNoPicture_IsNoIcon()
    {
        var file = Path.GetTempFileName();
        try { File.WriteAllText(file, "not found"); Assert.Null(SmallImage.Load(file)); }
        finally { File.Delete(file); }
    }
}
