using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ProductionManager.Entities;

/// <summary>项目，Code 取导入根文件夹名。</summary>
[Table("project")]
public class ProductionProject
{
    [Column("source_folder_path")] public string? SourceFolderPath { get; set; }
    [Column("host_name")] public string? HostName { get; set; }
    [Column("imported_by")] public string? ImportedBy { get; set; }
    [Column("total_walls")] public int TotalWalls { get; set; }
    [Column("notes")] public string? Notes { get; set; }
    public long Id { get; set; }
    [MaxLength(256)] public string Code { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

/// <summary>一次导入操作及其统计。</summary>
[Table("import_batch")]
public class ImportBatch
{
    public long Id { get; set; }
    public long ProjectId { get; set; }
    [MaxLength(1024)] public string SourcePath { get; set; } = string.Empty;
    [MaxLength(256)] public string HostName { get; set; } = string.Empty;
    [MaxLength(64)] public string ImportedBy { get; set; } = string.Empty;
    [MaxLength(64)] public string StationName { get; set; } = string.Empty;
    public int NewWalls { get; set; }
    public int NewVersions { get; set; }
    public int Unchanged { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>墙体身份。内容保存在 <see cref="WallVersion"/>。</summary>
[Table("wall")]
public class ProductionWall
{
    public long Id { get; set; }
    public long ProjectId { get; set; }
    [MaxLength(256)] public string WallCode { get; set; } = string.Empty;
    public int Floor { get; set; }
    [MaxLength(256)] public string WallName { get; set; } = string.Empty;
    [MaxLength(64)] public string? WallType { get; set; }
    /// <summary>0=自动导入，1=手动创建。</summary>
    public int SourceType { get; set; }
    public int Priority { get; set; }
    /// <summary>最新导入的版本。</summary>
    public long? CurrentVersionId { get; set; }
    /// <summary>审核通过、正在用于生产的版本。</summary>
    public long? ReleasedVersionId { get; set; }
    /// <summary>由工站旧库迁移而来，上游工序没有生产记录。</summary>
    public bool IsLegacy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public ProductionProject Project { get; set; } = null!;
}

/// <summary>墙体设计版本。当前待审核版本可在项目侧编辑。</summary>
[Table("wall_version")]
public class WallVersion
{
    public long Id { get; set; }
    public long WallId { get; set; }
    public int VersionNo { get; set; }
    /// <summary>BimJson 的 UTF-8 字节的 SHA-256，小写十六进制。</summary>
    [MaxLength(64)] public string ContentHash { get; set; } = string.Empty;
    [Column(TypeName = "longtext")] public string? MomJson { get; set; }
    public string BimJson { get; set; } = string.Empty;
    [MaxLength(64)] public string SchemaVersion { get; set; } = string.Empty;
    [MaxLength(64)] public string? Pn { get; set; }
    public double CoreThickness { get; set; }
    public double CoreHeight { get; set; }
    public double AacDensity { get; set; }
    public int SliceCount { get; set; }
    public bool NeedsSliceGeneration { get; set; }
    public WallVersionStatus Status { get; set; }
    public long? ImportBatchId { get; set; }
    [MaxLength(64)] public string CreatedBy { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    [MaxLength(64)] public string? AuditedBy { get; set; }
    public DateTime? AuditedAt { get; set; }

    public ProductionWall Wall { get; set; } = null!;
    public List<WallSlice> Slices { get; set; } = new();
}

/// <summary>砖块需求，对应 aacSlices 的一个元素。</summary>
[Table("wall_slice")]
public class WallSlice
{
    public long Id { get; set; }
    public long WallVersionId { get; set; }
    [MaxLength(256)] public string SliceCode { get; set; } = string.Empty;
    public int SliceColumn { get; set; }
    [MaxLength(64)] public string? Pn { get; set; }
    [MaxLength(64)] public string? GluePn { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public double Thickness { get; set; }
    public double Density { get; set; }
    /// <summary>料号、宽、高、厚、密度拼成的规格键，供排模分组。</summary>
    [MaxLength(128)] public string SpecKey { get; set; } = string.Empty;
    public string SliceJson { get; set; } = string.Empty;
    public SliceStatus Status { get; set; }

    public WallVersion WallVersion { get; set; } = null!;
}

[Table("mould_batch")]
public class MouldBatch
{
    public long Id { get; set; }
    [MaxLength(64)] public string BatchCode { get; set; } = string.Empty;
    [MaxLength(64)] public string MouldCode { get; set; } = string.Empty;
    [MaxLength(64)] public string CreatedBy { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

[Table("mould_batch_slice")]
public class MouldBatchSlice
{
    public long Id { get; set; }
    public long MouldBatchId { get; set; }
    public long WallSliceId { get; set; }
    public int PositionIndex { get; set; }
}

/// <summary>工序路线。调整工序顺序只需修改 Sequence。</summary>
[Table("process_step")]
public class ProcessStep
{
    public ProcessCode Code { get; set; }
    [MaxLength(32)] public string Name { get; set; } = string.Empty;
    public ProcessLine Line { get; set; }
    public int Sequence { get; set; }
    public FlowUnit Unit { get; set; }
}

/// <summary>工序任务。AAC 工序挂在模具批次上，墙体工序挂在墙体版本上。</summary>
[Table("process_task")]
public class ProcessTask
{
    public long? EffectiveRevisionId { get; set; }
    public bool PhysicalReviewRequired { get; set; }
    public string? PhysicalReviewReason { get; set; }
    public bool LegacyReviewRequired { get; set; }
    public string? LegacyVerification { get; set; }
    public long? LegacyVerifiedBy { get; set; }
    public DateTime? LegacyVerifiedAt { get; set; }
    [Column("station_id")] public long? StationId { get; set; }
    [Column("operator_id")] public long? OperatorId { get; set; }
    [Column("production_order_item_id")] public long? OrderItemId { get; set; }
    public long Id { get; set; }
    public ProcessCode ProcessCode { get; set; }
    public long? MouldBatchId { get; set; }
    public long? WallVersionId { get; set; }
    public ProcessTaskStatus Status { get; set; }
    [MaxLength(64)] public string? StationName { get; set; }
    [MaxLength(64)] public string? Operator { get; set; }
    public DateTime? ReadyAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime CreatedAt { get; set; }

    public MouldBatch? MouldBatch { get; set; }
    public WallVersion? WallVersion { get; set; }
}

[Table("schema_info")]
public class SchemaInfo
{
    public int Id { get; set; }
    public int Version { get; set; }
}
