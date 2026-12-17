using Microsoft.EntityFrameworkCore;
using ProductionManager;
using ProductionManager.Entities;
using ProductionManager.Services;
using Station.Security;
using System.Windows;
using System.Windows.Controls;

namespace Station.Wpf.ProjectManagement;

public partial class ProductionOrdersPage : Page
{
    private readonly IDbContextFactory<ProductionDbContext> _factory;
    private readonly IProductionOrderService _service;
    private readonly IProductionActor _actor;
    private readonly PageChecks orderChecks, itemChecks;
    private sealed record Header(ProductionOrder Order, string Project) : ICheckableRow { public PageCheck Check { get; } = new(); }
    private sealed record Detail(ProductionOrderItem Item, string Wall, int Version) : ICheckableRow { public PageCheck Check { get; } = new(); }

    public ProductionOrdersPage(IDbContextFactory<ProductionDbContext> factory, IProductionOrderService service, IProductionActor actor)
    {
        InitializeComponent();
        (_factory, _service, _actor) = (factory, service, actor);
        Statuses.ItemsSource = Enum.GetNames<OrderStatus>().Prepend("全部");
        Sources.ItemsSource = Enum.GetNames<ProductionOrderSource>().Prepend("全部");
        Statuses.SelectedIndex = Sources.SelectedIndex = 0;
        OrderPrev.IsEnabled = OrderNext.IsEnabled = ItemPrev.IsEnabled = ItemNextButton.IsEnabled = false;
        DetailNumber.Text = "0 / 0";
        ItemCount.Text = "共 0 条记录";
        orderChecks = new(Orders);
        itemChecks = new(Items);
        OrderSize.ItemsSource = ItemSize.ItemsSource = new[] { 10, 20, 50, 100 };
        OrderSize.SelectedItem = ItemSize.SelectedItem = 20;
        OrderFirst.IsEnabled = OrderLast.IsEnabled = ItemFirst.IsEnabled = ItemLast.IsEnabled = false;
        Loaded += Refresh_Click;
    }

    private int page=1, pages=1, detailPage=1, detailPages=1;
    private async void Previous(object s,RoutedEventArgs e){page=Math.Max(1,page-1);await RunAsync(RefreshAsync);}
    private async void Next(object s,RoutedEventArgs e){page=Math.Min(pages,page+1);await RunAsync(RefreshAsync);}
    private async void ItemPrevious(object s,RoutedEventArgs e){detailPage=Math.Max(1,detailPage-1);await LoadItems();}
    private async void ItemNext(object s,RoutedEventArgs e){detailPage=Math.Min(detailPages,detailPage+1);await LoadItems();}
    private int orderRequest, itemRequest;
    private async void SizeChangedHandler(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        if (sender == OrderSize) { page = 1; await RunAsync(RefreshAsync); }
        else { detailPage = 1; await LoadItems(); }
    }
    private async void Boundary(object sender, RoutedEventArgs e)
    {
        if (sender == OrderFirst || sender == OrderLast) { page = sender == OrderFirst ? 1 : pages; await RunAsync(RefreshAsync); }
        else { detailPage = sender == ItemFirst ? 1 : detailPages; await LoadItems(); }
    }
    private async void History(object s,RoutedEventArgs e)
    {
        var checkedRows = Items.Items.OfType<Detail>().Where(r => r.Check.Value).ToList();
        if (checkedRows.Count > 1) { MessageBox.Show("请选择一条明细查看修正历史。"); return; }
        var d = checkedRows.SingleOrDefault() ?? Items.SelectedItem as Detail;
        if (d == null) return;
        await RunAsync(async()=>{
            await _actor.RequireAsync(Permission.Walls);
            await using var db=await _factory.CreateDbContextAsync();
            int cursor = int.MaxValue;
            while (true)
            {
                await _actor.RequireAsync(Permission.Walls);
                var rows = await db.Revisions.Where(r => r.ProductionOrderItemId == d.Item.Id && r.RevisionNo < cursor)
                    .OrderByDescending(r => r.RevisionNo)
                    .Select(r => new { r.RevisionNo, r.CreatedAt, r.StationId, r.OperatorId, r.Reason }).Take(21).ToListAsync();
                var pageRows = rows.Take(20).ToList();
                var message = pageRows.Count == 0 ? "暂无现场修正" : string.Join("\n", pageRows.Select(r =>
                    $"R{r.RevisionNo}  {r.CreatedAt:u}  工站 {r.StationId}  用户 {r.OperatorId}  {r.Reason}"));
                if (rows.Count <= 20) { MessageBox.Show(message, "修正历史"); break; }
                if (MessageBox.Show(message + "\n\n继续查看更早的修正？", "修正历史", MessageBoxButton.YesNo) != MessageBoxResult.Yes) break;
                cursor = pageRows[^1].RevisionNo;
            }
        });
    }
    private async Task RefreshAsync()
    {
        var request = ++orderRequest;
        var size = (int)OrderSize.SelectedItem;
        orderChecks.Reset([]);
        Orders.ItemsSource = null;
        OrderFirst.IsEnabled = OrderPrev.IsEnabled = OrderNext.IsEnabled = OrderLast.IsEnabled = false;
        await _actor.RequireAsync(Permission.Walls);
        await using var db = await _factory.CreateDbContextAsync();
        var text = Search.Text.Trim();
        var query = from o in db.Orders.AsNoTracking() join p in db.Projects on o.ProjectId equals p.Id
                    where o.ProductionLineId == _actor.LineId && (p.Code.StartsWith(text) || o.OrderNo.StartsWith(text))
                    select new { o, p.Code };
        if (Enum.TryParse<OrderStatus>(Statuses.SelectedItem as string, out var status)) query = query.Where(r => r.o.Status == status);
        if (Enum.TryParse<ProductionOrderSource>(Sources.SelectedItem as string, out var source)) query = query.Where(r => r.o.SourceType == source);
        var count = await query.CountAsync();
        if (request != orderRequest) return;
        pages = Math.Max(1, (count + size - 1) / size);
        page = Math.Clamp(page, 1, pages);
        OrderCount.Text = $"共 {count} 条记录";
        PageNumber.Text = count == 0 ? "0 / 0" : $"{page} / {pages}";
        OrderFirst.IsEnabled = OrderPrev.IsEnabled = page > 1;
        OrderLast.IsEnabled = OrderNext.IsEnabled = page < pages;
        var rows = await query.OrderByDescending(r => r.o.Id).Skip((page-1)*size).Take(size).Select(r => new Header(r.o, r.Code)).ToListAsync();
        if (request != orderRequest) return;
        Orders.ItemsSource = rows;
        orderChecks.Reset(rows);
    }

    private async void SelectOrder(object sender, SelectionChangedEventArgs e)
    {detailPage=1;await LoadItems();}
    private async Task LoadItems()
    {
        var request = ++itemRequest;
        var size = (int)ItemSize.SelectedItem;
        itemChecks.Reset([]);
        Items.ItemsSource = null;
        ItemFirst.IsEnabled = ItemLast.IsEnabled = ItemPrev.IsEnabled = ItemNextButton.IsEnabled = false;
        DetailNumber.Text = "0 / 0";
        ItemCount.Text = "共 0 条记录";
        if (Orders.SelectedItem is not Header row) return;
        await RunAsync(async () =>
        {
            await _actor.RequireAsync(Permission.Walls);
            await using var db = await _factory.CreateDbContextAsync();
            var count = await db.OrderItems.CountAsync(i=>i.ProductionOrderId==row.Order.Id);
            if (request != itemRequest || !ReferenceEquals(Orders.SelectedItem, row)) return;
            detailPages=Math.Max(1,(count+size-1)/size);
            ItemCount.Text = $"共 {count} 条记录";
            detailPage=Math.Clamp(detailPage,1,detailPages);DetailNumber.Text=count == 0 ? "0 / 0" : $"{detailPage} / {detailPages}";
            ItemFirst.IsEnabled = ItemPrev.IsEnabled = detailPage > 1;
            ItemLast.IsEnabled = ItemNextButton.IsEnabled = detailPage < detailPages;
            var details = await (from i in db.OrderItems join v in db.WallVersions on i.WallVersionId equals v.Id
                where i.ProductionOrderId == row.Order.Id orderby i.SortOrder,i.Id select new Detail(i,v.Wall.WallCode,v.VersionNo)).Skip((detailPage-1)*size).Take(size).ToListAsync();
            if (request != itemRequest || !ReferenceEquals(Orders.SelectedItem, row)) return;
            Items.ItemsSource = details;
            itemChecks.Reset(details);
        });
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) {page=1;await RunAsync(RefreshAsync);}
    private long[] CheckedOrders() => Orders.Items.OfType<Header>().Where(r => r.Check.Value).Select(r => r.Order.Id).ToArray();
    private async void ReleaseOrder(object sender, RoutedEventArgs e) =>
        await ChangeAsync("下发整单", _service.ReleaseAsync, CheckedOrders());
    private async void ReleaseItem(object sender, RoutedEventArgs e) =>
        await ChangeAsync("下发所选墙体", _service.ReleaseItemAsync, Items.Items.OfType<Detail>().Where(r => r.Check.Value).Select(r => r.Item.Id).ToArray());
    private async void CancelOrder(object sender, RoutedEventArgs e) =>
        await ChangeAsync("取消任务单", _service.CancelAsync, CheckedOrders(), true);
    private async Task ChangeAsync(string title, Func<long,CancellationToken,Task> change, long[] ids, bool confirm = false)
    {
        if (ids.Length == 0) { MessageBox.Show("请先勾选要操作的记录。", title); return; }
        if ((confirm || ids.Length > 1) && MessageBox.Show($"确认对本页勾选的 {ids.Length} 条记录执行{title}？", title, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        IsEnabled = false;
        int completed = 0;
        try { foreach (var id in ids) { await change(id, default); completed++; } }
        catch (Exception ex) { MessageBox.Show($"已完成 {completed}/{ids.Length}，已停止。{ex.GetBaseException().Message}", title); }
        finally { try { await RunAsync(RefreshAsync); } finally { IsEnabled = true; } }
    }
    private static async Task RunAsync(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) { MessageBox.Show(ex.GetBaseException().Message, "生产任务"); }
    }
}
