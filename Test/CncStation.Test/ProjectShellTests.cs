using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ProductionManager.Services;
using Station.Security;
using Station.Wpf.Bim;
using Station.Wpf.ProjectManagement;
using Station.Wpf.ViewModels;
using Station.Wpf.Views;
using System.Windows.Controls;
using Xunit;

namespace CncStation.Test;

public class ProjectShellTests
{
    private sealed class Row : ICheckableRow { public PageCheck Check { get; } = new(); }

    [Fact]
    public async Task CheckAllOnlyAffectsTheVisiblePage()
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var grid = new DataGrid();
                var checks = new PageChecks(grid);
                var column = Assert.IsType<DataGridTemplateColumn>(grid.Columns[0]);
                var header = Assert.IsType<CheckBox>(column.Header);
                var first = Enumerable.Range(0, 20).Select(_ => new Row()).ToArray();
                var last = Enumerable.Range(0, 3).Select(_ => new Row()).ToArray();
                checks.Reset(first);
                var cell = (CheckBox)column.CellTemplate.LoadContent();
                cell.DataContext = first[0];
                cell.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                cell.SetCurrentValue(CheckBox.IsCheckedProperty, true);
                cell.GetBindingExpression(CheckBox.IsCheckedProperty)!.UpdateSource();
                Assert.True(first[0].Check.Value);
                Assert.Null(header.IsChecked);
                header.RaiseEvent(new System.Windows.RoutedEventArgs(CheckBox.ClickEvent));
                Assert.All(first, row => Assert.True(row.Check.Value));
                Assert.True(header.IsChecked);
                checks.Reset(last);
                Assert.False(header.IsChecked);
                Assert.All(last, row => Assert.False(row.Check.Value));
                header.RaiseEvent(new System.Windows.RoutedEventArgs(CheckBox.ClickEvent));
                header.RaiseEvent(new System.Windows.RoutedEventArgs(CheckBox.ClickEvent));
                Assert.All(last, row => Assert.False(row.Check.Value));
                checks.Reset(first);
                Assert.All(first, row => Assert.False(row.Check.Value));
                checks.Reset([]);
                Assert.False(header.IsEnabled);
                result.SetResult();
            }
            catch (Exception ex) { result.SetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await result.Task;
    }

    [Fact]
    public async Task ProjectShellUsesWorkstationNavigationWithoutOpc()
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var services = new ServiceCollection();
                services.AddProjectManagement();
                services.AddSingleton<PageRegistry>();
                services.AddSingleton<WorkstationSession>();
                services.AddSingleton(new BimWallReader(null!, null!));
                services.AddSingleton(sp => new MainPageViewModel(sp, NullLogger<MainPageViewModel>.Instance,
                    sp.GetRequiredService<WorkstationSession>(), sp.GetRequiredService<PageRegistry>()));
                services.AddTransient(sp => new ProjectWallsPage(sp.GetRequiredService<BimWallList>(), null!, null!,
                    sp.GetRequiredService<WorkstationSession>()));
                services.AddTransient(_ => new ProductionOrdersPage(null!, null!, null!));
                using var provider = services.BuildServiceProvider();
                var session = provider.GetRequiredService<WorkstationSession>();
                session.Start(new(1, "viewer", "Viewer", WorkstationRole.ReadOnly, 1, false));
                var tabs = provider.GetRequiredService<MainPageViewModel>();
                using var shell = new MainViewModel(tabs, NullLogger<MainViewModel>.Instance, null, session,
                    provider.GetRequiredService<PageRegistry>());
                var workspace = new MainPage(tabs);
                var window = new ProjectWindow(shell, workspace, session);
                try
                {
                    Assert.False(shell.HasOpcStatus);
                    Assert.Equal(3, ((HandyControl.Controls.SideMenu)window.FindName("NavigationMenu")).Items.Count);
                    Assert.NotNull(workspace.HeaderActions);
                    Assert.Equal(nameof(ProjectWallsPage), Assert.Single(tabs.Tabs).PageKey);
                    tabs.AddOrActivateTab(nameof(ProductionOrdersPage));
                    var orders = provider.GetRequiredService<ProductionOrdersPage>();
                    Assert.Equal(nameof(ProductionOrdersPage), tabs.SelectedTab!.PageKey);
                    Assert.False(((Button)orders.FindName("ItemNextButton")).IsEnabled);
                    foreach (var name in new[] { "Orders", "Items" })
                        Assert.IsType<CheckBox>(((DataGrid)orders.FindName(name)).Columns[0].Header);
                    foreach (var name in new[] { "OrderSize", "ItemSize" })
                    {
                        var size = (ComboBox)orders.FindName(name);
                        Assert.Equal(20, size.SelectedItem);
                        Assert.Equal(new[] { 10, 20, 50, 100 }, size.Items.Cast<int>());
                    }
                    var walls = provider.GetRequiredService<BimWallList>();
                    var grid = (DataGrid)walls.FindName("Rows");
                    Assert.IsNotType<CheckBox>(grid.Columns[0].Header);
                    _ = new StationWorkPage(walls, showChecks: true);
                    Assert.IsType<CheckBox>(grid.Columns[0].Header);
                    walls.UseProjectMode();
                    Assert.Single(grid.Columns.Where(c => c.Header is CheckBox));
                    Assert.All(grid.ContextMenu.Items.Cast<MenuItem>(), item => Assert.IsType<TextBlock>(item.Icon));
                    var toolbar = (WrapPanel)walls.FindName("ProjectToolbar");
                    Assert.Contains((Button)walls.FindName("ConvertButton"), toolbar.Children.Cast<Button>());
                    Assert.Same(walls.FindResource("PrimaryButtonStyle"), ((Button)walls.FindName("SearchButton")).Style);
                    Assert.Equal(System.Windows.Visibility.Visible, ((Button)walls.FindName("ResetButton")).Visibility);
                    window.Measure(new System.Windows.Size(1280, 791));
                    window.Arrange(new System.Windows.Rect(0, 0, 1280, 791));
                }
                finally { window.Close(); }
                result.SetResult();
            }
            catch (Exception ex) { result.SetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await result.Task;
    }
}


