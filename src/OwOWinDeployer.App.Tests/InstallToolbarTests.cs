using System.Runtime.CompilerServices;
using System.Windows.Input;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.ViewModels;
using OwOWinDeployer.App.ViewModels.Deploy;
using OwOWinDeployer.App.Views.Deploy;
using OwOWinDeployer.Core;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Models;
using Xunit;

namespace OwOWinDeployer.App.Tests;

/// <summary>The menus above the software list. Reads the real catalog.</summary>
[Collection("Language")]
public class InstallToolbarTests
{
    private static readonly string CatalogDir = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "catalog"));

    private static InstallCenterViewModel Page()
    {
        var vm = new InstallCenterViewModel(new AppSettings { UsageLevel = "full" }, _ => { });
        vm.Initialize(CatalogLoader.Load(Path.Combine(CatalogDir, "catalog.json")), CatalogDir, loadIcons: false);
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

    private static InstallCenterViewModel SamplePage(AppSettings settings, Action<AppSettings>? save = null)
    {
        var vm = new InstallCenterViewModel(settings, save ?? (_ => { }));
        vm.Initialize(new Catalog
        {
            Items =
            [
                new() { Id = "scanner", Name = "Scanner", Category = "system" },
                new() { Id = "chat", Name = "Chat", Category = "office", Featured = true },
                new() { Id = "browser", Name = "Browser", Category = "browser" },
                new() { Id = "python", Name = "Python", Category = "dev" },
            ],
        }, CatalogDir, loadIcons: false);
        vm.IsLoading = false;
        return vm;
    }

    [Fact]
    public void Selection_SplitsActionsAndCountsFeaturedOnlyOnce()
    {
        using var vm = SamplePage(new AppSettings { InstallListView = true });
        var chatRows = vm.Rows.OfType<SoftwareLine>().Where(row => row.Item.Id == "chat").ToArray();
        Assert.Equal(2, chatRows.Length);
        var chat = chatRows[0].Item;
        Assert.Same(chat, chatRows[1].Item);
        chat.Installed = true;
        chat.HasUpdate = true;
        chatRows[1].Item.IsSelected = true;
        var scanner = vm.Groups.SelectMany(group => group.Items).Single(i => i.Id == "scanner");
        scanner.IsSelected = true;
        var (installs, updates) = vm.GetSelectedActions();
        Assert.Same(scanner.Model, Assert.Single(installs));
        Assert.Same(chat.Model, Assert.Single(updates));
        Assert.Equal(2, vm.SelectedCount);
        Assert.Equal(InstallCenterViewModel.ActionLabel(1, 1), vm.StartLabel);
        scanner.Installed = true;
        chat.HasUpdate = false;
        vm.RefreshUpdateState();
        Assert.False(vm.StartCommand.CanExecute(null));
        Assert.Equal(Localizer.T("install.startUpToDate"), vm.StartHint);
    }

    [Fact]
    public void Collapse_PersistsAndSearchTemporarilyExpandsTheGroups()
    {
        var settings = new AppSettings { InstallListView = true };
        var saves = 0;
        using var vm = SamplePage(settings, _ => saves++);
        Assert.Equal(new[] { "featured", "office", "browser", "system" }, vm.VisibleCategories.Select(g => g.Key));
        vm.Rows.OfType<SoftwareLine>().First().Item.IsSelected = true;
        var office = vm.VisibleCategories.Single(g => g.Key == "office");
        office.IsExpanded = false;
        Assert.Contains("office", settings.InstallCollapsedCategories);
        Assert.Equal(1, office.SelectedCount);
        Assert.Single(vm.GetSelectedActions().Installs);
        using var reopened = SamplePage(settings);
        Assert.False(reopened.VisibleCategories.Single(g => g.Key == "office").IsExpanded);

        vm.SearchText = "chat";
        Assert.True(office.IsExpanded);
        vm.CollapseCategoriesCommand.Execute(null);
        Assert.False(office.IsExpanded);
        Assert.Equal(2, saves); // The tick and the persistent collapse.
        vm.SearchText = "";
        Assert.False(office.IsExpanded);
        Assert.True(vm.VisibleCategories[0].IsExpanded);
        vm.ExpandCategoriesCommand.Execute(null);
        Assert.Empty(settings.InstallCollapsedCategories);
    }

    [Fact]
    public void CategoryJump_ShowsAndExpandsTheTargetEvenWhenSearchHidesIt()
    {
        using var vm = SamplePage(new AppSettings());
        var category = vm.CategoryFilters.Single(f => f.Key == "office");
        vm.VisibleCategories.Single(g => g.Key == category.Key).IsExpanded = false;
        category.IsChecked = false;
        vm.SearchText = "scanner";

        var group = Assert.IsType<CategoryGroupViewModel>(vm.RevealCategory(category));
        Assert.True(category.IsChecked);
        Assert.True(group.IsExpanded);
        Assert.Contains(group, vm.Rows);
        Assert.Empty(vm.SearchText);
    }

    [Fact]
    public void EmptySearch_RevealsTheCountedMatchesAndClearsTheFilters()
    {
        using var vm = SamplePage(new AppSettings());
        vm.AddProfileIfNew("my-tools");
        Assert.Equal(new[] { "my-tools" }, vm.VisibleProfiles);
        vm.SearchText = "python";
        Assert.True(vm.IsEmpty);
        Assert.Equal(1, vm.HiddenSearchMatchCount);
        vm.PeekSearchMatchesCommand.Execute(null);
        Assert.False(vm.IsEmpty);
        Assert.False(vm.HasHiddenSearchMatches);
        Assert.Equal("dev", Assert.Single(vm.VisibleCategories).Key);
        vm.IsFilterInstalled = true;
        Assert.True(vm.IsEmpty);
        vm.ClearSearchFiltersCommand.Execute(null);
        Assert.False(vm.IsEmpty);
        Assert.False(vm.HasSearchText);
        Assert.False(vm.IsFiltering);
        Assert.DoesNotContain(vm.VisibleCategories, g => g.Key == "dev");
    }

    [Fact]
    public void KeyboardNavigation_CanAddressRowsThatHaveNoContainersYet()
    {
        using var vm = SamplePage(new AppSettings());
        var items = vm.Groups.SelectMany(g => g.Items).Take(2).ToArray();
        object[] rows = [vm.VisibleCategories[0], new CardRow(items), new CardRow(items[..1]), vm.VisibleCategories[1], new SoftwareLine(items[1])];
        Assert.Equal((2, 0), InstallCenterView.NavigationTarget(rows, 1, 1, Key.Tab, false)!.Value);
        Assert.Equal((1, 1), InstallCenterView.NavigationTarget(rows, 2, 0, Key.Tab, true)!.Value);
        Assert.Equal((2, 0), InstallCenterView.NavigationTarget(rows, 1, 1, Key.Down, false)!.Value);
        Assert.Equal((4, 0), InstallCenterView.NavigationTarget(rows, 2, 0, Key.Down, false)!.Value);
        Assert.Equal((3, 0), InstallCenterView.NavigationTarget(rows, 2, 0, Key.Tab, false)!.Value);
        Assert.Null(InstallCenterView.NavigationTarget(rows, 4, 0, Key.Tab, false));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(792, 3)]
    [InlineData(793, 4)]
    public void TileCount_UsesTheMeasuredList(double width, int expected)
        => Assert.Equal(expected, InstallCenterView.ColumnsFor(width));

    [Fact]
    public void UpdatePreview_ListsAtMostTenNames()
    {
        var items = Enumerable.Range(1, 12).Select(n => new CatalogItem { Name = $"App-{n:00}" }).ToArray();
        var text = MainViewModel.SoftwarePreview(items);
        Assert.Contains("App-10", text);
        Assert.DoesNotContain("App-11", text);
        Assert.EndsWith(Localizer.Format("install.previewMore", 2), text);
    }

    [Theory]
    [InlineData("manual", true)]
    [InlineData("winget", false)]
    public void InstallCards_BadgeOnlyManualDownloads(string method, bool expected)
    {
        using var tile = new AppItemViewModel(new CatalogItem { Install = new InstallSpec { Method = method } });
        Assert.Equal(expected, tile.HasMethodBadge);
    }

    private static string Here([CallerFilePath] string path = "") => path;
}
