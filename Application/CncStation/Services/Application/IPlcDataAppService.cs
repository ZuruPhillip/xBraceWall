using CncStation.Models.Dtos;
using CncStation.Models.Entities;
using CncStation.Plcs;

namespace CncStation.Services.Application
{
    /// <summary>
    /// PLC 数据应用服务接口
    /// </summary>
    public interface IPlcDataAppService
    {
        /// <summary>根据墙体 Id 查询墙体基本信息</summary>
        Task<WallInfoDto?> GetWallInfoAsync(string wallId);

        /// <summary>
        /// 按 Handler 分组生成 PLC 指令（含原点变换、正反面分类）
        /// 返回正反两组分组结果
        /// </summary>
        Task<PlcGenerationResult> GeneratePlcInstructionsGroupedAsync(long wallId);

        Task<int> SendAsync(long wallId, IReadOnlyList<PlcInstructionDto> instructions, long? expectedVersion, long? expectedRevision=null, int? startInstruction=null, long expectedEditNumber=0);

        /// <summary>从 PLC 指令表加载已保存的指令</summary>
        Task<List<PlcInstructionEntity>> LoadInstructionsAsync(long wallId);

        /// <summary>
        /// 保存指令草稿：先删除墙体旧指令，再批量插入新指令，同步设置 UpdatedBy / UpdatedAt
        /// </summary>
        Task SaveDraftAsync(long wallId, List<PlcInstructionEntity> instructions, string updatedBy, long? expectedVersion, long? expectedRevision=null, long expectedEditNumber=0);
    }
}
