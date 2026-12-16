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
    private IQueryable<ProcessTask> Own(ProductionDbContext db) => db.ProcessTasks.Where(t => t.ProcessCode == actor.Process);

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

    public async Task<bool> ClaimAsync(long taskId)
    {
        guard.EnsureAvailable();
        var user = await actor.RequireAsync(Permission.Control);
        await using var db = await factory.CreateDbContextAsync();
        var count = await Own(db).Where(t => t.Id == taskId && t.Status == ProcessTaskStatus.Ready)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, ProcessTaskStatus.InProgress)
                .SetProperty(t => t.Operator, user).SetProperty(t => t.StationName, actor.StationName)
                .SetProperty(t => t.StartedAt, DateTime.UtcNow));
        return count == 1;
    }

    public async Task ResetAsync(long taskId)
    {
        guard.EnsureAvailable();
        await actor.RequireAsync(Permission.Control);
        await using var db = await factory.CreateDbContextAsync();
        if (await Own(db).Where(t => t.Id == taskId && t.Status == ProcessTaskStatus.InProgress &&
                (t.StationName == actor.StationName || (AcceptLegacyName && t.StationName == CncStationIdentity.LegacyName)))
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, ProcessTaskStatus.Ready).SetProperty(t => t.ReadyAt, DateTime.UtcNow)) != 1)
            throw new InvalidOperationException("仅可复位本工站已领取的任务。");
    }

    public async Task CompleteAsync(long taskId)
    {
        guard.EnsureAvailable();
        var user = await actor.RequireAsync(Permission.Control);
        await ProductionTransaction.RunAsync(factory, async db =>
        {
            var task = await Own(db).SingleAsync(t => t.Id == taskId);
            if (task.Status != ProcessTaskStatus.InProgress ||
                (task.StationName != actor.StationName && !(AcceptLegacyName && task.StationName == CncStationIdentity.LegacyName)))
                throw new InvalidOperationException("仅可完成本工站已领取的任务。");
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
            return true;
        });
    }

    private static void Ready(ProcessTask task)
    {
        if (task.Status != ProcessTaskStatus.NotReached) throw new InvalidOperationException("后续任务状态异常。");
        task.Status = ProcessTaskStatus.Ready;
        task.ReadyAt = DateTime.UtcNow;
    }
}
