using CncWallStation.Models.Dtos;

namespace CncWallStation.Services.Application
{
    /// <summary>
    /// 报表分析应用服务接口（只读统计）
    /// </summary>
    public interface IReportAppService
    {
        /// <summary>
        /// 按项目统计墙体数量、状态分布与完成率（含汇总指标）
        /// </summary>
        Task<ReportOverviewDto> GetOverviewAsync(ReportQueryInput input, CancellationToken cancellationToken = default);

        /// <summary>
        /// 导出用全量项目统计（不受分页限制，筛选条件与列表一致）
        /// </summary>
        Task<List<ProjectWallStatisticsDto>> GetAllForExportAsync(ReportQueryInput input, CancellationToken cancellationToken = default);

        /// <summary>
        /// 获取可选楼层列表（去重升序）
        /// </summary>
        Task<List<int>> GetFloorsAsync(CancellationToken cancellationToken = default);
    }
}
