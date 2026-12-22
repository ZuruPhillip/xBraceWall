using Microsoft.EntityFrameworkCore;
using Station.Security;

namespace ProductionManager.Services;

public sealed record BimWallRow(long VersionId, string Project, string WallCode, string WallName, int Revision,
    string Schema, WallVersionStatus Audit, int Floor, DateTime ImportedAt, ProcessTaskStatus? Stage, long? TaskId = null, long? RevisionId = null,
    bool NeedsSliceGeneration = false);

public sealed record BimWallPage(List<BimWallRow> Rows, int Total, int Page, int Pages);

public sealed class BimWallReader(IDbContextFactory<ProductionDbContext> factory, IProductionActor actor)
{
    public async Task<List<BimWallRow>> ListAsync(bool stationTasks, string project = "", string wall = "",
        bool preview = false, CancellationToken ct = default)
    {
        await actor.RequireAsync(preview ? Permission.Preview : Permission.Walls);
        await using var db = await factory.CreateDbContextAsync(ct);
        return await Query(db, stationTasks, project, wall).ToListAsync(ct);
    }

    public async Task<BimWallPage> PageAsync(bool stationTasks, string project, string wall,
        int requestedPage, int size, CancellationToken ct = default)
    {
        if (size is not (10 or 20 or 50 or 100)) throw new ArgumentOutOfRangeException(nameof(size));
        await actor.RequireAsync(Permission.Walls);
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = Query(db, stationTasks, project, wall);
        var total = await query.CountAsync(ct);
        if (total == 0) return new([], 0, 0, 0);
        var pages = (total - 1) / size + 1;
        var page = Math.Clamp(requestedPage, 1, pages);
        var rows = await query.Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new(rows, total, page, pages);
    }

    private IQueryable<BimWallRow> Query(ProductionDbContext db, bool stationTasks, string project, string wall)
    {
        var versions = db.WallVersions.AsNoTracking();
        if (stationTasks)
        {
            var tasks = from task in db.ProcessTasks
                        join item in db.OrderItems on task.OrderItemId equals item.Id
                        join order in db.Orders on item.ProductionOrderId equals order.Id
                        where order.ProductionLineId == actor.LineId && task.ProcessCode == actor.Process
                           && task.WallVersionId == item.WallVersionId
                           && (task.Status == ProcessTaskStatus.Ready && (task.StationId == null || task.StationId == actor.StationId)
                               || task.Status == ProcessTaskStatus.InProgress && actor.StationId != null && task.StationId == actor.StationId)
                        select item.WallVersionId;
            versions = versions.Where(v => tasks.Contains(v.Id));
        }
        else versions = versions.Where(v => v.Wall.CurrentVersionId == v.Id);
        if (project.Length > 0) versions = versions.Where(v => v.Wall.Project.Code == project);
        if (wall.Length > 0) versions = versions.Where(v => v.Wall.WallCode == wall);
        return versions.OrderBy(v => v.Wall.Project.Code).ThenBy(v => v.Wall.WallCode).ThenBy(v => v.Id)
            .Select(v => new BimWallRow(v.Id, v.Wall.Project.Code, v.Wall.WallCode, v.Wall.WallName, v.VersionNo,
                v.SchemaVersion, v.Status, v.Wall.Floor, v.CreatedAt,
                db.ProcessTasks.Where(t => t.WallVersionId == v.Id && t.ProcessCode == actor.Process
                    && (t.StationId == null || t.StationId == actor.StationId))
                    .OrderBy(t => t.Id).Select(t => (ProcessTaskStatus?)t.Status).FirstOrDefault(),
                stationTasks ? db.ProcessTasks.Where(t=>t.WallVersionId==v.Id && t.ProcessCode==actor.Process).Select(t=>(long?)t.Id).Single() : null,
                stationTasks ? db.OrderItems.Where(i=>i.WallVersionId==v.Id).Select(i=>i.CurrentRevisionId).Single() : null,
                v.NeedsSliceGeneration));
    }

    public async Task<string> ReadAsync(BimWallRow row,CancellationToken ct=default)
    {
        if(row.TaskId==null) return await ReadAsync(row.VersionId,ct);
        await actor.RequireAsync(Permission.Preview);
        await using var db=await factory.CreateDbContextAsync(ct);
        await ValidateSelectionAsync(db,row,ct);
        if(row.RevisionId is long id) return await db.Revisions.Where(r=>r.Id==id).Select(r=>r.BimJson).SingleAsync(ct);
        return await ReadAsync(row.VersionId,ct);
    }

    public async Task ValidateSelectionAsync(ProductionDbContext db, BimWallRow row, CancellationToken ct = default)
    {
        if (row.TaskId == null && row.RevisionId == null) return;
        var visible = await Query(db, true, row.Project, row.WallCode).ToListAsync(ct);
        if (!visible.Any(r => r.VersionId == row.VersionId && r.TaskId == row.TaskId && r.RevisionId == row.RevisionId))
            throw new InvalidOperationException("任务已更新，请刷新清单。");
    }

    public async Task<string> ReadAsync(long versionId, CancellationToken ct = default)
    {
        await actor.RequireAsync(Permission.Preview);
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.WallVersions.Where(v => v.Id == versionId).Select(v => v.BimJson).SingleAsync(ct);
    }
}
