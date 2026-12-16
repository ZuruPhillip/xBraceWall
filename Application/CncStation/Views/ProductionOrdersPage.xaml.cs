using Microsoft.EntityFrameworkCore;
using ProductionManager;
using ProductionManager.Entities;
using ProductionManager.Services;
using Station.Security;
using System.Windows;
using System.Windows.Controls;

namespace CncStation.Views;

public partial class ProductionOrdersPage : Page
{
    private readonly IDbContextFactory<ProductionDbContext> _factory;
    private readonly IProductionOrderService _service;
    private readonly IProductionActor _actor;
    private sealed record Header(ProductionOrder Order, string Project);
    private sealed record Detail(ProductionOrderItem Item, string Wall, int Version);

    public ProductionOrdersPage(IDbContextFactory<ProductionDbContext> factory, IProductionOrderService service, IProductionActor actor)
    {
        InitializeComponent();
        (_factory, _service, _actor) = (factory, service, actor);
        Statuses.ItemsSource = Enum.GetNames<OrderStatus>().Prepend("全部");
        Sources.ItemsSource = Enum.GetNames<ProductionOrderSource>().Prepend("全部");
        Statuses.SelectedIndex = Sources.SelectedIndex = 0;
        Loaded += Refresh_Click;
    }

    private async Task RefreshAsync()
    {
        await _actor.RequireAsync(Permission.Walls);
        await using var db = await _factory.CreateDbContextAsync();
        var text = Search.Text.Trim();
        var query = from o in db.Orders.AsNoTracking() join p in db.Projects on o.ProjectId equals p.Id
                    where o.ProductionLineId == _actor.LineId && (p.Code.Contains(text) || o.OrderNo.Contains(text))
                    select new { o, p.Code };
        if (Enum.TryParse<OrderStatus>(Statuses.SelectedItem as string, out var status)) query = query.Where(r => r.o.Status == status);
        if (Enum.TryParse<ProductionOrderSource>(Sources.SelectedItem as string, out var source)) query = query.Where(r => r.o.SourceType == source);
        Orders.ItemsSource = await query.OrderByDescending(r => r.o.Id).Select(r => new Header(r.o, r.Code)).ToListAsync();
    }

    private async void SelectOrder(object sender, SelectionChangedEventArgs e)
    {
        Items.ItemsSource = null;
        if (Orders.SelectedItem is not Header row) return;
        await RunAsync(async () =>
        {
            await _actor.RequireAsync(Permission.Walls);
            await using var db = await _factory.CreateDbContextAsync();
            var details = await (from i in db.OrderItems join v in db.WallVersions on i.WallVersionId equals v.Id
                where i.ProductionOrderId == row.Order.Id orderby i.SortOrder select new Detail(i,v.Wall.WallCode,v.VersionNo)).ToListAsync();
            if (Orders.SelectedItem == row) Items.ItemsSource = details;
        });
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RunAsync(RefreshAsync);
    private async void ReleaseOrder(object sender, RoutedEventArgs e)
    {
        if (Orders.SelectedItem is Header row) await ChangeAsync(_service.ReleaseAsync, row.Order.Id);
    }
    private async void ReleaseItem(object sender, RoutedEventArgs e)
    {
        if (Items.SelectedItem is Detail row) await ChangeAsync(_service.ReleaseItemAsync, row.Item.Id);
    }
    private async void CancelOrder(object sender, RoutedEventArgs e)
    {
        if (Orders.SelectedItem is Header row && MessageBox.Show($"取消 {row.Order.OrderNo}？", "生产任务", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            await ChangeAsync(_service.CancelAsync, row.Order.Id);
    }
    private Task ChangeAsync(Func<long,CancellationToken,Task> change, long id) =>
        RunAsync(async () => { await change(id, default); await RefreshAsync(); });
    private static async Task RunAsync(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) { MessageBox.Show(ex.GetBaseException().Message, "生产任务"); }
    }
}
