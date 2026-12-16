using Microsoft.EntityFrameworkCore;
using ProductionManager.Entities;
using Station.Security;

namespace ProductionManager.Services;

public sealed record WallOrderInfo(long WallId, string Number, ProductionOrderSource Source, OrderStatus Status);

public interface IWallDataReader
{
    Task<WallVersion> VersionAsync(long id);
    Task<ProductionWall> WallAsync(long id);
    Task<List<WallSlice>> SlicesAsync(long versionId);
    Task<List<WallSlice>> BatchSlicesAsync(long batchId);
    Task<List<ProductionWall>> ListWallsAsync();
    Task<List<WallOrderInfo>> OrderInfoAsync(long[] ids);
}

public sealed class WallDataReader(IDbContextFactory<ProductionDbContext> factory, ProductionSchemaGuard guard,
    IProductionActor actor) : IWallDataReader
{
    private async Task<ProductionDbContext> OpenAsync()
    {
        guard.EnsureAvailable();
        await actor.RequireAsync(Permission.Walls);
        return await factory.CreateDbContextAsync();
    }

    public async Task<List<WallOrderInfo>> OrderInfoAsync(long[] ids)
    {
        await using var db = await OpenAsync();
        return await (from w in db.Walls join i in db.OrderItems on w.CurrentVersionId equals i.WallVersionId
            join o in db.Orders on i.ProductionOrderId equals o.Id where ids.Contains(w.Id)
            select new WallOrderInfo(w.Id, o.OrderNo, o.SourceType, i.Status)).ToListAsync();
    }

    public async Task<WallVersion> VersionAsync(long id)
    {
        await using var db = await OpenAsync();
        return await db.WallVersions.AsNoTracking().SingleAsync(v => v.Id == id);
    }

    public async Task<ProductionWall> WallAsync(long id)
    {
        await using var db = await OpenAsync();
        return await db.Walls.AsNoTracking().Include(w => w.Project).SingleAsync(w => w.Id == id);
    }

    public async Task<List<ProductionWall>> ListWallsAsync()
    {
        await using var db = await OpenAsync();
        return await db.Walls.AsNoTracking().Include(w => w.Project).ToListAsync();
    }

    public async Task<List<WallSlice>> SlicesAsync(long versionId)
    {
        await using var db = await OpenAsync();
        return await db.WallSlices.AsNoTracking().Where(s => s.WallVersionId == versionId).OrderBy(s => s.Id).ToListAsync();
    }

    public async Task<List<WallSlice>> BatchSlicesAsync(long batchId)
    {
        await using var db = await OpenAsync();
        return await (from member in db.MouldBatchSlices where member.MouldBatchId == batchId
            join slice in db.WallSlices on member.WallSliceId equals slice.Id orderby member.PositionIndex select slice).AsNoTracking().ToListAsync();
    }
}
