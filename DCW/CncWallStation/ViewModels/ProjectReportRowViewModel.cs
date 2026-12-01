using CncWallStation.Localization;
using CncWallStation.Models;
using CncWallStation.Models.Dtos;

namespace CncWallStation.ViewModels
{
    /// <summary>
    /// 报表明细表行（一个项目一行，状态数量平铺为独立列便于绑定）
    /// </summary>
    public class ProjectReportRowViewModel
    {
        /// <summary>项目名称原始值</summary>
        public string ProjectName { get; init; } = string.Empty;

        /// <summary>项目名称显示值（空名称回退为「未命名项目」）</summary>
        public string ProjectNameDisplay => string.IsNullOrWhiteSpace(ProjectName)
            ? LocalizationService.Instance["Report_UnnamedProject"]
            : ProjectName;

        /// <summary>墙体总数</summary>
        public int TotalCount { get; init; }

        /// <summary>完成数（已质检 + 已完成）</summary>
        public int CompletedCount { get; init; }

        /// <summary>完成率（0~100）</summary>
        public double CompletionRate { get; init; }

        /// <summary>完成率显示文本</summary>
        public string CompletionRateText => CompletionRate.ToString("0.0") + "%";

        /// <summary>待校验数量</summary>
        public int PendingCount { get; init; }

        /// <summary>待加工数量</summary>
        public int QueuedCount { get; init; }

        /// <summary>加工中数量</summary>
        public int ProcessingCount { get; init; }

        /// <summary>异常数量</summary>
        public int ErrorCount { get; init; }

        /// <summary>暂停数量</summary>
        public int PausedCount { get; init; }

        /// <summary>中止数量</summary>
        public int AbortedCount { get; init; }

        /// <summary>待质检数量</summary>
        public int QcPendingCount { get; init; }

        /// <summary>已质检数量</summary>
        public int QcPassedCount { get; init; }

        /// <summary>已完成数量</summary>
        public int FinishedCount { get; init; }

        /// <summary>由 DTO 构造行模型</summary>
        public static ProjectReportRowViewModel FromDto(ProjectWallStatisticsDto dto)
        {
            return new ProjectReportRowViewModel
            {
                ProjectName = dto.ProjectName,
                TotalCount = dto.TotalCount,
                CompletedCount = dto.CompletedCount,
                CompletionRate = dto.CompletionRate,
                PendingCount = dto.GetStatusCount((int)ProcessStatus.待校验),
                QueuedCount = dto.GetStatusCount((int)ProcessStatus.待加工),
                ProcessingCount = dto.GetStatusCount((int)ProcessStatus.加工中),
                ErrorCount = dto.GetStatusCount((int)ProcessStatus.异常),
                PausedCount = dto.GetStatusCount((int)ProcessStatus.暂停),
                AbortedCount = dto.GetStatusCount((int)ProcessStatus.中止),
                QcPendingCount = dto.GetStatusCount((int)ProcessStatus.待质检),
                QcPassedCount = dto.GetStatusCount((int)ProcessStatus.已质检),
                FinishedCount = dto.GetStatusCount((int)ProcessStatus.已完成)
            };
        }
    }
}
