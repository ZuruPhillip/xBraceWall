using CncStation.EntityFrameworkCore;
using CncStation.Models;
using CncStation.Models.Entities;
using Microsoft.EntityFrameworkCore;
using ProductionManager;
using ProductionManager.Entities;
using ProductionManager.Services;
using Station.Security;

namespace CncStation.Services.Application;

public sealed class CncProductionJobs(IDbContextFactory<CncDbContext> local, IMjsonImportService imports,
    IWallReleaseService releases, IWallDataReader reader, IProcessTaskService tasks, ProductionSchemaGuard guard,
    WorkstationAuthorization authorization)
{
    public Task<List<WallOrderInfo>> OrderInfoAsync(long[] ids) => reader.OrderInfoAsync(ids);

    public async Task<ProductionWall> ImportDraftAsync(WallEntity job, string json, int? floor = null)
    {
        var result = await imports.ImportWallAsync(job.ProjectName, job.WallId, floor ?? job.Floor, json, job.SourceType);
        if (result.WallIds.Count != 1)
            throw new InvalidOperationException(string.Join("\n", result.Errors.DefaultIfEmpty("LGS 墙体已跳过。")));
        var wall = await reader.WallAsync(result.WallIds.Single());
        if (result.Batch.Unchanged > 0 && (await reader.VersionAsync(wall.CurrentVersionId!.Value)).BimJson != json)
            throw new InvalidOperationException("此内容属于该墙体的历史版本。请重新加载最新版本后编辑。");
        return wall;
    }

    // Pull only changed versions. The active release stays in the job table while a revision awaits review.
    public async Task<HashSet<long>> SynchronizeAsync()
    {
        if (!guard.IsAvailable) return [];
        var walls = await reader.ListWallsAsync();
        await using var db = await local.CreateDbContextAsync();
        if (db.Database.IsMySql()) return walls.Where(w => w.ReleasedVersionId.HasValue && w.CurrentVersionId != w.ReleasedVersionId).Select(w => w.Id).ToHashSet();
        var linked = await db.Walls.IgnoreQueryFilters().Where(w => w.CentralWallId != null)
            .Select(w => new { w.CentralWallId, w.CentralVersionId, w.AuditStatus }).ToDictionaryAsync(w => w.CentralWallId!.Value);
        foreach (var wall in walls)
        {
            if (!linked.TryGetValue(wall.Id, out var job) ||
                job.CentralVersionId != (wall.ReleasedVersionId ?? wall.CurrentVersionId) ||
                (job.AuditStatus == 1) != wall.ReleasedVersionId.HasValue)
                await SynchronizeWallAsync(wall.Id);
        }
        return walls.Where(w => w.ReleasedVersionId.HasValue && w.CurrentVersionId != w.ReleasedVersionId)
            .Select(w => w.Id).ToHashSet();
    }

    public async Task SynchronizeWallAsync(long wallId)
    {
        await using var context = await local.CreateDbContextAsync();
        if (context.Database.IsMySql()) return;
        var wall = await reader.WallAsync(wallId);
        var version = await reader.VersionAsync((wall.ReleasedVersionId ?? wall.CurrentVersionId)!.Value);
        var json = version.BimJson.TrimStart('\uFEFF');
        await using var db = await local.CreateDbContextAsync();
        var job = await db.Walls.IgnoreQueryFilters().SingleOrDefaultAsync(w => w.CentralWallId == wallId);
        job ??= await db.Walls.Where(w => w.CentralWallId == null && w.ProjectName == wall.Project.Code && w.WallId == wall.WallCode)
            .OrderByDescending(w => w.Id).FirstOrDefaultAsync();
        if (job is { CentralWallId: null, AuditStatus: 1 })
            throw new InvalidOperationException($"请先迁移已审核的本地墙体 {job.ProjectName}/{job.WallId}。");
        if (job == null)
        {
            var project = await db.Projects.Where(p => p.ProjectName == wall.Project.Code).OrderBy(p => p.Id).FirstOrDefaultAsync();
            job = new WallEntity(project?.Id ?? 0, wall.WallCode, wall.Project.Code, wall.Floor,
                json, wall.WallName, version.SchemaVersion, wall.SourceType);
            if (project == null) job.SetProject(new ProjectEntity(wall.Project.Code, null, Environment.MachineName, version.CreatedBy, 1));
            db.Walls.Add(job);
        }
        if (job.BimJsonData != json || (job.CentralVersionId.HasValue && job.CentralVersionId != version.Id))
        {
            job.SetAuditStatus(0, version.CreatedBy);
            job.SyncBimData(json, version.SchemaVersion, wall.WallName, version.CreatedBy);
            db.PlcInstructions.RemoveRange(await db.PlcInstructions.Where(p => p.WallId == job.Id).ToListAsync());
        }
        job.SetFloor(wall.Floor);
        job.LinkProduction(wall.Id, version.Id);
        job.SetAuditStatus(wall.ReleasedVersionId.HasValue ? 1 : 0, version.AuditedBy ?? version.CreatedBy);
        await db.SaveChangesAsync();
    }

    public async Task AuditAsync(WallEntity job, bool publish)
    {
        if (job.CentralWallId == null) throw new InvalidOperationException("请先迁移已有墙体。");
        var wall = await reader.WallAsync(job.CentralWallId.Value);
        if (publish) await releases.ReleaseAsync(wall.CurrentVersionId!.Value);
        else if (wall.ReleasedVersionId.HasValue) await releases.WithdrawAsync(wall.ReleasedVersionId.Value);
        await SynchronizeWallAsync(wall.Id);
    }

    public async Task<ProcessTask> TaskForAsync(WallEntity job)
    {
        if (job.CentralVersionId is long id && await tasks.ForWallAsync(id) is {} task) return task;
        throw new InvalidOperationException("该墙没有已发布的 CNC 任务。");
    }

    public async Task<int> MigrateAsync()
    {
        await authorization.RequireAsync(Permission.EditWall);
        await authorization.RequireAsync(Permission.AuditWall);
        await authorization.RequireAsync(Permission.Control);
        guard.EnsureAvailable();
        await using var db = await local.CreateDbContextAsync();
        var ids = await db.Walls.Where(w => w.CentralWallId == null).OrderBy(w => w.Id).Select(w => w.Id).ToListAsync();
        foreach (var id in ids)
        {
            var job = await db.Walls.SingleAsync(w => w.Id == id);
            var imported = await imports.ImportLegacyAsync(job.ProjectName, job.WallId, job.Floor, job.BimJsonData, job.SourceType);
            if (imported.WallIds.Count != 1)
                throw new InvalidOperationException(string.Join("\n", imported.Errors.DefaultIfEmpty($"无法迁移 {job.WallId}")));
            var wall = await reader.WallAsync(imported.WallIds.Single());
            var version = await reader.VersionAsync(wall.CurrentVersionId!.Value);
            if (version.BimJson != job.BimJsonData || version.VersionNo != 1)
                throw new InvalidOperationException($"历史墙体标识冲突：{job.ProjectName}/{job.WallId}");
            ProcessTaskStatus? status = job.AuditStatus == 0 ? null : (ProcessStatus)job.Status switch
            {
                ProcessStatus.待质检 or ProcessStatus.已质检 or ProcessStatus.已完成 => ProcessTaskStatus.Completed,
                ProcessStatus.待校验 or ProcessStatus.待加工 => ProcessTaskStatus.Ready,
                _ => ProcessTaskStatus.InProgress
            };
            await releases.InitializeLegacyAsync(version.Id, status);
            job.LinkProduction(wall.Id, version.Id);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }
        return ids.Count;
    }
}
