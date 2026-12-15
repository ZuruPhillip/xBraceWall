using BimWallData.VersionMappers;
using XBrace.Station.Security;
using XBrace.Station.Localization;
using CncWallStation.EntityFrameworkCore;
using CncWallStation.Models.Dtos;
using CncWallStation.Models.Entities;
using CncWallStation.Models.Enums;
using CncWallStation.Services.ManualWall;
using CncWallStation.Services.ManualWall.Versions;
using CncWallStation.VersionMappers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CncWallStation.Services.Application
{
    /// <summary>
    /// 「手动创建」页面应用服务实现。
    ///
    /// 职责划分：
    ///   • JSON 反解/生成交给版本编辑器（<see cref="IBimWallEditor"/>）：
    ///     V000 走 <see cref="BimWallJsonBuilder"/> 全量重建，V001/V002 走补丁写回；
    ///   • 墙体读写复用 <see cref="IWallAppService"/> 与 <see cref="IProjectAppService"/>；
    ///   • 列表查询因需要「关键字 OR 模糊匹配 + 来源过滤 + 排除软删除」，直接走
    ///     <see cref="IDbContextFactory{AppDbContext}"/> 做投影查询，避免取大字段。
    /// </summary>
    public class ManualWallAppService : IManualWallAppService
    {
        private readonly IDbContextFactory<AppDbContext> _dbFactory;
        private readonly IWallAppService _wallAppService;
        private readonly IProjectAppService _projectAppService;
        private readonly IPipelineService _pipelineService;
        private readonly BimWallEditorRegistry _editorRegistry;
        private readonly WorkstationAuthorization _authorization;
        private readonly ILogger<ManualWallAppService> _logger;

        public ManualWallAppService(
            IDbContextFactory<AppDbContext> dbFactory,
            IWallAppService wallAppService,
            IProjectAppService projectAppService,
            IPipelineService pipelineService,
            BimWallEditorRegistry editorRegistry,
            WorkstationAuthorization authorization, ILogger<ManualWallAppService> logger)
        {
            _authorization = authorization;
            _dbFactory = dbFactory;
            _wallAppService = wallAppService;
            _projectAppService = projectAppService;
            _pipelineService = pipelineService;
            _editorRegistry = editorRegistry;
            _logger = logger;
        }

        // ==================== 项目下拉 ====================

        /// <summary>读取并格式化本地化文案（键名见 Strings.resx）</summary>
        private static string L(string key, params object?[] args)
            => string.Format(LocalizationService.Instance[key], args);

        public async Task<List<ProjectDto>> GetProjectsAsync()
        {
            var projects = await _projectAppService.GetAllProjectsAsync();

            // 项目可能因历史导入/手工创建产生同名重复记录，下拉菜单按名称合并展示，
            // 保留 Id 最小的记录（同名的其余记录仍可在数据库中通过名称检索到）
            return projects
                .Where(p => !string.IsNullOrWhiteSpace(p.ProjectName))
                .GroupBy(p => p.ProjectName.Trim(), StringComparer.OrdinalIgnoreCase)
                .Select(g => g.OrderBy(p => p.Id).First())
                .OrderByDescending(p => p.ImportTime)
                .ToList();
        }

        // ==================== 查询 ====================

        public async Task<PagedResultDto<WallDto>> QueryWallsAsync(
            string? keyword, string? projectName, WallSourceType? sourceType, int page, int pageSize)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();

            var query = db.Walls.AsNoTracking().Where(w => !w.IsDeleted);

            if (sourceType.HasValue)
            {
                var sourceValue = (int)sourceType.Value;
                query = query.Where(w => w.SourceType == sourceValue);
            }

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

        // ==================== 载入草稿 ====================

        public async Task<ManualWallLoadResult> TryLoadDraftAsync(long wallId)
        {
            var detail = await _wallAppService.GetDetailAsync(wallId);
            if (detail == null)
                return new ManualWallLoadResult { Message = L("Manual_Err_WallNotFound", wallId) };

            string version;
            try
            {
                version = BimDataVersionResolver.ResolveVersion(detail.BimJsonData);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "解析 BimJson 版本失败: WallId={WallId}, EntityId={Id}", detail.WallId, wallId);
                return new ManualWallLoadResult { Message = L("Manual_Err_ParseVersion", ex.Message) };
            }

            var editor = _editorRegistry.Resolve(version);
            if (editor == null)
            {
                return new ManualWallLoadResult
                {
                    UnsupportedVersion = true,
                    SchemaVersion = version,
                    Message = L("Manual_Err_VersionUnsupportedEdit", version)
                };
            }

            ManualWallConfig config;
            try
            {
                config = editor.Read(detail.BimJsonData);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "BimJson 反解失败: WallId={WallId}, Version={Version}", detail.WallId, version);
                return new ManualWallLoadResult
                {
                    SchemaVersion = version,
                    Message = L("Manual_Err_ReadBimJson", ex.Message)
                };
            }

            // 数据库字段优先（BimJson 中可能缺少名称/楼层）
            config.EntityId = detail.Id;
            config.WallId = detail.WallId;
            config.WallName = detail.WallName;
            config.ProjectName = detail.ProjectName;
            config.Floor = detail.Floor;

            _logger.LogInformation(
                "载入墙体草稿: WallId={WallId}, Version={Version}, Columns={Columns}, Holes={Holes}",
                detail.WallId, version, config.Columns.Count, config.PositioningHoles.Count);

            return new ManualWallLoadResult
            {
                Success = true,
                SchemaVersion = version,
                Message = L("Manual_Status_Loaded", detail.WallId, version),
                Draft = new ManualWallDraft
                {
                    Config = config,
                    SchemaVersion = version,
                    SourceJson = detail.BimJsonData,
                    Capabilities = editor.Capabilities
                }
            };
        }

        // ==================== 保存 ====================

        public Task<ManualWallSaveResult> SaveAsync(ManualWallConfig config) =>
            SaveDraftAsync(new ManualWallDraft
            {
                Config = config,
                SchemaVersion = ManualWallDefaults.SchemaVersion
            });

        public async Task<ManualWallSaveResult> SaveDraftAsync(ManualWallDraft draft)
        {
            var operatorName = (await _authorization.RequireAsync(Permission.EditWall)).Username;
            if (draft?.Config == null)
                return new ManualWallSaveResult { Success = false, Message = L("Manual_Err_ConfigEmpty") };

            var config = draft.Config;
            var editor = _editorRegistry.Resolve(draft.SchemaVersion);
            if (editor == null)
            {
                return new ManualWallSaveResult
                {
                    Success = false,
                    Message = L("Manual_Err_VersionUnsupportedSave", draft.SchemaVersion)
                };
            }

            var errors = editor.Validate(config);
            if (errors.Count > 0)
            {
                return new ManualWallSaveResult
                {
                    Success = false,
                    Message = L("Manual_Err_DataValidation"),
                    Errors = errors
                };
            }

            var wallId = config.WallId.Trim();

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
                    Message = L("Manual_Err_EnsureProject", ex.Message)
                };
            }

            // ── 定位已有记录：优先按实体主键，其次按 WallId ──
            WallDetailDto? existing;
            if (config.EntityId > 0)
            {
                existing = await _wallAppService.GetDetailAsync(config.EntityId);
                if (existing == null)
                {
                    return new ManualWallSaveResult
                    {
                        Success = false,
                        Message = L("Manual_Err_WallNotFoundRefresh", config.EntityId)
                    };
                }

                // WallId 是 BimJson.id 与数据库记录的唯一标识，重命名需要专门的迁移流程
                if (!string.Equals(existing.WallId, wallId, StringComparison.Ordinal))
                {
                    return new ManualWallSaveResult
                    {
                        Success = false,
                        Message = L("Manual_Err_WallIdImmutable")
                    };
                }
            }
            else
            {
                existing = await _wallAppService.GetDetailByWallIdAsync(wallId, projectName);

                // 项目存在同名重复记录，按名称比较避免误判冲突
                if (existing != null
                    && !string.Equals(existing.ProjectName?.Trim(), projectName, StringComparison.OrdinalIgnoreCase))
                {
                    return new ManualWallSaveResult
                    {
                        Success = false,
                        Message = L("Manual_Err_WallIdOccupied", wallId, existing.ProjectName)
                    };
                }
            }

            if (existing != null && existing.AuditStatus == (int)AuditStatus.已审核)
            {
                return new ManualWallSaveResult
                {
                    Success = false,
                    Message = L("Manual_Err_WallIdAudited", wallId)
                };
            }

            // 新建墙体固定写入 V000；已有墙体沿用原版本
            var schemaVersion = existing == null ? ManualWallDefaults.SchemaVersion : draft.SchemaVersion;

            string bimJson;
            try
            {
                bimJson = existing == null
                    ? BimWallJsonBuilder.Build(config)
                    : editor.Write(draft.SourceJson ?? existing.BimJsonData, config);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "生成 BimWallJson 失败: WallId={WallId}, Version={Version}", wallId, schemaVersion);
                return new ManualWallSaveResult
                {
                    Success = false,
                    Message = L("Manual_Err_BuildBimJson", ex.Message)
                };
            }

            try
            {
                if (existing != null)
                {
                    // 同 ID 的历史软删除记录：先恢复，避免保存后墙体在清单中不可见
                    if (existing.IsDeleted)
                        await RestoreAsync(existing.Id, operatorName);

                    // 保留原来源（自动导入/手动创建），仅同步 BimData 与楼层
                    await _wallAppService.SyncBimDataAsync(
                        existing.Id, bimJson, schemaVersion, config.WallName, operatorName, config.Floor);
                    await UpdateFloorAsync(existing.Id, config.Floor, operatorName);

                    _logger.LogInformation(
                        "墙体已更新: WallId={WallId}, EntityId={Id}, Version={Version}, Source={Source}",
                        wallId, existing.Id, schemaVersion, existing.SourceType);

                    return new ManualWallSaveResult
                    {
                        Success = true,
                        EntityId = existing.Id,
                        IsUpdated = true,
                        BimJsonData = bimJson,
                        Message = L("Manual_Status_Updated", wallId, schemaVersion)
                    };
                }

                var entity = new WallEntity(
                    projectId,
                    wallId,
                    projectName,
                    config.Floor <= 0 ? 1 : config.Floor,
                    bimJson,
                    config.WallName,
                    schemaVersion,
                    (int)WallSourceType.手动创建);

                await _wallAppService.InsertManyAsync(new List<WallEntity> { entity });

                _logger.LogInformation(
                    "手动墙体已创建: WallId={WallId}, Project={Project}, Version={Version}",
                    wallId, projectName, schemaVersion);

                return new ManualWallSaveResult
                {
                    Success = true,
                    EntityId = entity.Id,
                    IsUpdated = false,
                    BimJsonData = bimJson,
                    Message = L("Manual_Status_Saved", wallId)
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "保存墙体失败: WallId={WallId}, Version={Version}", wallId, schemaVersion);
                return new ManualWallSaveResult
                {
                    Success = false,
                    Message = L("Manual_Err_SaveFailedDetail", ex.Message)
                };
            }
        }

        // ==================== 删除 ====================

        public async Task<bool> DeleteAsync(long wallId)
        {
            var actor = await _authorization.RequireAsync(Permission.EditWall);
            try
            {
                await _wallAppService.SoftDeleteAsync(wallId, actor.Username);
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

        // ==================== 预览 ====================

        public string BuildPreview(ManualWallDraft draft)
        {
            if (draft?.Config == null)
                throw new ArgumentNullException(nameof(draft));

            var editor = _editorRegistry.Resolve(draft.SchemaVersion)
                         ?? throw new InvalidOperationException(
                             L("Manual_Err_VersionUnsupportedPreview", draft.SchemaVersion));

            // 新建（无原始 JSON）按 V000 生成完整结构
            if (string.IsNullOrWhiteSpace(draft.SourceJson))
                return BimWallJsonBuilder.Build(draft.Config);

            return editor.Write(draft.SourceJson, draft.Config);
        }

        public string BuildPreview(ManualWallConfig config) => BimWallJsonBuilder.Build(config);

        // ==================== 内部辅助 ====================

        private const string DefaultProjectName = "手动创建";

        /// <summary>按名称获取项目主键，不存在则创建一个批次</summary>
        private async Task<int> EnsureProjectAsync(string projectName)
        {
            var projects = await _projectAppService.GetAllProjectsAsync();

            // 同名项目可能有多条记录（历史导入/手工创建），统一取 Id 最小的一条
            var matched = projects
                .Where(p => string.Equals(p.ProjectName?.Trim(), projectName, StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p.Id)
                .FirstOrDefault();

            if (matched != null)
                return matched.Id;

            var projectId = await _projectAppService.CreateProjectAsync(
                projectName,
                string.Empty,
                Environment.MachineName,
                string.Empty,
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
