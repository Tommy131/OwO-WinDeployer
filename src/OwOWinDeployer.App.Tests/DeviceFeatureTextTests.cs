using OwOWinDeployer.App.ViewModels.Link;
using OwOWinDeployer.Core.I18n;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed class DeviceFeatureTextTests
{
    [Fact]
    public void EverySwitchOnMyDevicesHasItsText()
    {
        Assert.NotEmpty(MyDevicesViewModel.SwitchFeatures);
        Assert.All(MyDevicesViewModel.SwitchFeatures, feature =>
        {
            var key = $"devices.feature.{feature}";
            Assert.NotEqual(key, Localizer.T(key));
        });
    }
}
