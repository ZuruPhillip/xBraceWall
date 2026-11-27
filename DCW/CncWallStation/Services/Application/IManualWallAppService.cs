using CncWallStation.Models.Dtos;
using CncWallStation.Services.ManualWall;

namespace CncWallStation.Services.Application
{
    /// <summary>
    /// 「手动创建」页面应用服务：负责手动墙体的生成、查询、保存、删除与转换。
    /// </summary>
    public interface IManualWallAppService
    {
        /// <summary>获取已有项目下拉列表</summary>
        Task<List<ProjectDto>> GetProjectsAsync();

        /// <summary>分页查询手动创建的墙体（SourceType=1）</summary>
        /// <param name="keyword">关键字（墙体ID / 墙体名称 / 项目名称 模糊匹配）</param>
        /// <param name="projectName">项目名称（精确匹配，null 表示不过滤）</param>
        Task<PagedResultDto<WallDto>> QueryManualWallsAsync(
            string? keyword, string? projectName, int page, int pageSize);

        /// <summary>按主键加载墙体详情</summary>
        Task<WallDetailDto?> GetDetailAsync(long wallId);

        /// <summary>按主键加载并反解为手动创建配置</summary>
        Task<ManualWallConfig?> LoadConfigAsync(long wallId);

        /// <summary>保存手动墙体（新增或同步更新）</summary>
        Task<ManualWallSaveResult> SaveAsync(ManualWallConfig config);

        /// <summary>软删除手动墙体</summary>
        Task<bool> DeleteAsync(long wallId);

        /// <summary>执行 Bim→Mom 管线转换</summary>
        Task<PipelineResult> ConvertAsync(long wallId);

        /// <summary>生成 BimWallJson 预览文本</summary>
        string BuildPreview(ManualWallConfig config);
    }

    /// <summary>手动墙体保存结果</summary>
    public class ManualWallSaveResult
    {
        /// <summary>是否保存成功</summary>
        public bool Success { get; set; }

        /// <summary>墙体主键（保存成功后有效）</summary>
        public long EntityId { get; set; }

        /// <summary>是否为更新已有记录</summary>
        public bool IsUpdated { get; set; }

        /// <summary>结果提示（成功或失败原因）</summary>
        public string Message { get; set; } = string.Empty;

        /// <summary>校验错误列表</summary>
        public List<string> Errors { get; set; } = new();
    }
}
