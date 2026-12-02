using CncWallStation.Models.Dtos;
using CncWallStation.Models.Enums;
using CncWallStation.Services.ManualWall;
using CncWallStation.Services.ManualWall.Versions;

namespace CncWallStation.Services.Application
{
    /// <summary>
    /// 「手动创建」页面应用服务：负责墙体的生成、查询、载入、保存、删除与转换。
    /// </summary>
    public interface IManualWallAppService
    {
        /// <summary>获取已有项目下拉列表</summary>
        Task<List<ProjectDto>> GetProjectsAsync();

        /// <summary>
        /// 分页查询墙体清单（排除软删除）。
        /// </summary>
        /// <param name="keyword">关键字（墙体ID / 墙体名称 / 项目名称 模糊匹配）</param>
        /// <param name="projectName">项目名称（精确匹配，null 表示不过滤）</param>
        /// <param name="sourceType">数据来源（null 表示全部）</param>
        Task<PagedResultDto<WallDto>> QueryWallsAsync(
            string? keyword, string? projectName, WallSourceType? sourceType, int page, int pageSize);

        /// <summary>按主键加载墙体详情</summary>
        Task<WallDetailDto?> GetDetailAsync(long wallId);

        /// <summary>
        /// 按主键载入编辑草稿：按 JSON schema 版本选择编辑器反解，
        /// 版本未注册时返回 <see cref="ManualWallLoadResult.UnsupportedVersion"/>。
        /// </summary>
        Task<ManualWallLoadResult> TryLoadDraftAsync(long wallId);

        /// <summary>按草稿保存（新增或更新）；已有墙体保留原 schema 版本与来源</summary>
        Task<ManualWallSaveResult> SaveDraftAsync(ManualWallDraft draft);

        /// <summary>保存 V000 手动墙体（兼容旧调用）</summary>
        Task<ManualWallSaveResult> SaveAsync(ManualWallConfig config);

        /// <summary>软删除墙体</summary>
        Task<bool> DeleteAsync(long wallId);

        /// <summary>执行 Bim→Mom 管线转换</summary>
        Task<PipelineResult> ConvertAsync(long wallId);

        /// <summary>按草稿版本生成 BimWallJson 预览文本</summary>
        string BuildPreview(ManualWallDraft draft);

        /// <summary>生成 V000 BimWallJson 预览文本（兼容旧调用）</summary>
        string BuildPreview(ManualWallConfig config);
    }

    /// <summary>手动墙体载入结果</summary>
    public class ManualWallLoadResult
    {
        /// <summary>是否载入成功</summary>
        public bool Success { get; set; }

        /// <summary>载入成功时的编辑草稿</summary>
        public ManualWallDraft? Draft { get; set; }

        /// <summary>BimJson 的 schema 版本号（未注册时也会返回）</summary>
        public string SchemaVersion { get; set; } = string.Empty;

        /// <summary>失败原因 / 提示</summary>
        public string Message { get; set; } = string.Empty;

        /// <summary>是否为「版本未注册」导致的失败（可引导到 JSON 原文编辑器）</summary>
        public bool UnsupportedVersion { get; set; }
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

        /// <summary>实际写入数据库的 BimJson（用于刷新预览基线）</summary>
        public string? BimJsonData { get; set; }
    }
}
