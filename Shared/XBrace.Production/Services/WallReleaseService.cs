using Microsoft.EntityFrameworkCore;
using XBrace.Production.Entities;
using XBrace.Station.Security;

namespace XBrace.Production.Services;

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

    private static async Task PublishAsync(ProductionDbContext db, WallVersion version, string user)
    {
        var wall = version.Wall;
        if (wall.CurrentVersionId != version.Id) throw new InvalidOperationException("仅能发布当前最新版本。");
        if (wall.ReleasedVersionId == version.Id) return;
        if (wall.ReleasedVersionId is long previous)
            await CancelAsync(db, previous, WallVersionStatus.Superseded);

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
                task = new ProcessTask { WallVersionId = version.Id, ProcessCode = step.Code, CreatedAt = DateTime.UtcNow };
                db.ProcessTasks.Add(task);
            }
            var ready = version.SliceCount == 0 && step == route[0];
            task.Status = ready ? ProcessTaskStatus.Ready : ProcessTaskStatus.NotReached;
            task.ReadyAt = ready ? DateTime.UtcNow : null;
        }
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
            return true;
        });
    }

    private static async Task CancelAsync(ProductionDbContext db, long id, WallVersionStatus status)
    {
        var tasks = db.ProcessTasks.Where(t => t.WallVersionId == id);
        if (await db.WallSlices.AnyAsync(s => s.WallVersionId == id && s.Status != SliceStatus.Pending) ||
            await tasks.AnyAsync(t => t.StartedAt != null || t.Status == ProcessTaskStatus.Completed))
            throw new InvalidOperationException("该墙体版本已投入生产。");
        var version = await db.WallVersions.SingleAsync(v => v.Id == id);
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
            var v = await db.WallVersions.Include(x => x.Wall).Include(x => x.Slices).SingleAsync(x => x.Id == versionId);
            if (v.Wall.IsLegacy) return true;
            if (v.VersionNo != 1 || v.Wall.CurrentVersionId != v.Id || v.Status != WallVersionStatus.Pending)
                throw new InvalidOperationException("历史墙体与现有生产记录冲突。");
            v.Wall.IsLegacy = true;
            if (!cncStatus.HasValue) return true;
            await PublishAsync(db, v, user);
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
                    Status = ProcessTaskStatus.Completed, CreatedAt = now, CompletedAt = now, Operator = user, StationName = actor.StationName });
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
                    task.StationName = actor.StationName;
                    task.Operator = user;
                }
            }
            return true;
        });
    }
}
