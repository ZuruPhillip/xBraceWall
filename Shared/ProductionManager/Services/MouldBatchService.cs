using Microsoft.EntityFrameworkCore;
using ProductionManager.Entities;
using Station.Security;

namespace ProductionManager.Services;

public interface IMouldBatchService
{
    Task<List<WallSlice>> PendingAsync(string? specKey = null);
    Task<long> CreateAsync(string batchCode, string mouldCode, IReadOnlyList<long> sliceIds);
    Task ScrapAsync(long sliceId);
}

public sealed class MouldBatchService(IDbContextFactory<ProductionDbContext> factory, ProductionSchemaGuard guard,
    IProductionActor actor) : IMouldBatchService
{
    private IQueryable<WallSlice> Pending(ProductionDbContext db) => db.WallSlices.Where(s =>
        s.WallVersion.Status == WallVersionStatus.Released && s.Status == SliceStatus.Pending &&
        db.OrderItems.Any(i => i.WallVersionId == s.WallVersionId && db.Orders.Any(o => o.Id == i.ProductionOrderId && o.ProductionLineId == actor.LineId)));

    public async Task<List<WallSlice>> PendingAsync(string? specKey = null)
    {
        guard.EnsureAvailable();
        await actor.RequireAsync(Permission.Control);
        await using var db = await factory.CreateDbContextAsync();
        return await Pending(db).AsNoTracking().Where(s => specKey == null || s.SpecKey == specKey).OrderBy(s => s.Id).ToListAsync();
    }

    public async Task<long> CreateAsync(string batchCode, string mouldCode, IReadOnlyList<long> sliceIds)
    {
        guard.EnsureAvailable();
        var user = await actor.RequireAsync(Permission.Control);
        if (actor.Process != ProcessCode.Batching) throw new InvalidOperationException("仅配料工站可排模。");
        ArgumentException.ThrowIfNullOrWhiteSpace(batchCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(mouldCode);
        var ids = sliceIds.ToArray();
        if (ids.Length == 0 || ids.Distinct().Count() != ids.Length) throw new ArgumentException("请选择未重复的待排模砖块。");
        return await ProductionTransaction.RunAsync(factory, async db =>
        {
            var updated = await Pending(db).Where(s => ids.Contains(s.Id))
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.Status, SliceStatus.Batched));
            if (updated != ids.Length) throw new InvalidOperationException("所选砖块已不再可用。");
            var batch = new MouldBatch { BatchCode = batchCode, MouldCode = mouldCode, CreatedBy = user, CreatedAt = DateTime.UtcNow };
            db.MouldBatches.Add(batch);
            await db.SaveChangesAsync();
            for (int i = 0; i < ids.Length; i++)
                db.MouldBatchSlices.Add(new() { MouldBatchId = batch.Id, WallSliceId = ids[i], PositionIndex = i });
            var steps = await db.ProcessSteps.Where(s => s.Line == ProcessLine.Aac).OrderBy(s => s.Sequence).ToListAsync();
            foreach (var step in steps)
                db.ProcessTasks.Add(new() { MouldBatchId = batch.Id, ProcessCode = step.Code, CreatedAt = DateTime.UtcNow,
                    Status = step == steps[0] ? ProcessTaskStatus.Ready : ProcessTaskStatus.NotReached,
                    ReadyAt = step == steps[0] ? DateTime.UtcNow : null });
            return batch.Id;
        });
    }

    public async Task ScrapAsync(long sliceId)
    {
        guard.EnsureAvailable();
        await actor.RequireAsync(Permission.Control);
        await ProductionTransaction.RunAsync(factory, async db =>
        {
            var slice = await db.WallSlices.SingleAsync(s => s.Id == sliceId);
            if (slice.Status == SliceStatus.Pending) return true;
            var tasks = db.ProcessTasks.Where(t => t.WallVersionId == slice.WallVersionId);
            if (await tasks.AnyAsync(t => t.StartedAt != null || t.Status == ProcessTaskStatus.Completed))
                throw new InvalidOperationException("墙体已开工，无法重新排模。");
            await tasks.Where(t => t.Status == ProcessTaskStatus.Ready)
                .ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, ProcessTaskStatus.NotReached).SetProperty(t => t.ReadyAt, (DateTime?)null));
            await db.MouldBatchSlices.Where(b => b.WallSliceId == sliceId).ExecuteDeleteAsync();
            slice.Status = SliceStatus.Pending;
            return true;
        });
    }
}
