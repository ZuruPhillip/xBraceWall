using CncWallStation.Models;

namespace CncWallStation.Models.Dtos
{
    /// <summary>
    /// 报表查询条件（项目名模糊、楼层、导入时间区间）
    /// </summary>
    public class ReportQueryInput
    {
        /// <summary>项目名称关键词（模糊匹配 Wall.ProjectName）</summary>
        public string? ProjectKeyword { get; set; }

        /// <summary>楼层（null 表示全部楼层）</summary>
        public int? Floor { get; set; }

        /// <summary>开始生产时间起（含当日 00:00，对应 Wall.StartProductionTime）</summary>
        public DateTime? StartProductionFrom { get; set; }

        /// <summary>结束生产时间止（含当日，对应 Wall.EndProductionTime，内部按次日 00:00 开区间处理）</summary>
        public DateTime? EndProductionTo { get; set; }
    }

    /// <summary>
    /// 报表状态口径常量
    /// </summary>
    public static class ReportStatusCatalog
    {
        /// <summary>全部加工状态（与 ProcessStatus 枚举一一对应）</summary>
        public static readonly int[] AllStatuses =
        {
            (int)ProcessStatus.待校验,
            (int)ProcessStatus.待加工,
            (int)ProcessStatus.加工中,
            (int)ProcessStatus.异常,
            (int)ProcessStatus.暂停,
            (int)ProcessStatus.中止,
            (int)ProcessStatus.待质检,
            (int)ProcessStatus.已质检,
            (int)ProcessStatus.已完成
        };

        /// <summary>计入「完成」的状态：已质检 + 已完成</summary>
        public static readonly int[] CompletedStatuses =
        {
            (int)ProcessStatus.已质检,
            (int)ProcessStatus.已完成
        };

        /// <summary>是否为已知状态</summary>
        public static bool IsKnown(int status) => Array.IndexOf(AllStatuses, status) >= 0;
    }

    /// <summary>
    /// 单个项目的墙体统计
    /// </summary>
    public class ProjectWallStatisticsDto
    {
        /// <summary>项目名称（Wall.ProjectName，空字符串表示未命名）</summary>
        public string ProjectName { get; set; } = string.Empty;

        /// <summary>该项目墙体总数（不含软删除）</summary>
        public int TotalCount { get; set; }

        /// <summary>各状态墙体数量：key = ProcessStatus 数值</summary>
        public Dictionary<int, int> StatusCounts { get; set; } = new();

        /// <summary>完成数 = 已质检 + 已完成</summary>
        public int CompletedCount => ReportStatusCatalog.CompletedStatuses.Sum(GetStatusCount);

        /// <summary>完成率（0~100，保留 1 位小数；总数为 0 时返回 0）</summary>
        public double CompletionRate => TotalCount <= 0
            ? 0d
            : Math.Round(CompletedCount * 100d / TotalCount, 1, MidpointRounding.AwayFromZero);

        /// <summary>取指定状态的墙体数量（缺失补 0）</summary>
        public int GetStatusCount(int status) =>
            StatusCounts.TryGetValue(status, out var count) ? count : 0;

        /// <summary>累加一个状态分组计数</summary>
        public void AddStatusCount(int status, int count)
        {
            StatusCounts[status] = GetStatusCount(status) + count;
            TotalCount += count;
        }
    }

    /// <summary>
    /// 报表总览：项目明细 + 汇总指标（汇总值由同一批分组结果累加，不二次查询）
    /// </summary>
    public class ReportOverviewDto
    {
        /// <summary>项目统计明细（按墙体总数降序）</summary>
        public List<ProjectWallStatisticsDto> Projects { get; set; } = new();

        /// <summary>各状态墙体合计：key = ProcessStatus 数值</summary>
        public Dictionary<int, int> StatusTotals { get; set; } = new();

        /// <summary>项目数</summary>
        public int ProjectCount => Projects.Count;

        /// <summary>墙体总数</summary>
        public int TotalWallCount => Projects.Sum(p => p.TotalCount);

        /// <summary>完成墙体合计</summary>
        public int CompletedWallCount => Projects.Sum(p => p.CompletedCount);

        /// <summary>整体完成率（加权口径，非各行完成率的平均）</summary>
        public double OverallCompletionRate => TotalWallCount <= 0
            ? 0d
            : Math.Round(CompletedWallCount * 100d / TotalWallCount, 1, MidpointRounding.AwayFromZero);

        /// <summary>取指定状态的墙体合计（缺失补 0）</summary>
        public int GetStatusTotal(int status) =>
            StatusTotals.TryGetValue(status, out var count) ? count : 0;
    }
}
