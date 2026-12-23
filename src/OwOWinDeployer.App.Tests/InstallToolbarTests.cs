using System.Runtime.CompilerServices;
using OwOWinDeployer.App.ViewModels.Deploy;
using OwOWinDeployer.Core;
using Xunit;

namespace OwOWinDeployer.App.Tests;

/// <summary>The menus above the software list. Reads the real catalog.</summary>
[Collection("Language")]
public class InstallToolbarTests
{
    private static readonly string CatalogDir = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "catalog"));

    private static InstallCenterViewModel Page()
    {
        var vm = new InstallCenterViewModel();
        vm.SetLevel(OwOWinDeployer.App.Services.Infra.UsageLevel.Full);
        vm.Initialize(CatalogLoader.Load(Path.Combine(CatalogDir, "catalog.json")), CatalogDir);
        return vm;
    }

    [Fact]
    public void FilterLabel_SaysWhatIsHidden_AndResetShowsAllAgain()
    {
        var vm = Page();
        var plain = vm.FilterLabel;
        Assert.False(vm.IsFiltering);
        Assert.False(vm.ResetFilterCommand.CanExecute(null));

        vm.IsFilterInstalled = true;
        vm.CategoryFilters[0].IsChecked = false;
        Assert.True(vm.IsFiltering);
        Assert.Contains($"{vm.CategoryFilters.Count - 1}/{vm.CategoryFilters.Count}", vm.FilterLabel);

        vm.ResetFilterCommand.Execute(null);
        Assert.Equal(plain, vm.FilterLabel);
        Assert.True(vm.IsFilterAll);
        Assert.All(vm.CategoryFilters, f => Assert.True(f.IsChecked));
    }

    /// <summary>A menu has no chosen entry, so the same preset must work again after the ticks were changed.</summary>
    [Fact]
    public void Preset_CanBeAppliedTwice_AndUndone()
    {
        var vm = Page();
        vm.ApplyProfileCommand.Execute("dev");
        var ticked = vm.SelectedCount;
        Assert.True(ticked > 0);

        vm.InvertCommand.Execute(null);
        Assert.NotEqual(ticked, vm.SelectedCount);
        vm.RestoreCommand.Execute(null);
        Assert.Equal(ticked, vm.SelectedCount);

        vm.SelectAllCommand.Execute(null);
        vm.ApplyProfileCommand.Execute("dev");
        Assert.Equal(ticked, vm.SelectedCount);
    }

    private static string Here([CallerFilePath] string path = "") => path;
}
