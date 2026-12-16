using Microsoft.EntityFrameworkCore;
using ProductionManager.Contracts;
using ProductionManager.Entities;
using Station.Security;

namespace ProductionManager.Services;

public interface IProductionOrderService
{
    Task<long> CreateAsync(ProductionOrderDto order, CancellationToken cancellationToken);
    Task ReleaseAsync(long orderId, CancellationToken cancellationToken);
    Task ReleaseItemAsync(long itemId, CancellationToken cancellationToken);
    Task CancelAsync(long orderId, CancellationToken cancellationToken);
}

public sealed class ProductionOrderService(IDbContextFactory<ProductionDbContext> factory,
    ProductionSchemaGuard guard, IProductionActor actor) : IProductionOrderService
{
    public async Task<long> CreateAsync(ProductionOrderDto order, CancellationToken ct)
    {
        guard.EnsureAvailable();
        var user = await actor.RequireAsync(Permission.EditWall);
        if (order.ProductionLineId != actor.LineId) throw new InvalidOperationException("生产线与工站不一致。");
        return await ProductionTransaction.RunAsync(factory, async db => (await StoreAsync(db, order, user, ct)).Id);
    }

    internal static async Task<ProductionOrder> StoreAsync(ProductionDbContext db, ProductionOrderDto input,
        string user, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        if (!Enum.IsDefined(input.SourceType) || input.Items.Count == 0 || input.Items.Any(i => i.Quantity != 1)
            || input.PlannedEndTime < input.PlannedStartTime)
            throw new ArgumentException("任务单数据无效。");
        if (input.SourceType == ProductionOrderSource.Manual && (input.SourceSystem != null || input.ExternalOrderId != null))
            throw new ArgumentException("手动任务不应指定 MES 标识。");
        if (input.ImportBatchId is long batchId && !await db.ImportBatches.AnyAsync(b => b.Id == batchId && b.ProjectId == input.ProjectId, ct))
            throw new ArgumentException("导入批次与项目不匹配。");
        ProductionOrder? order = null;
        var existingItems = new Dictionary<long,ProductionOrderItem>();
        if (input.SourceType == ProductionOrderSource.Mes)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(input.SourceSystem);
            ArgumentException.ThrowIfNullOrWhiteSpace(input.ExternalOrderId);
            order = await db.Orders.SingleOrDefaultAsync(o => o.SourceSystem == input.SourceSystem &&
                o.ExternalOrderId == input.ExternalOrderId, ct);
            if (order != null)
            {
                if (order.ExternalRevision == input.ExternalRevision) return order;
                if (order.Status != OrderStatus.Draft || order.ProjectId != input.ProjectId ||
                    order.ProductionLineId != input.ProductionLineId)
                    throw new InvalidOperationException("任务已下发或项目已改变，无法覆盖外部版本。");
                existingItems = await db.OrderItems.Where(i => i.ProductionOrderId == order.Id)
                    .ToDictionaryAsync(i => i.WallVersionId, ct);
                if (existingItems.Values.Any(i => i.Status != OrderStatus.Draft))
                    throw new InvalidOperationException("已有明细进入生产，无法覆盖外部版本。");
                var desired = input.Items.Select(i => i.WallVersionId).ToHashSet();
                foreach (var obsolete in existingItems.Values.Where(i => !desired.Contains(i.WallVersionId)))
                {
                    if (db.Database.IsMySql())
                        await db.Database.ExecuteSqlInterpolatedAsync(
                            $"UPDATE cnc_wall SET production_order_item_id=NULL WHERE production_order_item_id={obsolete.Id}", ct);
                    db.OrderItems.Remove(obsolete);
                }
                // Clear the external keys before a revision swaps two item identifiers.
                foreach (var retained in existingItems.Values.Where(i => desired.Contains(i.WallVersionId)))
                    retained.ExternalItemId = null;
                await db.SaveChangesAsync(ct);
            }
        }
        else if (input.ImportBatchId.HasValue)
            order = await db.Orders.SingleOrDefaultAsync(o => o.ImportBatchId == input.ImportBatchId, ct);

        if (order == null)
        {
            var prefix = "MO" + now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
            var last = await db.Orders.Where(o => o.OrderNo.StartsWith(prefix)).OrderByDescending(o => o.OrderNo)
                .Select(o => o.OrderNo).FirstOrDefaultAsync(ct);
            var sequence = last == null ? 1 : int.Parse(last[prefix.Length..]) + 1;
            if (sequence > 999999) throw new InvalidOperationException("当日任务单号已用尽。");
            order = new ProductionOrder { OrderNo = prefix + sequence.ToString("D6"), CreatedAt = now,
                ProjectId = input.ProjectId, ProductionLineId = input.ProductionLineId, CreatedBy = user,
                SourceType = input.SourceType, ImportBatchId = input.ImportBatchId, SourceSystem = input.SourceSystem,
                ExternalOrderId = input.ExternalOrderId };
            db.Orders.Add(order);
        }
        order.Priority = input.Priority;
        order.ExternalOrderNo = input.ExternalOrderNo;
        order.ExternalRevision = input.ExternalRevision;
        order.ReceivedAt = input.SourceType == ProductionOrderSource.Mes ? now : null;
        order.PlannedStartTime = input.PlannedStartTime;
        order.PlannedEndTime = input.PlannedEndTime;
        order.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        var ids = input.Items.Select(i => i.WallVersionId).ToArray();
        if (await db.WallVersions.CountAsync(v => ids.Contains(v.Id) && v.Wall.ProjectId == input.ProjectId, ct) != ids.Length)
            throw new ArgumentException("任务明细重复或墙体版本不属于此项目。");
        foreach (var item in input.Items)
        {
            if (!existingItems.TryGetValue(item.WallVersionId, out var entity))
            {
                entity = new ProductionOrderItem { ProductionOrderId = order.Id, WallVersionId = item.WallVersionId,
                    Quantity = 1, CreatedAt = now };
                db.OrderItems.Add(entity);
            }
            entity.SortOrder = item.SortOrder;
            entity.UpdatedAt = now;
            entity.ExternalItemId = item.ExternalItemId;
            entity.ExternalProductId = item.ExternalProductId;
        }
        await db.SaveChangesAsync(ct);
        if (input.SourceType == ProductionOrderSource.Mes && db.Database.IsMySql())
            foreach (var wallId in await db.WallVersions.Where(v => ids.Contains(v.Id)).Select(v => v.WallId).Distinct().ToListAsync(ct))
                await CncWallProjection.ApplyAsync(db, wallId);
        return order;
    }

    public Task ReleaseAsync(long orderId, CancellationToken ct) => ChangeAsync(orderId, null, false, ct);
    public Task ReleaseItemAsync(long itemId, CancellationToken ct) => ChangeAsync(null, itemId, false, ct);
    public Task CancelAsync(long orderId, CancellationToken ct) => ChangeAsync(orderId, null, true, ct);

    private async Task ChangeAsync(long? orderId, long? itemId, bool cancel, CancellationToken ct)
    {
        guard.EnsureAvailable();
        var user = await actor.RequireAsync(Permission.AuditWall);
        await ProductionTransaction.RunAsync(factory, async db =>
        {
            var items = await (from i in db.OrderItems join o in db.Orders on i.ProductionOrderId equals o.Id
                where o.ProductionLineId == actor.LineId && (itemId == null ? o.Id == orderId : i.Id == itemId)
                select i).OrderBy(i => i.Id).ToListAsync(ct);
            if (items.Count == 0) throw new InvalidOperationException("找不到本线任务。");
            foreach (var item in items)
            {
                var version = await db.WallVersions.Include(v => v.Wall).SingleAsync(v => v.Id == item.WallVersionId, ct);
                if (cancel)
                {
                    if (item.Status == OrderStatus.Cancelled) continue;
                    if (version.Wall.ReleasedVersionId == version.Id)
                    {
                        await WallReleaseService.CancelAsync(db, version.Id, WallVersionStatus.Pending);
                        version.Wall.ReleasedVersionId = null;
                        await CncWallProjection.ApplyAsync(db, version.WallId);
                    }
                    item.Status = OrderStatus.Cancelled;
                    item.UpdatedAt = DateTime.UtcNow;
                }
                else if (item.Status == OrderStatus.Draft)
                    await WallReleaseService.PublishAsync(db, version, user);
                else if (item.Status == OrderStatus.Cancelled) throw new InvalidOperationException("任务已取消。");
            }
            await RefreshAsync(db, items[0].ProductionOrderId);
            return true;
        });
    }

    internal static async Task RefreshAsync(ProductionDbContext db, long orderId)
    {
        await db.SaveChangesAsync();
        var states = await db.OrderItems.Where(i => i.ProductionOrderId == orderId).Select(i => i.Status).ToListAsync();
        var order = await db.Orders.SingleAsync(o => o.Id == orderId);
        var active = states.Where(s => s != OrderStatus.Cancelled).ToArray();
        order.Status = active.Length == 0 ? OrderStatus.Cancelled : active.All(s => s == OrderStatus.Completed)
            ? OrderStatus.Completed : active.Any(s => s is OrderStatus.InProgress or OrderStatus.Completed)
            ? OrderStatus.InProgress : active.All(s => s == OrderStatus.Released) ? OrderStatus.Released
            : active.Any(s => s == OrderStatus.Released) ? OrderStatus.PartiallyReleased : OrderStatus.Draft;
        order.UpdatedAt = DateTime.UtcNow;
        if (order.Status is OrderStatus.InProgress or OrderStatus.Completed) order.ActualStartTime ??= order.UpdatedAt;
        if (order.Status == OrderStatus.Completed) order.ActualEndTime ??= order.UpdatedAt;
    }
}
