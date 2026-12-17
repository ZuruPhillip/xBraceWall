using Station.Security;
using Microsoft.EntityFrameworkCore.Storage;
using ProductionManager;
using ProductionManager.Services;
using ProductionManager.Entities;
using Station.Localization;
using CncStation.EntityFrameworkCore;
using CncStation.Models;
using CncStation.Models.Dtos;
using CncStation.Models.Entities;
using CncStation.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CncStation.Services.Application
{
    /// <summary>
    /// 加工控制应用服务实现
    /// </summary>
    public class MachiningAppService : IMachiningAppService
    {
        private readonly IDbContextFactory<CncDbContext> _dbFactory;
        private readonly CncProductionJobs _jobs;
        private readonly IProcessTaskService _tasks;
        private readonly IWallDataReader _reader;
        private readonly WorkstationAuthorization _authorization;
        private readonly ILogger<MachiningAppService> _logger;

        public MachiningAppService(
            IDbContextFactory<CncDbContext> dbFactory,
            WorkstationAuthorization authorization, ILogger<MachiningAppService> logger,
            CncProductionJobs jobs, IProcessTaskService tasks, IWallDataReader reader)
        {
            _jobs = jobs;
            _tasks = tasks;
            _reader = reader;
            _authorization = authorization;
            _dbFactory = dbFactory;
            _logger = logger;
        }

        /// <inheritdoc/>
        public async Task<List<WallQueueItemDto>> GetWallQueueAsync(int topCount = 5)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();

            var available = await _tasks.ReadyAsync(includeClaimedByStation: true);
            var ready = available.Select(t => t.WallVersionId!.Value).ToArray();
            var active = available.Where(t => t.Status == ProcessTaskStatus.InProgress)
                .Select(t => t.WallVersionId!.Value).ToArray();
            // Complete the local record if the workstation stopped after committing centrally.
            var unfinished = await db.Walls.Where(w => w.CentralVersionId.HasValue &&
                !ready.Contains(w.CentralVersionId.Value) && w.Status >= (int)ProcessStatus.加工中 &&
                w.Status < (int)ProcessStatus.待质检).ToListAsync();
            foreach (var wall in unfinished)
            {
                var completed = await _tasks.ForWallAsync(wall.CentralVersionId!.Value);
                if (completed?.Status == ProcessTaskStatus.Completed && CncStationIdentity.Matches(completed.StationName))
                    RecordCompletion(db, wall, completed, completed.Operator!);
            }
            await db.SaveChangesAsync();
            var projected = await db.Walls.IgnoreQueryFilters().Where(w => w.CentralVersionId.HasValue && ready.Contains(w.CentralVersionId.Value))
                .Select(w => w.CentralVersionId!.Value).ToListAsync();
            foreach (var missing in ready.Except(projected))
                await _jobs.SynchronizeWallAsync((await _reader.VersionAsync(missing)).WallId);
            var queue = await db.Walls
                .AsNoTracking()
                .Where(w => w.CentralVersionId.HasValue && ready.Contains(w.CentralVersionId.Value) &&
                    (w.Status == (int)ProcessStatus.待加工 || active.Contains(w.CentralVersionId.Value)))
                .OrderByDescending(w => active.Contains(w.CentralVersionId!.Value))
                .ThenByDescending(w => w.Priority)
                .ThenBy(w => w.ImportTime)
                .Take(topCount)
                .Select(w => new WallQueueItemDto
                {
                    Id = w.Id,
                    WallId = w.WallId,
                    ProjectName = w.ProjectName,
                    Floor = w.Floor,
                    Priority = w.Priority,
                    Status = w.Status
                })
                .ToListAsync();

            _logger.LogInformation("加载加工队列: {Count} 条", queue.Count);
            return queue;
        }

        /// <inheritdoc/>
        public async Task<WallInfoDto?> GetWallInfoAsync(long wallId)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();

            var wall = await db.Walls
                .AsNoTracking()
                .FirstOrDefaultAsync(w => w.Id == wallId);

            if (wall == null)
            {
                _logger.LogWarning("未查到墙体: WallId={WallId}", wallId);
                return null;
            }

            bool isEn = LocalizationService.Instance.CurrentLanguage.StartsWith("en");
            return new WallInfoDto
            {
                Id = wall.Id,
                WallId = wall.WallId,
                WallName = wall.WallName,
                SchemaVersion = wall.SchemaVersion,
                AuditStatus = wall.AuditStatus,
                ProjectName = wall.ProjectName,
                Floor = wall.Floor,
                BimJsonData = wall.BimJsonData,
                MomJsonData = wall.MomJsonData,
                PipelineStage = isEn ? wall.PipelineStage.ToDisplayTextEn() : wall.PipelineStage.ToDisplayText(),
                PipelineStageText = isEn ? wall.PipelineStage.ToDisplayTextEn() : wall.PipelineStage.ToDisplayText(),
                Priority = wall.Priority,
                ImportTime = wall.ImportTime,
                Status = wall.Status,
                StatusText = isEn ? ((ProcessStatus)wall.Status).ToDisplayTextEn() : ((ProcessStatus)wall.Status).ToDisplayText(),
                UpdatedBy = wall.UpdatedBy
            };
        }

        /// <inheritdoc/>
        public async Task StartMachiningAsync(long wallId, string operatorName)
        {
            operatorName = (await _authorization.RequireAsync(Permission.Control)).Username;
            await using var db = await _dbFactory.CreateDbContextAsync();

            if (db.Database.IsMySql())
            {
                await ChangeTaskAsync(wallId, operatorName, MachiningChange.Start);
                return;
            }
            var wall = await db.Walls.FirstOrDefaultAsync(w => w.Id == wallId);
            if (wall == null)
                throw new InvalidOperationException($"墙体不存在: Id={wallId}");

            var task = await _jobs.TaskForAsync(wall);
            if (wall.Status != (int)ProcessStatus.待加工 && wall.Status != (int)ProcessStatus.暂停)
                throw new InvalidOperationException("本地作业尚未准备好加工。");
            if (!await _tasks.ClaimAsync(task.Id))
            {
                // Recover a previous claim whose local save failed.
                if (task.Status != ProcessTaskStatus.InProgress || !CncStationIdentity.Matches(task.StationName))
                    throw new InvalidOperationException("CNC 任务尚未到达或已被领取。");
            }
            var start = task.StartedAt is DateTime started && task.Status == ProcessTaskStatus.InProgress
                ? DateTime.SpecifyKind(started, DateTimeKind.Utc).ToLocalTime() : DateTime.Now;
            wall.SetProductionTime(start, endTime: null, operatorName);
            wall.UpdateStatus((int)ProcessStatus.加工中, operatorName);
            await db.SaveChangesAsync();

            _logger.LogInformation("开始加工: WallId={WallId}, Operator={Operator}", wall.WallId, operatorName);
        }

        /// <inheritdoc/>
        public async Task PauseMachiningAsync(long wallId)
        {
            var operatorName = (await _authorization.RequireAsync(Permission.Control)).Username;
            await using var db = await _dbFactory.CreateDbContextAsync();

            var wall = await db.Walls.FirstOrDefaultAsync(w => w.Id == wallId);
            if (wall == null)
                throw new InvalidOperationException($"墙体不存在: Id={wallId}");

            wall.UpdateStatus((int)ProcessStatus.暂停, operatorName);
            await db.SaveChangesAsync();

            _logger.LogInformation("暂停加工: WallId={WallId}", wall.WallId);
        }

        /// <inheritdoc/>
        public async Task ResumeMachiningAsync(long wallId)
        {
            var operatorName = (await _authorization.RequireAsync(Permission.Control)).Username;
            await using var db = await _dbFactory.CreateDbContextAsync();

            var wall = await db.Walls.FirstOrDefaultAsync(w => w.Id == wallId);
            if (wall == null)
                throw new InvalidOperationException($"墙体不存在: Id={wallId}");

            wall.UpdateStatus((int)ProcessStatus.加工中, operatorName);
            await db.SaveChangesAsync();

            _logger.LogInformation("恢复加工: WallId={WallId}", wall.WallId);
        }

        /// <inheritdoc/>
        public async Task EmergencyStopAsync(long wallId)
        {
            var operatorName = (await _authorization.RequireAsync(Permission.Control)).Username;
            await using var db = await _dbFactory.CreateDbContextAsync();

            var wall = await db.Walls.FirstOrDefaultAsync(w => w.Id == wallId);
            if (wall == null)
                throw new InvalidOperationException($"墙体不存在: Id={wallId}");

            wall.UpdateStatus((int)ProcessStatus.暂停, operatorName);
            await db.SaveChangesAsync();

            _logger.LogWarning("急停: WallId={WallId}", wall.WallId);
        }

        /// <inheritdoc/>
        public async Task ResetMachiningAsync(long wallId)
        {
            var operatorName = (await _authorization.RequireAsync(Permission.Control)).Username;
            await using var db = await _dbFactory.CreateDbContextAsync();

            if (db.Database.IsMySql())
            {
                await ChangeTaskAsync(wallId, operatorName, MachiningChange.Reset);
                return;
            }
            var wall = await db.Walls.FirstOrDefaultAsync(w => w.Id == wallId);
            if (wall == null)
                throw new InvalidOperationException($"墙体不存在: Id={wallId}");

            var task = await _jobs.TaskForAsync(wall);
            if (task.Status != ProcessTaskStatus.Ready) await _tasks.ResetAsync(task.Id);
            wall.SetProductionTime(startTime: null, endTime: null, operatorName);
            wall.UpdateStatus((int)ProcessStatus.待加工, operatorName);
            await db.SaveChangesAsync();

            _logger.LogInformation("复位加工: WallId={WallId}", wall.WallId);
        }

        /// <inheritdoc/>
        public async Task MarkExceptionAsync(long wallId, string operatorName)
        {
            operatorName = (await _authorization.RequireAsync(Permission.Control)).Username;
            await using var db = await _dbFactory.CreateDbContextAsync();

            var wall = await db.Walls.FirstOrDefaultAsync(w => w.Id == wallId);
            if (wall == null)
                throw new InvalidOperationException($"墙体不存在: Id={wallId}");

            wall.UpdateStatus((int)ProcessStatus.中止, operatorName);
            await db.SaveChangesAsync();

            _logger.LogWarning("标记异常: WallId={WallId}, Operator={Operator}", wall.WallId, operatorName);
        }

        /// <inheritdoc/>
        public async Task CompleteMachiningAsync(long wallId, string operatorName)
        {
            operatorName = (await _authorization.RequireAsync(Permission.Control)).Username;
            await using var db = await _dbFactory.CreateDbContextAsync();

            if (db.Database.IsMySql())
            {
                await ChangeTaskAsync(wallId, operatorName, MachiningChange.Complete);
                return;
            }
            var wall = await db.Walls.FirstOrDefaultAsync(w => w.Id == wallId);
            if (wall == null)
                throw new InvalidOperationException($"墙体不存在: Id={wallId}");

            var task = await _jobs.TaskForAsync(wall);
            if (task.Status == ProcessTaskStatus.Completed)
            {
                if (!CncStationIdentity.Matches(task.StationName) || wall.Status >= (int)ProcessStatus.待质检)
                    throw new InvalidOperationException("CNC 任务已完成。");
            }
            else
            {
                await _tasks.CompleteAsync(task.Id);
                task = await _jobs.TaskForAsync(wall);
            }
            RecordCompletion(db, wall, task, task.Operator!);
            await db.SaveChangesAsync();
            _logger.LogInformation("完成加工: WallId={WallId}, Operator={Operator}, 进入待质检", wall.WallId, operatorName);
        }

        private enum MachiningChange { Start, Reset, Complete }

        private async Task ChangeTaskAsync(long wallId, string user, MachiningChange change)
        {
            var tasks = (ProcessTaskService)_tasks;
            await using var strategy = await _dbFactory.CreateDbContextAsync();
            await strategy.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var cnc = await _dbFactory.CreateDbContextAsync();
                await using var tx = await cnc.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
                var options = new DbContextOptionsBuilder<ProductionDbContext>().UseMySql(cnc.Database.GetDbConnection(),
                    new MySqlServerVersion(new Version(8,0,32))).Options;
                await using var production = new ProductionDbContext(options);
                await production.Database.UseTransactionAsync(tx.GetDbTransaction());
                var wall = await cnc.Walls.SingleAsync(w => w.Id == wallId);
                var task = await production.ProcessTasks.SingleAsync(t => t.WallVersionId == wall.CentralVersionId &&
                    t.ProcessCode == ProcessCode.Cnc);
                switch (change)
                {
                    case MachiningChange.Start:
                        if (wall.Status != (int)ProcessStatus.待加工 && wall.Status != (int)ProcessStatus.暂停)
                            throw new InvalidOperationException("本地作业尚未准备好加工。");
                        if (!await tasks.ClaimAsync(production, task.Id) &&
                            !(task.Status == ProcessTaskStatus.InProgress && task.StationId == cnc.CurrentStationId))
                            throw new InvalidOperationException("CNC 任务尚未到达或已被领取。");
                        wall.SetProductionTime(task.StartedAt?.ToLocalTime() ?? DateTime.Now, null, user);
                        wall.UpdateStatus((int)ProcessStatus.加工中, user);
                        break;
                    case MachiningChange.Reset:
                        await tasks.ResetAsync(production, task.Id);
                        wall.SetProductionTime(null, null, user);
                        wall.UpdateStatus((int)ProcessStatus.待加工, user);
                        break;
                    case MachiningChange.Complete:
                        await tasks.CompleteAsync(production, task.Id);
                        RecordCompletion(cnc, wall, task, user);
                        break;
                }
                await production.SaveChangesAsync();
                await cnc.SaveChangesAsync();
                await tx.CommitAsync();
            });
        }

        private static void RecordCompletion(CncDbContext db, WallEntity wall, ProcessTask task, string user)
        {
            var end = DateTime.SpecifyKind(task.CompletedAt!.Value, DateTimeKind.Utc).ToLocalTime();
            var start = wall.StartProductionTime ?? DateTime.SpecifyKind(task.StartedAt ?? task.CompletedAt.Value, DateTimeKind.Utc).ToLocalTime();
            wall.SetProductionTime(start, end, user);
            wall.UpdateStatus((int)ProcessStatus.待质检, user);
            db.MachiningRecords.Add(new MachiningRecordEntity(wall.Id, user, start, end,
                (long)(end - start).TotalSeconds, (int)ProcessStatus.待质检){RevisionId=task.EffectiveRevisionId});
        }

        /// <inheritdoc/>
        public async Task RecoverFromExceptionAsync(long wallId, string operatorName)
        {
            operatorName = (await _authorization.RequireAsync(Permission.Control)).Username;
            await using var db = await _dbFactory.CreateDbContextAsync();

            var wall = await db.Walls.FirstOrDefaultAsync(w => w.Id == wallId);
            if (wall == null)
                throw new InvalidOperationException($"墙体不存在: Id={wallId}");

            wall.UpdateStatus((int)ProcessStatus.待加工, operatorName);
            await db.SaveChangesAsync();

            _logger.LogInformation("从异常恢复: WallId={WallId}, Operator={Operator}", wall.WallId, operatorName);
        }

        /// <inheritdoc/>
        public async Task<MachiningRecordEntity?> GetMachiningRecordAsync(long wallId)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();

            return await db.MachiningRecords
                .AsNoTracking()
                .Where(r => r.WallId == wallId)
                .OrderByDescending(r => r.StartTime)
                .FirstOrDefaultAsync();
        }

        /// <inheritdoc/>
        public async Task<int> GetInstructionCountAsync(long wallId)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();

            return await db.PlcInstructions
                .AsNoTracking()
                .Where(i => i.WallId == wallId)
                .CountAsync();
        }

        /// <inheritdoc/>
        public async Task<List<WallQueueItemDto>> SearchWallsByWallIdAsync(string keyword)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();

            var results = await db.Walls
                .AsNoTracking()
                .Where(w => w.WallId.Contains(keyword))
                .OrderByDescending(w => w.Priority)
                .ThenBy(w => w.ImportTime)
                .Take(20)
                .Select(w => new WallQueueItemDto
                {
                    Id = w.Id,
                    WallId = w.WallId,
                    ProjectName = w.ProjectName,
                    Floor = w.Floor,
                    Priority = w.Priority,
                    Status = w.Status
                })
                .ToListAsync();

            _logger.LogInformation("墙体模糊搜索: keyword={Keyword}, results={Count}", keyword, results.Count);
            return results;
        }
    }
}
