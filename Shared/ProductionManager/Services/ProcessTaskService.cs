using Microsoft.EntityFrameworkCore;
using ProductionManager.Entities;
using Station.Security;

namespace ProductionManager.Services;

public interface IProcessTaskService
{
    Task<List<ProcessTask>> ReadyAsync(bool includeClaimedByStation = false);
    Task<ProcessTask?> ForWallAsync(long versionId);
    Task<bool> ClaimAsync(long taskId);
    Task CompleteAsync(long taskId);
    Task ResetAsync(long taskId);
}

public sealed class ProcessTaskService(IDbContextFactory<ProductionDbContext> factory, ProductionSchemaGuard guard,
    IProductionActor actor) : IProcessTaskService
{
    private IQueryable<ProcessTask> Own(ProductionDbContext db) => db.ProcessTasks.Where(t =>
        t.ProcessCode == actor.Process && (t.StationId == null || t.StationId == actor.StationId)
        && (t.OrderItemId == null || db.OrderItems.Join(db.Orders, i => i.ProductionOrderId, o => o.Id,
            (i, o) => new { i.Id, o.ProductionLineId }).Any(i => i.Id == t.OrderItemId && i.ProductionLineId == actor.LineId))
        && (t.MouldBatchId == null || !db.MouldBatchSlices.Any(b => b.MouldBatchId == t.MouldBatchId
            && db.WallSlices.Any(s => s.Id == b.WallSliceId && db.OrderItems.Any(i => i.WallVersionId == s.WallVersionId &&
                db.Orders.Any(o => o.Id == i.ProductionOrderId && o.ProductionLineId != actor.LineId))))));

    private bool AcceptLegacyName => actor.Process == ProcessCode.Cnc && actor.StationName == CncStationIdentity.Name;

    public async Task<List<ProcessTask>> ReadyAsync(bool includeClaimedByStation = false)
    {
        guard.EnsureAvailable();
        await actor.RequireAsync(Permission.Control);
        await using var db = await factory.CreateDbContextAsync();
        return await Own(db).AsNoTracking().Where(t => t.Status == ProcessTaskStatus.Ready ||
                (includeClaimedByStation && t.Status == ProcessTaskStatus.InProgress &&
                (t.StationName == actor.StationName || (AcceptLegacyName && t.StationName == CncStationIdentity.LegacyName))))
            .OrderBy(t => t.ReadyAt).ThenBy(t => t.Id).ToListAsync();
    }

    public async Task<ProcessTask?> ForWallAsync(long versionId)
    {
        guard.EnsureAvailable();
        await actor.RequireAsync(Permission.Walls);
        await using var db = await factory.CreateDbContextAsync();
        return await Own(db).AsNoTracking().SingleOrDefaultAsync(t => t.WallVersionId == versionId);
    }

    public Task<bool> ClaimAsync(long taskId) => ProductionTransaction.RunAsync(factory, db => ClaimAsync(db, taskId));

    internal async Task<bool> ClaimAsync(ProductionDbContext db, long taskId)
    {
        guard.EnsureAvailable();
        var user = await actor.RequireAsync(Permission.Control);
        var count = await Own(db).Where(t => t.Id == taskId && t.Status == ProcessTaskStatus.Ready && (t.StationId == null || t.StationId == actor.StationId))
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, ProcessTaskStatus.InProgress)
                .SetProperty(t => t.OperatorId, actor.OperatorId).SetProperty(t => t.StationId, actor.StationId)
                .SetProperty(t => t.Operator, user).SetProperty(t => t.StationName, actor.StationName)
                .SetProperty(t => t.StartedAt, DateTime.UtcNow));
        if (count == 1)
        {
            var claimed = await db.ProcessTasks.SingleAsync(t => t.Id == taskId);
            if (claimed.OrderItemId is long itemId)
                claimed.EffectiveRevisionId = await db.OrderItems.Where(i => i.Id == itemId).Select(i => i.CurrentRevisionId).SingleAsync();
            await UpdateOrderAsync(db, claimed, false);
        }
        return count == 1;
    }

    public async Task ResetAsync(long taskId)
    {
        await using var db = await factory.CreateDbContextAsync();
        await ResetAsync(db, taskId);
    }

    internal async Task ResetAsync(ProductionDbContext db, long taskId)
    {
        guard.EnsureAvailable();
        await actor.RequireAsync(Permission.Control);
        if (await Own(db).AnyAsync(t => t.Id == taskId && t.Status == ProcessTaskStatus.Ready)) return;
        if (await Own(db).Where(t => t.Id == taskId && t.Status == ProcessTaskStatus.InProgress && !t.PhysicalReviewRequired && !t.LegacyReviewRequired && !db.Dispatches.Any(d=>d.ProcessTaskId==t.Id) &&
                (t.StationName == actor.StationName || (AcceptLegacyName && t.StationName == CncStationIdentity.LegacyName)))
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, ProcessTaskStatus.Ready).SetProperty(t => t.ReadyAt, DateTime.UtcNow)) != 1)
            throw new InvalidOperationException("仅可复位本工站已领取的任务。");
    }

    public Task CompleteAsync(long taskId) => ProductionTransaction.RunAsync(factory, async db =>
    {
        await CompleteAsync(db, taskId);
        return true;
    });

    internal async Task CompleteAsync(ProductionDbContext db, long taskId)
    {
        guard.EnsureAvailable();
        var user = await actor.RequireAsync(Permission.Control);
        var task = await Own(db).SingleAsync(t => t.Id == taskId);
        if (task.Status != ProcessTaskStatus.InProgress ||
            (task.StationId.HasValue ? task.StationId != actor.StationId : (task.StationName != actor.StationName && !(AcceptLegacyName && task.StationName == CncStationIdentity.LegacyName))))
            throw new InvalidOperationException("仅可完成本工站已领取的任务。");
        if (task.PhysicalReviewRequired || task.LegacyReviewRequired || await db.Dispatches.AnyAsync(d=>d.ProcessTaskId==taskId && (d.Status==DispatchStatus.Requested || d.Status==DispatchStatus.Unknown && d.VerifiedAt==null)))
            throw new InvalidOperationException("设备下发尚未核实，不能完成任务。");
        var lastDispatch = await db.Dispatches.Where(d => d.ProcessTaskId == taskId)
            .OrderByDescending(d => d.Id).FirstOrDefaultAsync();
        if (lastDispatch != null && lastDispatch.RevisionId != task.EffectiveRevisionId)
            throw new InvalidOperationException("现场修正后尚未按当前修订下发，不能完成任务。");
        task.Status = ProcessTaskStatus.Completed;
        task.CompletedAt = DateTime.UtcNow;
        task.Operator = user;
        var step = await db.ProcessSteps.SingleAsync(s => s.Code == task.ProcessCode);
        var next = await db.ProcessSteps.Where(s => s.Line == step.Line && s.Sequence > step.Sequence)
            .OrderBy(s => s.Sequence).FirstOrDefaultAsync();
        if (next != null)
        {
            var successor = await db.ProcessTasks.SingleAsync(t => t.ProcessCode == next.Code &&
                t.MouldBatchId == task.MouldBatchId && t.WallVersionId == task.WallVersionId);
            successor.EffectiveRevisionId = task.EffectiveRevisionId;
            Ready(successor);
        }
        else if (task.MouldBatchId is long batchId)
        {
            var contents = db.MouldBatchSlices.Where(b => b.MouldBatchId == batchId).Select(b => b.WallSliceId);
            var slices = db.WallSlices.Where(s => contents.Contains(s.Id));
            var versions = await slices.Select(s => s.WallVersionId).Distinct().OrderBy(id => id).ToListAsync();
            await slices.ExecuteUpdateAsync(u => u.SetProperty(s => s.Status, SliceStatus.Cut));
            var first = await db.ProcessSteps.Where(s => s.Line == ProcessLine.Wall).OrderBy(s => s.Sequence).FirstAsync();
            foreach (var version in versions)
            {
                if (await db.WallSlices.AnyAsync(s => s.WallVersionId == version && s.Status != SliceStatus.Cut)) continue;
                Ready(await db.ProcessTasks.SingleAsync(t => t.WallVersionId == version && t.ProcessCode == first.Code));
            }
        }
        await UpdateOrderAsync(db, task, next == null && task.WallVersionId != null);
    }

    private static async Task UpdateOrderAsync(ProductionDbContext db, ProcessTask task, bool completed)
    {
        var items = await db.OrderItems.Where(i => i.Id == task.OrderItemId ||
            (task.MouldBatchId != null && db.MouldBatchSlices.Any(b => b.MouldBatchId == task.MouldBatchId &&
                db.WallSlices.Any(s => s.Id == b.WallSliceId && s.WallVersionId == i.WallVersionId)))).ToListAsync();
        foreach (var item in items)
        {
            item.Status = completed ? OrderStatus.Completed : OrderStatus.InProgress;
            item.UpdatedAt = DateTime.UtcNow;
        }
        foreach (var id in items.Select(i => i.ProductionOrderId).Distinct())
            await ProductionOrderService.RefreshAsync(db, id);
    }

    private static void Ready(ProcessTask task)
    {
        if (task.Status != ProcessTaskStatus.NotReached) throw new InvalidOperationException("后续任务状态异常。");
        task.Status = ProcessTaskStatus.Ready;
        task.ReadyAt = DateTime.UtcNow;
    }
}
