using Station.Services.OpcUa;
using Station.Security;
using CncStation.EntityFrameworkCore;
using CncStation.Models;
using CncStation.Models.Dtos;
using CncStation.Models.Entities;
using CncStation.Models.Enums;
using CncStation.MomWallData;
using CncStation.Plcs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace CncStation.Services.Application
{
    /// <summary>
    /// PLC 数据应用服务实现
    /// </summary>
    public class PlcDataAppService : IPlcDataAppService
    {
        private readonly IDbContextFactory<CncDbContext> _dbFactory;
        private readonly WorkstationAuthorization _authorization;
        private readonly ProductionManager.Services.TaskRevisionService _revisions;
        private readonly CncProductionJobs _jobs;
        private readonly IOpcUaService _opcUaService;
        private readonly ILogger<PlcDataAppService> _logger;

        public PlcDataAppService(
            IDbContextFactory<CncDbContext> dbFactory,
            WorkstationAuthorization authorization, IOpcUaService opcUaService, ILogger<PlcDataAppService> logger, CncProductionJobs jobs, ProductionManager.Services.TaskRevisionService revisions)
        {
            _jobs = jobs; _revisions=revisions;
            _authorization = authorization;
            _opcUaService = opcUaService;
            _dbFactory = dbFactory;
            _logger = logger;
        }

        /// <inheritdoc/>
        public async Task<WallInfoDto?> GetWallInfoAsync(string wallId)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();

            var wall = await WallLookup.FindAsync(db.Walls.AsNoTracking(), wallId);

            if (wall == null)
            {
                _logger.LogWarning("未查到墙体: WallId={WallId}", wallId);
                return null;
            }

            return new WallInfoDto
            {
                Id = wall.Id,
                CentralVersionId = wall.CentralVersionId, EffectiveRevisionId=wall.EffectiveRevisionId,
                WallId = wall.WallId,
                WallName = wall.WallName,
                SchemaVersion = wall.SchemaVersion,
                AuditStatus = wall.AuditStatus,
                ProjectName = wall.ProjectName,
                Floor = wall.Floor,
                BimJsonData = wall.BimJsonData,
                MomJsonData = wall.MomJsonData,
                PipelineStage = wall.PipelineStage.ToDisplayText(),
                PipelineStageText = wall.PipelineStage.ToDisplayText(),
                Priority = wall.Priority,
                ImportTime = wall.ImportTime,
                Status = wall.Status,
                StatusText = ((Models.ProcessStatus)wall.Status).ToDisplayText(),
                UpdatedBy = wall.UpdatedBy
            };
        }

        /// <inheritdoc/>
        public async Task<PlcGenerationResult> GeneratePlcInstructionsGroupedAsync(long wallId)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();

            var wall = await db.Walls
                .AsNoTracking()
                .FirstOrDefaultAsync(w => w.Id == wallId);

            if (wall == null)
                throw new InvalidOperationException($"墙体不存在: Id={wallId}");

            if (string.IsNullOrWhiteSpace(wall.MomJsonData))
                throw new InvalidOperationException(
                    "墙体的 MOM 数据尚未生成，无法计算 PLC 指令。\n\n" +
                    "请先在 WallListPage 中对该墙体【执行管线】操作，完成 BimJSON → MomJSON 转换后再试。");

            // ★ 用 System.Text.Json，匹配 Feature 基类上的 [JsonPolymorphic] / [JsonDerivedType]

            // ★ 正面：仅原点变换
            var momWallFront = DeserializeMomWall(wall.MomJsonData);
            momWallFront.ApplyOriginTransform();

            // 按切削面分类特征为正面/反面
            float wallThickness = momWallFront.Thickness;
            var frontFeatures = momWallFront.Features
                .Where(f => FeatureSideClassifier.IsFront(f, wallThickness))
                .ToList();

            // 记录反面特征 ID（在原始分类下属于反面的特征）
            var backFeatureIds = momWallFront.Features
                .Where(f => !FeatureSideClassifier.IsFront(f, wallThickness))
                .Select(f => f.Id)
                .ToHashSet();

            // ★ 反面：翻面 + 原点变换，按 ID 匹配选取反面特征（坐标为翻面后的值）
            var momWallBack = DeserializeMomWall(wall.MomJsonData);
            momWallBack.ApplyFlipAroundY();
            momWallBack.ApplyOriginTransform();

            var backFeatures = momWallBack.Features
                .Where(f => backFeatureIds.Contains(f.Id))
                .ToList();

            _logger.LogInformation(
                "PLC 特征分类: WallId={WallId}, 正面特征={FrontCount}, 反面特征={BackCount}",
                wallId, frontFeatures.Count, backFeatures.Count);

            // ★ 正反面分别生成 PLC 指令（正面 D=1，反面 D=5）
            var result = new PlcGenerationResult
            {
                FrontGroups = WallPlcConverter.ConvertGrouped(momWallFront, frontFeatures, 1, _logger),
                BackGroups = WallPlcConverter.ConvertGrouped(momWallBack, backFeatures, 5, _logger)
            };

            return result;
        }

        /// <summary>
        /// 从 JSON 反序列化 MomWall 并恢复 Face（Face 标记为 [JsonIgnore]，需从 InitialSide 重建）
        /// </summary>
        private MomWall DeserializeMomWall(string jsonData)
        {
            MomWall? momWall;
            try
            {
                momWall = JsonSerializer.Deserialize<MomWall>(jsonData, SharedJsonOptions.Instance);

                if (momWall != null)
                {
                    foreach (var f in momWall.Features)
                        f.RestoreFaceFromInitialSide();
                }
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException(
                    $"MomJsonData 反序列化失败，可能存在数据损坏。请重新执行管线操作。\n\n详情：{ex.Message}", ex);
            }

            if (momWall == null)
                throw new InvalidOperationException("MomJsonData 反序列化失败，可能存在数据损坏。请重新执行管线操作。");

            return momWall;
        }

        /// <inheritdoc/>
        public async Task<List<PlcInstructionEntity>> LoadInstructionsAsync(long wallId)
        {
            await using var db = await _dbFactory.CreateDbContextAsync();

            return await db.Set<PlcInstructionEntity>()
                .AsNoTracking()
                .Where(i => i.WallId == wallId && db.Walls.Any(w=>w.Id==wallId && w.EffectiveRevisionId==i.RevisionId))
                .OrderBy(i => i.SortOrder)
                .ToListAsync();
        }

        public async Task<int> SendAsync(long wallId, IReadOnlyList<PlcInstructionDto> instructions, long? expectedVersion, long? expectedRevision=null, int? startInstruction=null)
        {
            var actor = await _authorization.RequireAsync(Permission.PlcSend);
            if (instructions.Count == 0) throw new InvalidOperationException("没有可下发的 PLC 指令。");

            await using var db = await _dbFactory.CreateDbContextAsync();
            var job = await db.Walls.SingleAsync(w => w.Id == wallId && !w.IsDeleted);
            if (job.CentralVersionId != expectedVersion || job.EffectiveRevisionId!=expectedRevision || expectedVersion == null)
                throw new InvalidOperationException("墙体版本已变更，请重新加载指令。");
            var task = await _jobs.TaskForAsync(job);
            if (task.Status != ProductionManager.ProcessTaskStatus.Ready &&
                !(task.Status == ProductionManager.ProcessTaskStatus.InProgress && ProductionManager.CncStationIdentity.Matches(task.StationName)))
                throw new InvalidOperationException("CNC 任务尚未到达或已结束。");

            if (expectedRevision!=null && job.PipelineStage!=PipelineStage.Ready) throw new InvalidOperationException("修订后须重新预检并生成指令。");
            if(startInstruction is int start && (start<1 || start>instructions.Count))throw new ArgumentOutOfRangeException(nameof(startInstruction));
            const string prefix = "ns=2;s=unit/MCCUnit_35.InDATA_CNC_P.Line_Def";
            var nodeValues = new Dictionary<string, object>();
            for (var index = (startInstruction??1)-1; index < instructions.Count; index++)
            {
                var instruction = instructions[index];
                var row = $"{prefix}[{index}]";
                nodeValues.Add($"{row}.T", instruction.T);
                nodeValues.Add($"{row}.F", instruction.F);
                nodeValues.Add($"{row}.D", instruction.D);
                nodeValues.Add($"{row}.X0", instruction.X0);
                nodeValues.Add($"{row}.Y0", instruction.Y0);
                nodeValues.Add($"{row}.Z0", instruction.Z0);
                nodeValues.Add($"{row}.X1", instruction.X1);
                nodeValues.Add($"{row}.Y1", instruction.Y1);
                nodeValues.Add($"{row}.Z1", instruction.Z1);
            }

            var groupId = Guid.NewGuid().ToString();
            await using var lease=await _revisions.AcquireDispatchLeaseAsync(task.Id);
            var dispatch=await _revisions.BeginDispatchAsync(task.Id,expectedVersion.Value,expectedRevision,groupId,startInstruction);
            try { await _opcUaService.WriteNodesAsync(nodeValues, _authorization.SessionCancellation); }
            catch { await _revisions.FinishDispatchAsync(dispatch,false); throw; }
            _logger.LogInformation(
                "PLC 写入已确认: WallId={WallId}, NodeCount={NodeCount}, GroupId={GroupId}, UserId={UserId}, Username={Username}",
                wallId, nodeValues.Count, groupId, actor.Id, actor.Username);

            db.OpcWriteRecords.AddRange(nodeValues.Select(node =>
                new OpcWriteRecordEntity(wallId, groupId, node.Key, node.Value.ToString() ?? string.Empty) { DispatchId=dispatch, ProcessTaskId = task.Id, OperatorId = actor.Id }));
            try
            {
                await db.SaveChangesAsync();
                await _revisions.FinishDispatchAsync(dispatch,true);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("PLC 已确认写入，但下发记录保存失败。请核对设备后再操作。", ex);
            }
            return nodeValues.Count;
        }

        /// <inheritdoc/>
        public async Task SaveDraftAsync(long wallId, List<PlcInstructionEntity> instructions, string updatedBy, long? expectedVersion, long? expectedRevision=null)
        {
            updatedBy = (await _authorization.RequireAsync(Permission.PlcDraft)).Username;
            await using var db = await _dbFactory.CreateDbContextAsync();

            var now = DateTime.Now;

            var wall = await db.Walls.SingleAsync(w => w.Id == wallId);
            if (wall.CentralVersionId != expectedVersion || wall.EffectiveRevisionId!=expectedRevision) throw new InvalidOperationException("墙体版本已变更，请重新加载。");
            // 1. 删除该墙体所有旧指令
            db.PlcInstructions.RemoveRange(await db.PlcInstructions.Where(i => i.WallId == wallId).ToListAsync());
            db.Entry(wall).Property(w => w.CentralVersionId).IsModified = true;

            // 2. 批量插入新指令（Id 由数据库自增生成）
            int sortOrder = 0;
            foreach (var item in instructions)
            {
                db.Set<PlcInstructionEntity>().Add(new PlcInstructionEntity
                {
                    WallId = wallId, RevisionId=expectedRevision,
                    T = item.T,
                    F = item.F,
                    D = item.D,
                    X0 = item.X0,
                    Y0 = item.Y0,
                    Z0 = item.Z0,
                    X1 = item.X1,
                    Y1 = item.Y1,
                    Z1 = item.Z1,
                    SortOrder = sortOrder++,
                    Side = item.Side,
                    HandlerName = item.HandlerName,
                    FeatureName = item.FeatureName,
                    Description = item.Description,
                    UpdatedBy = updatedBy,
                    UpdatedAt = now
                });
            }

            await db.SaveChangesAsync();
            _logger.LogInformation("保存PLC指令草稿: WallId={WallId}, 指令数={Count}", wallId, instructions.Count);
        }
    }
}
