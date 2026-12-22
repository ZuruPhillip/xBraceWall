using System.Text.Json;
using BimWallData.VersionMappers;
using CncStation;
using CncStation.EntityFrameworkCore;
using CncStation.Models.Dtos;
using CncStation.Models.Enums;
using CncStation.VersionMappers;
using Microsoft.EntityFrameworkCore;
using ProductionManager;
using ProductionManager.Services;
using Station.Localization;
using Station.Security;
using Station.Wpf.Bim;
using Station.Wpf.ViewModels;
using WallInspection.Wpf.Views;
using WallInspection.Wpf.ViewModels;

namespace WallInspection.Wpf;

public sealed class WallModelActions(IDbContextFactory<ProductionDbContext> factory,
    IDbContextFactory<CncDbContext> cnc, BimWallReader reader, IProductionActor actor,
    BimWallMapperFactory mappers) : IWallModelActions
{
    public async Task ConvertAsync(BimWallRow row)
    {
        await actor.RequireAsync(Permission.EditWall);
        var bim = await reader.ReadAsync(row);
        var mom = await Task.Run(() =>
        {
            var mapper = mappers.Resolve(BimDataVersionResolver.ResolveVersion(bim));
            if (mapper.UsedFallback) throw new NotSupportedException($"BIM schema: {mapper.RequestedVersion}");
            var model = mapper.Instance.Map(bim);
            if (string.IsNullOrWhiteSpace(model.Id) || model.Outline?.Count < 3 || model.Outline == null)
                throw new InvalidOperationException(LocalizationService.Instance["WallModel_Invalid"]);
            return JsonSerializer.Serialize(model, SharedJsonOptions.Instance);
        });

        await using var db = await factory.CreateDbContextAsync();
        await actor.RequireAsync(Permission.EditWall);
        await reader.ValidateSelectionAsync(db, row);
        // Pending BIM can be edited while the mapper runs. Match the input within the update itself.
        var inputHash = MjsonImportService.ContentHash(bim);
        int changed = row.RevisionId is long revision
            ? await db.Revisions.Where(r => r.Id == revision).ExecuteUpdateAsync(u => u.SetProperty(r => r.MomJson, mom))
            : await db.WallVersions.Where(v => v.Id == row.VersionId && v.ContentHash == inputHash).ExecuteUpdateAsync(u => u.SetProperty(v => v.MomJson, mom));
        if (changed == 0) throw new InvalidOperationException(LocalizationService.Instance["Manual_EditConflict"]);
    }

    public async Task<WallDetailDto> ReadMomAsync(BimWallRow row)
    {
        await actor.RequireAsync(Permission.Preview);
        await using var db = await factory.CreateDbContextAsync();
        await reader.ValidateSelectionAsync(db, row);
        var data = row.RevisionId is long revision
            ? await db.Revisions.Where(r => r.Id == revision).Select(r => new { r.MomJson, r.SchemaVersion }).SingleAsync()
            : await db.WallVersions.Where(v => v.Id == row.VersionId).Select(v => new { v.MomJson, v.SchemaVersion }).SingleAsync();
        var json = data.MomJson;
        if (json == null)
        {
            // Existing models from CNC precheck remain available for their exact source version.
            await using var jobs = await cnc.CreateDbContextAsync();
            json = await jobs.Walls.Where(w => !w.IsDeleted && w.CentralVersionId == row.VersionId &&
                w.EffectiveRevisionId == row.RevisionId).Select(w => w.MomJsonData).SingleOrDefaultAsync();
        }
        if (string.IsNullOrWhiteSpace(json)) throw new InvalidOperationException(LocalizationService.Instance["WallModel_Missing"]);
        return new WallDetailDto { WallId = row.WallCode, ProjectName = row.Project, Floor = row.Floor,
            SchemaVersion = data.SchemaVersion.TrimStart('v','V'), ImportTime = row.ImportedAt,
            PipelineStage = PipelineStage.Converted, MomJsonData = json };
    }

    public async Task OpenMomAsync(BimWallRow row, MainPageViewModel tabs)
    {
        var detail = await ReadMomAsync(row);
        Task load = Task.CompletedTask;
        tabs.AddOrActivateTab(nameof(MomDataRenderPage), p =>
            load = ((MomDataRenderViewModel)p.DataContext).ShowModelAsync(detail));
        await load;
    }
}
