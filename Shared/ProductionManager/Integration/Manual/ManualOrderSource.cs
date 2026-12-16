using ProductionManager.Contracts;
using ProductionManager.Entities;
using ProductionManager.Services;

namespace ProductionManager.Integration.Manual;

internal static class ManualOrderSource
{
    public static Task<ProductionOrder> AppendAsync(ProductionDbContext db, ImportBatch batch, WallVersion version, long lineId) =>
        ProductionOrderService.StoreAsync(db, new ProductionOrderDto(batch.ProjectId, lineId, ProductionOrderSource.Manual,
            [new(version.Id, batch.NewWalls + batch.NewVersions)], batch.Id), batch.ImportedBy, default);
}
