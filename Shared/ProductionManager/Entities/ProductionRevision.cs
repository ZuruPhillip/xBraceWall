using System.ComponentModel.DataAnnotations.Schema;

namespace ProductionManager.Entities;

[Table("production_item_revision")]
public sealed class ProductionItemRevision
{
    public long Id { get; set; }
    public long ProductionOrderItemId { get; set; }
    public int RevisionNo { get; set; }
    public long? ParentRevisionId { get; set; }
    public long SourceProcessTaskId { get; set; }
    public long StationId { get; set; }
    public long OperatorId { get; set; }
    public string Reason { get; set; } = "";
    public string SchemaVersion { get; set; } = "";
    public string ContentHash { get; set; } = "";
    [Column(TypeName = "longtext")] public string? MomJson { get; set; }
    public string BimJson { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public enum DispatchStatus { Requested, Confirmed, Unknown }

[Table("process_task_dispatch")]
public sealed class ProcessTaskDispatch
{
    public long Id { get; set; }
    public string RequestId { get; set; } = "";
    public long ProcessTaskId { get; set; }
    public long? RevisionId { get; set; }
    public long StationId { get; set; }
    public long OperatorId { get; set; }
    public int StartInstruction { get; set; }
    public DispatchStatus Status { get; set; }
    public DateTime RequestedAt { get; set; }
    public DateTime? ConfirmedAt { get; set; }
    public long? VerifiedBy { get; set; }
    public DateTime? VerifiedAt { get; set; }
    public string? Verification { get; set; }
}
