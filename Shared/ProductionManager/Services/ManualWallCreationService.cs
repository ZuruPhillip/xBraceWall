using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json.Linq;
using ProductionManager.Entities;
using ProductionManager.ManualWall;
using Station.Localization;
using Station.Security;

namespace ProductionManager.Services;

public sealed record CreatedWall(long Id, string WallCode, string OrderNo);

public sealed class ManualWallCreationService(IDbContextFactory<ProductionDbContext> factory,
    ProductionSchemaGuard guard, IProductionActor actor)
{
    public async Task<string[]> ListProjectsAsync()
    {
        guard.EnsureAvailable();
        await actor.RequireAsync(Permission.EditWall);
        await using var db = await factory.CreateDbContextAsync();
        return await db.Projects.OrderBy(p => p.Code).Select(p => p.Code).ToArrayAsync();
    }

    public static string Preview(ManualWallConfig config)
    {
        if (config.Floor < 1 || !float.IsFinite(config.Length) || !float.IsFinite(config.Height)
            || !float.IsFinite(config.Thickness) || config.WallId.Trim().Length > 253 || config.WallName.Trim().Length > 256)
            throw new ArgumentException(LocalizationService.Instance["Manual_CreateInvalid"]);
        var json = BimWallJsonBuilder.Build(config);
        if (string.IsNullOrWhiteSpace(config.WallName)) return json;
        var data = JObject.Parse(json);
        data["wallName"] = config.WallName.Trim();
        return data.ToString();
    }

    public async Task<CreatedWall> CreateAsync(ManualWallConfig config)
    {
        guard.EnsureAvailable();
        var user = await actor.RequireAsync(Permission.EditWall);
        var project = config.ProjectName.Trim();
        if (project.Length is 0 or > 256)
            throw new ArgumentException(LocalizationService.Instance["Manual_CreateProject"]);
        var json = Preview(config);
        var code = config.WallId.Trim();
        var floor = config.Floor;
        return await ProductionTransaction.RunAsync(factory, async db =>
        {
            var owner = await db.Projects.SingleOrDefaultAsync(p => p.Code == project);
            if (owner == null)
            {
                owner = new ProductionProject { Code = project, CreatedAt = DateTime.UtcNow };
                db.Projects.Add(owner);
                await db.SaveChangesAsync();
            }
            var batch = new ImportBatch
            {
                ProjectId = owner.Id, ImportedBy = user, StationName = actor.StationName,
                HostName = Environment.MachineName, CreatedAt = DateTime.UtcNow
            };
            db.ImportBatches.Add(batch);
            await db.SaveChangesAsync();
            var id = await MjsonImportService.StoreWallAsync(db, batch, code, floor, 1, false,
                json, JObject.Parse(json), actor.LineId, createOnly: true);
            var number = await db.Orders.Where(o => o.ImportBatchId == batch.Id).Select(o => o.OrderNo).SingleAsync();
            return new CreatedWall(id, code, number);
        });
    }
}
