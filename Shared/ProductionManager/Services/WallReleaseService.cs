using Microsoft.EntityFrameworkCore;
using ProductionManager.Entities;
using Station.Security;

namespace ProductionManager.Services;

public interface IWallReleaseService
{
    Task ReleaseAsync(long versionId);
    Task WithdrawAsync(long versionId);
    Task InitializeLegacyAsync(long versionId, ProcessTaskStatus? cncStatus);
}

public sealed class WallReleaseService(IDbContextFactory<ProductionDbContext> factory,
    ProductionSchemaGuard guard, IProductionActor actor) : IWallReleaseService
{
    public async Task ReleaseAsync(long versionId)
    {
        guard.EnsureAvailable();
        var user = await actor.RequireAsync(Permission.AuditWall);
        await ProductionTransaction.RunAsync(factory, async db =>
        {
            var version = await db.WallVersions.Include(v => v.Wall).SingleAsync(v => v.Id == versionId);
            await PublishAsync(db, version, user);
            return true;
        });
    }

    internal static async Task PublishAsync(ProductionDbContext db, WallVersion version, string user, bool projectCnc = true)
    {
        var wall = version.Wall;
        if (wall.CurrentVersionId != version.Id) throw new InvalidOperationException("仅能发布当前最新版本。");
        if (version.NeedsSliceGeneration)
            throw new InvalidOperationException(Station.Localization.LocalizationService.Instance["Manual_SlicesRequired"]);
        if (wall.ReleasedVersionId == version.Id) return;
        // A pending edit can temporarily have zero slices. Do not treat it as ready for machining.
        if (db.Database.IsMySql() && db.Database.GetDbConnection().Database == "Dcw_Dev" &&
            await db.Database.SqlQueryRaw<int>(
                "SELECT 1 AS Value FROM schema_migration_history WHERE module_name = 'pending_wall_edit_1'").AnyAsync() &&
            await db.Database.SqlQuery<int>(
                $"SELECT 1 AS Value FROM wall_version WHERE id = {version.Id} AND needs_slice_generation <> 0").AnyAsync())
            throw new InvalidOperationException("该墙体尚需生成切片，请使用支持此编辑版本的客户端处理后再下发。");
        if (wall.ReleasedVersionId is long previous)
            await CancelAsync(db, previous, WallVersionStatus.Superseded);

        var item = await db.OrderItems.SingleAsync(i => i.WallVersionId == version.Id);
        if (item.Status == OrderStatus.Cancelled) throw new InvalidOperationException("任务已取消。");
        item.Status = OrderStatus.Released;
        item.UpdatedAt = DateTime.UtcNow;
        await ProductionOrderService.RefreshAsync(db, item.ProductionOrderId);
        version.Status = WallVersionStatus.Released;
        version.AuditedAt = DateTime.UtcNow;
        version.AuditedBy = user;
        wall.ReleasedVersionId = version.Id;
        var route = await db.ProcessSteps.Where(s => s.Line == ProcessLine.Wall).OrderBy(s => s.Sequence).ToListAsync();
        var tasks = await db.ProcessTasks.Where(t => t.WallVersionId == version.Id).ToDictionaryAsync(t => t.ProcessCode);
        foreach (var step in route)
        {
            if (!tasks.TryGetValue(step.Code, out var task))
            {
                task = new ProcessTask { OrderItemId = item.Id, WallVersionId = version.Id, ProcessCode = step.Code, CreatedAt = DateTime.UtcNow };
                db.ProcessTasks.Add(task);
            }
            var ready = version.SliceCount == 0 && step == route[0];
            task.Status = ready ? ProcessTaskStatus.Ready : ProcessTaskStatus.NotReached;
            task.ReadyAt = ready ? DateTime.UtcNow : null;
        }
        if (projectCnc) await CncWallProjection.ApplyAsync(db, wall.Id);
    }

    public async Task WithdrawAsync(long versionId)
    {
        guard.EnsureAvailable();
        await actor.RequireAsync(Permission.AuditWall);
        await ProductionTransaction.RunAsync(factory, async db =>
        {
            var wall = await db.Walls.SingleAsync(w => w.ReleasedVersionId == versionId);
            await CancelAsync(db, versionId, WallVersionStatus.Pending);
            wall.ReleasedVersionId = null;
            await CncWallProjection.ApplyAsync(db, wall.Id);
            return true;
        });
    }

    internal static async Task CancelAsync(ProductionDbContext db, long id, WallVersionStatus status)
    {
        var tasks = db.ProcessTasks.Where(t => t.WallVersionId == id);
        if (await db.WallSlices.AnyAsync(s => s.WallVersionId == id && s.Status != SliceStatus.Pending) ||
            await tasks.AnyAsync(t => t.StartedAt != null || t.Status == ProcessTaskStatus.Completed))
            throw new InvalidOperationException("该墙体版本已投入生产。");
        var version = await db.WallVersions.SingleAsync(v => v.Id == id);
        var item = await db.OrderItems.SingleAsync(i => i.WallVersionId == id);
        item.Status = status == WallVersionStatus.Superseded ? OrderStatus.Cancelled : OrderStatus.Draft;
        item.UpdatedAt = DateTime.UtcNow;
        await ProductionOrderService.RefreshAsync(db, item.ProductionOrderId);
        version.Status = status;
        await tasks.ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, ProcessTaskStatus.Cancelled));
    }

    public async Task InitializeLegacyAsync(long versionId, ProcessTaskStatus? cncStatus)
    {
        guard.EnsureAvailable();
        var user = await actor.RequireAsync(Permission.AuditWall);
        await actor.RequireAsync(Permission.Control);
        await ProductionTransaction.RunAsync(factory, async db =>
        {
            await InitializeLegacyAsync(db, versionId, cncStatus, user, actor.StationName);
            return true;
        });
    }

    internal static async Task InitializeLegacyAsync(ProductionDbContext db, long versionId, ProcessTaskStatus? cncStatus,
        string user, string stationName)
    {
        var v = await db.WallVersions.Include(x => x.Wall).Include(x => x.Slices).SingleAsync(x => x.Id == versionId);
        if (v.Wall.IsLegacy) return;
        if (v.VersionNo != 1 || v.Wall.CurrentVersionId != v.Id || v.Status != WallVersionStatus.Pending)
            throw new InvalidOperationException("历史墙体与现有生产记录冲突。");
        v.Wall.IsLegacy = true;
        if (!cncStatus.HasValue) return;
        await PublishAsync(db, v, user, projectCnc: false);
        await db.SaveChangesAsync();
        var now = DateTime.UtcNow;
        var batch = new MouldBatch { BatchCode = $"LEGACY-{v.Id}", MouldCode = "LEGACY", CreatedBy = user, CreatedAt = now };
        db.MouldBatches.Add(batch);
        await db.SaveChangesAsync();
        int index = 0;
        foreach (var slice in v.Slices.OrderBy(s => s.Id))
        {
            slice.Status = SliceStatus.Cut;
            db.MouldBatchSlices.Add(new() { MouldBatchId = batch.Id, WallSliceId = slice.Id, PositionIndex = index++ });
        }
        foreach (var step in await db.ProcessSteps.Where(s => s.Line == ProcessLine.Aac).ToListAsync())
            db.ProcessTasks.Add(new() { ProcessCode = step.Code, MouldBatchId = batch.Id,
                Status = ProcessTaskStatus.Completed, CreatedAt = now, CompletedAt = now, Operator = user, StationName = stationName });
        foreach (var task in await db.ProcessTasks.Where(t => t.WallVersionId == v.Id).ToListAsync())
        {
            task.Status = task.ProcessCode switch {
                ProcessCode.Splice or ProcessCode.Flip => ProcessTaskStatus.Completed,
                ProcessCode.Cnc => cncStatus.Value,
                _ => cncStatus == ProcessTaskStatus.Completed ? ProcessTaskStatus.Ready : ProcessTaskStatus.NotReached };
            if (task.Status == ProcessTaskStatus.Ready) task.ReadyAt = now;
            if (task.Status == ProcessTaskStatus.Completed) task.CompletedAt = now;
            if (task.Status == ProcessTaskStatus.InProgress)
            {
                task.StartedAt = now;
                task.StationName = stationName;
                task.Operator = user;
            }
        }
    }
}
