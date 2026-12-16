using System.ComponentModel.DataAnnotations.Schema;

namespace ProductionManager.Entities;

[Table("production_order")]
public sealed class ProductionOrder
{
    [Column("id")] public long Id { get; set; }
    [Column("order_no")] public string OrderNo { get; set; } = "";
    [Column("project_id")] public long ProjectId { get; set; }
    [Column("production_line_id")] public long ProductionLineId { get; set; }
    [Column("source_type")] public ProductionOrderSource SourceType { get; set; }
    [Column("import_batch_id")] public long? ImportBatchId { get; set; }
    [Column("priority")] public int Priority { get; set; }
    [Column("status")] public OrderStatus Status { get; set; }
    [Column("planned_start_time")] public DateTime? PlannedStartTime { get; set; }
    [Column("planned_end_time")] public DateTime? PlannedEndTime { get; set; }
    [Column("actual_start_time")] public DateTime? ActualStartTime { get; set; }
    [Column("actual_end_time")] public DateTime? ActualEndTime { get; set; }
    [Column("created_by")] public string CreatedBy { get; set; } = "";
    [Column("created_at")] public DateTime CreatedAt { get; set; }
    [Column("updated_at")] public DateTime UpdatedAt { get; set; }
    [Column("source_system")] public string? SourceSystem { get; set; }
    [Column("external_order_id")] public string? ExternalOrderId { get; set; }
    [Column("external_order_no")] public string? ExternalOrderNo { get; set; }
    [Column("external_revision")] public string? ExternalRevision { get; set; }
    [Column("received_at")] public DateTime? ReceivedAt { get; set; }
}
