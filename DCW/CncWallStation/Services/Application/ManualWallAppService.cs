using CncWallStation.EntityFrameworkCore;
using CncWallStation.Models.Dtos;
using CncWallStation.Models.Entities;
using CncWallStation.Models.Enums;
using CncWallStation.Services.ManualWall;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CncWallStation.Services.Application
{
    /// <summary>
    /// 「手动创建」页面应用服务实现。
    ///
    /// 职责划分：
    ///   • JSON 生成/反解交给 <see cref="BimWallJsonBuilder"/> / <see cref="BimWallJsonParser"/>；
    ///   • 墙体读写复用 <see cref="IWallAppService"/> 与 <see cref="IProjectAppService"/>；
    ///   • 列表查询因需要「关键字 OR 模糊匹配 + SourceType 过滤」，直接走
    ///     <see cref="IDbContextFactory{AppDbContext}"/> 做投影查询，避免取大字段。
    /// </summary>
    public class ManualWallAppService : IManualWallAppService
    {
        private readonly IDbContextFactory<AppDbContext> _dbFactory;
        private readonly IWallAppService _wallAppService;
        private readonly IProjectAppService _projectAppService;
        private readonly IPipelineService _pipelineService;
        private readonly ILogger<ManualWallAppService> _logger;

        public ManualWallAppService(
            IDbContextFactory<AppDbContext> dbFactory,
            IWallAppService wallAppService,
            IProjectAppService projectAppService,
            IPipelineService pipelineService,
            ILogger<ManualWallAppService> logger)
        {
            _dbFactory = dbFactory;
            _wallAppService = wallAppService;
            _projectAppService = projectAppService;
            _pipelineService = pipelineService;
            _logger = logger;
        }

        // ==================== 项目下拉 ====================

        public async Task<List<ProjectDto>> GetProjectsAsync()
        {
            var projects = await _projectAppService.GetAllProjectsAsync();
            return projects
                .OrderByDescending(p => p.ImportTime)
                .ToList();
        }

        // ==================== 查询 ====================

        public async Task<PagedResultDto<WallDto>> QueryManualWallsAsync(
            string? keyword, string? projectName, int page, int pageSize)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();

            var query = db.Walls.AsNoTracking()
                .Where(w => w.SourceType == (int)WallSourceType.手动创建);

            if (!string.IsNullOrWhiteSpace(projectName))
                query = query.Where(w => w.ProjectName == projectName);

            if (!string.IsNullOrWhiteSpace(keyword))
            {
                var pattern = keyword.Trim();
                query = query.Where(w =>
                    w.WallId.Contains(pattern) ||
                    w.WallName.Contains(pattern) ||
                    w.ProjectName.Contains(pattern));
            }

            var totalCount = await query.LongCountAsync();

            if (totalCount == 0)
                return new PagedResultDto<WallDto>();

            var safePage = Math.Max(1, page);
            var safePageSize = Math.Max(1, pageSize);

            var items = await query
                .OrderByDescending(w => w.UpdatedAt)
                .ThenByDescending(w => w.Id)
                .Skip((safePage - 1) * safePageSize)
                .Take(safePageSize)
                .Select(w => new WallDto
                {
                    Id = w.Id,
                    ProjectId = w.ProjectId,
                    ProjectName = w.ProjectName,
                    WallId = w.WallId,
                    WallName = w.WallName,
                    Floor = w.Floor,
                    PipelineStage = w.PipelineStage,
                    Priority = w.Priority,
                    Status = w.Status,
                    AuditStatus = w.AuditStatus,
                    SourceType = w.SourceType,
                    SchemaVersion = w.SchemaVersion,
                    StartProductionTime = w.StartProductionTime,
                    EndProductionTime = w.EndProductionTime,
                    ImportTime = w.ImportTime,
                    UpdatedAt = w.UpdatedAt,
                    UpdatedBy = w.UpdatedBy,
                    IsDeleted = w.IsDeleted
                })
                .ToListAsync();

            return new PagedResultDto<WallDto>
            {
                TotalCount = totalCount,
                Items = items
            };
        }

        public Task<WallDetailDto?> GetDetailAsync(long wallId) =>
            _wallAppService.GetDetailAsync(wallId);

        public async Task<ManualWallConfig?> LoadConfigAsync(long wallId)
        {
            var detail = await _wallAppService.GetDetailAsync(wallId);
            if (detail == null)
                return null;

            var config = BimWallJsonParser.Parse(detail.BimJsonData);
            config.EntityId = detail.Id;
            config.WallId = detail.WallId;
            config.WallName = detail.WallName;
            config.ProjectName = detail.ProjectName;
            config.Floor = detail.Floor;
            return config;
        }

        // ==================== 保存 ====================

        public async Task<ManualWallSaveResult> SaveAsync(ManualWallConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);

            var errors = BimWallJsonBuilder.Validate(config);
            if (errors.Count > 0)
            {
                return new ManualWallSaveResult
                {
                    Success = false,
                    Message = "数据校验未通过",
                    Errors = errors
                };
            }

            var wallId = config.WallId.Trim();
            var operatorName = Environment.UserName;

            string bimJson;
            try
            {
                bimJson = BimWallJsonBuilder.Build(config);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "生成 BimWallJson 失败: WallId={WallId}", wallId);
                return new ManualWallSaveResult
                {
                    Success = false,
                    Message = $"生成 BimJson 失败：{ex.Message}"
                };
            }

            // ── 项目：下拉选择；无项目时自动创建「手动创建」兜底 ──
            var projectName = string.IsNullOrWhiteSpace(config.ProjectName)
                ? DefaultProjectName
                : config.ProjectName.Trim();

            int projectId;
            try
            {
                projectId = await EnsureProjectAsync(projectName);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "创建/获取项目失败: ProjectName={ProjectName}", projectName);
                return new ManualWallSaveResult
                {
                    Success = false,
                    Message = $"获取项目失败：{ex.Message}"
                };
            }

            // ── 已存在检查（WallId 全局唯一性在本页面按项目校验）──
            var existing = await _wallAppService.GetDetailByWallIdAsync(wallId);

            if (existing != null && existing.ProjectId != projectId)
            {
                return new ManualWallSaveResult
                {
                    Success = false,
                    Message = $"墙体ID \"{wallId}\" 已被项目 \"{existing.ProjectName}\" 占用，请更换墙体ID或项目"
                };
            }

            if (existing != null && existing.AuditStatus == (int)AuditStatus.已审核)
            {
                return new ManualWallSaveResult
                {
                    Success = false,
                    Message = $"墙体ID \"{wallId}\" 已审核，不允许覆盖。请先执行反审核操作"
                };
            }

            try
            {
                if (existing != null)
                {
                    // 同 ID 的历史软删除记录：先恢复，避免保存后墙体在清单中不可见
                    if (existing.IsDeleted)
                        await RestoreAsync(existing.Id, operatorName);

                    await _wallAppService.SyncBimDataAsync(
                        existing.Id, bimJson, ManualWallDefaults.SchemaVersion, config.WallName, operatorName);

                    await MarkAsManualAsync(existing.Id, operatorName);
                    await UpdateFloorAsync(existing.Id, config.Floor, operatorName);

                    _logger.LogInformation("手动墙体已更新: WallId={WallId}, EntityId={Id}", wallId, existing.Id);

                    return new ManualWallSaveResult
                    {
                        Success = true,
                        EntityId = existing.Id,
                        IsUpdated = true,
                        Message = $"墙体 \"{wallId}\" 已更新"
                    };
                }

                var entity = new WallEntity(
                    projectId,
                    wallId,
                    projectName,
                    config.Floor <= 0 ? 1 : config.Floor,
                    bimJson,
                    config.WallName,
                    ManualWallDefaults.SchemaVersion,
                    (int)WallSourceType.手动创建);

                await _wallAppService.InsertManyAsync(new List<WallEntity> { entity });

                _logger.LogInformation("手动墙体已创建: WallId={WallId}, Project={Project}", wallId, projectName);

                return new ManualWallSaveResult
                {
                    Success = true,
                    EntityId = entity.Id,
                    IsUpdated = false,
                    Message = $"墙体 \"{wallId}\" 已保存"
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "保存手动墙体失败: WallId={WallId}", wallId);
                return new ManualWallSaveResult
                {
                    Success = false,
                    Message = $"保存失败：{ex.Message}"
                };
            }
        }

        // ==================== 删除 ====================

        public async Task<bool> DeleteAsync(long wallId)
        {
            try
            {
                await _wallAppService.SoftDeleteAsync(wallId, Environment.UserName);
                _logger.LogInformation("手动墙体已软删除: EntityId={Id}", wallId);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "删除手动墙体失败: EntityId={Id}", wallId);
                return false;
            }
        }

        // ==================== 转换 ====================

        public Task<PipelineResult> ConvertAsync(long wallId) =>
            _pipelineService.ExecutePipelineAsync(wallId);

        public string BuildPreview(ManualWallConfig config) => BimWallJsonBuilder.Build(config);

        // ==================== 内部辅助 ====================

        private const string DefaultProjectName = "手动创建";

        /// <summary>按名称获取项目主键，不存在则创建一个批次</summary>
        private async Task<int> EnsureProjectAsync(string projectName)
        {
            var projects = await _projectAppService.GetAllProjectsAsync();
            var matched = projects.FirstOrDefault(p =>
                string.Equals(p.ProjectName, projectName, StringComparison.OrdinalIgnoreCase));

            if (matched != null)
                return matched.Id;

            var projectId = await _projectAppService.CreateProjectAsync(
                projectName,
                string.Empty,
                Environment.MachineName,
                Environment.UserName,
                1);

            _logger.LogInformation("已创建手动创建项目: ProjectName={ProjectName}, ProjectId={ProjectId}",
                projectName, projectId);

            return projectId;
        }

        /// <summary>恢复被软删除的墙体</summary>
        private async Task RestoreAsync(long wallId, string operatorName)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();
            var entity = await db.Walls.FirstOrDefaultAsync(w => w.Id == wallId);
            if (entity is not { IsDeleted: true })
                return;

            entity.Restore(operatorName);
            await db.SaveChangesAsync();
        }

        /// <summary>标记数据来源为「手动创建」</summary>
        private async Task MarkAsManualAsync(long wallId, string operatorName)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();
            var entity = await db.Walls.FirstOrDefaultAsync(w => w.Id == wallId);
            if (entity == null)
                return;

            if (entity.SourceType == (int)WallSourceType.手动创建)
                return;

            entity.SetSourceType((int)WallSourceType.手动创建, operatorName);
            await db.SaveChangesAsync();
        }

        /// <summary>同步楼层（SyncBimData 不处理楼层）</summary>
        private async Task UpdateFloorAsync(long wallId, int floor, string operatorName)
        {
            if (floor <= 0)
                return;

            await using var db = await _dbFactory.CreateDbContextAsync();
            var entity = await db.Walls.FirstOrDefaultAsync(w => w.Id == wallId);
            if (entity == null || entity.Floor == floor)
                return;

            entity.SetFloor(floor, operatorName);
            await db.SaveChangesAsync();
        }
    }
}
