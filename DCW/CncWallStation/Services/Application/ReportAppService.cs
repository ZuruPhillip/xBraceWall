using System.Diagnostics;
using CncWallStation.EntityFrameworkCore;
using CncWallStation.Models.Dtos;
using CncWallStation.Models.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CncWallStation.Services.Application
{
    /// <summary>
    /// 报表分析应用服务实现
    /// - 聚合在数据库侧完成（GROUP BY ProjectName, Status），只投影 3 列
    /// - 软删除由 Wall 的全局查询过滤器自动排除
    /// </summary>
    public class ReportAppService : IReportAppService
    {
        private readonly IDbContextFactory<AppDbContext> _dbFactory;
        private readonly ILogger<ReportAppService> _logger;

        public ReportAppService(
            IDbContextFactory<AppDbContext> dbFactory,
            ILogger<ReportAppService> logger)
        {
            _dbFactory = dbFactory;
            _logger = logger;
        }

        /// <inheritdoc/>
        public async Task<ReportOverviewDto> GetOverviewAsync(
            ReportQueryInput input, CancellationToken cancellationToken = default)
        {
            var projects = await LoadProjectStatisticsAsync(input, cancellationToken);

            var overview = new ReportOverviewDto { Projects = projects };

            foreach (var project in projects)
            {
                foreach (var status in ReportStatusCatalog.AllStatuses)
                {
                    var count = project.GetStatusCount(status);
                    if (count > 0)
                    {
                        overview.StatusTotals[status] =
                            overview.GetStatusTotal(status) + count;
                    }
                }
            }

            return overview;
        }

        /// <inheritdoc/>
        public Task<List<ProjectWallStatisticsDto>> GetAllForExportAsync(
            ReportQueryInput input, CancellationToken cancellationToken = default)
            => LoadProjectStatisticsAsync(input, cancellationToken);

        /// <inheritdoc/>
        public async Task<List<int>> GetFloorsAsync(CancellationToken cancellationToken = default)
        {
            await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

            return await db.Walls
                .AsNoTracking()
                .Select(w => w.Floor)
                .Distinct()
                .OrderBy(f => f)
                .ToListAsync(cancellationToken);
        }

        // ==================== 内部实现 ====================

        /// <summary>
        /// 执行一次分组统计并透视成项目行
        /// </summary>
        private async Task<List<ProjectWallStatisticsDto>> LoadProjectStatisticsAsync(
            ReportQueryInput input, CancellationToken cancellationToken)
        {
            var stopwatch = Stopwatch.StartNew();

            await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

            // 仅投影 ProjectName / Status / Count 三列，绝不加载 BimJsonData、MomJsonData
            var rows = await BuildFilteredQuery(db, input)
                .GroupBy(w => new { w.ProjectName, w.Status })
                .Select(g => new
                {
                    g.Key.ProjectName,
                    g.Key.Status,
                    Count = g.Count()
                })
                .ToListAsync(cancellationToken);

            var byProject = new Dictionary<string, ProjectWallStatisticsDto>(StringComparer.Ordinal);

            foreach (var row in rows)
            {
                var projectName = row.ProjectName ?? string.Empty;
                if (!byProject.TryGetValue(projectName, out var dto))
                {
                    dto = new ProjectWallStatisticsDto { ProjectName = projectName };
                    byProject[projectName] = dto;
                }

                dto.AddStatusCount(row.Status, row.Count);
            }

            var projects = byProject.Values
                .OrderByDescending(p => p.TotalCount)
                .ThenBy(p => p.ProjectName, StringComparer.Ordinal)
                .ToList();

            stopwatch.Stop();

            _logger.LogInformation(
                "报表统计完成: 项目数={ProjectCount}, 墙体数={WallCount}, 分组数={GroupCount}, 耗时={Elapsed}ms, 筛选(关键词={Keyword}, 楼层={Floor}, 开始生产={From}, 结束生产={To})",
                projects.Count,
                projects.Sum(p => p.TotalCount),
                rows.Count,
                stopwatch.ElapsedMilliseconds,
                input.ProjectKeyword,
                input.Floor,
                input.StartProductionFrom,
                input.EndProductionTo);

            return projects;
        }

        /// <summary>
        /// 构建带筛选条件的墙体查询（列表、汇总、导出共用，保证口径一致）
        /// </summary>
        private static IQueryable<WallEntity> BuildFilteredQuery(AppDbContext db, ReportQueryInput input)
        {
            var query = db.Walls.AsNoTracking();

            // 未填写任何生产时间条件时，不做时间过滤：该项目的全部墙体都参与统计。
            // 一旦填写开始或结束生产时间，则先剔除两者同时为空的墙体；
            // 只填了一方的墙体（另一方为空）仍然计入结果。
            var hasTimeFilter = input.StartProductionFrom.HasValue || input.EndProductionTo.HasValue;
            if (hasTimeFilter)
            {
                query = query.Where(w => w.StartProductionTime != null || w.EndProductionTime != null);
            }

            if (!string.IsNullOrWhiteSpace(input.ProjectKeyword))
            {
                var keyword = input.ProjectKeyword.Trim();
                query = query.Where(w => w.ProjectName.Contains(keyword));
            }

            if (input.Floor.HasValue)
            {
                var floor = input.Floor.Value;
                query = query.Where(w => w.Floor == floor);
            }

            if (input.StartProductionFrom.HasValue)
            {
                // 开始生产时间起。该字段可空：未开始生产的墙体（NULL）不被排除，仍计入结果
                var from = input.StartProductionFrom.Value.Date;
                query = query.Where(w => w.StartProductionTime == null || w.StartProductionTime >= from);
            }

            if (input.EndProductionTo.HasValue)
            {
                // 结束生产时间止，含结束当天：按次日 00:00 开区间。
                // 该字段可空：未结束生产的墙体（NULL）不被排除，仍计入结果
                var toExclusive = input.EndProductionTo.Value.Date.AddDays(1);
                query = query.Where(w => w.EndProductionTime == null || w.EndProductionTime < toExclusive);
            }

            return query;
        }
    }
}
