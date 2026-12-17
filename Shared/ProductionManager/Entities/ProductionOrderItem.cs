using System.ComponentModel.DataAnnotations.Schema;

namespace ProductionManager.Entities;

[Table("production_order_item")]
public sealed class ProductionOrderItem
{
    [Column("id")] public long Id { get; set; }
    [Column("production_order_id")] public long ProductionOrderId { get; set; }
    [Column("wall_version_id")] public long WallVersionId { get; set; }
    public long? CurrentRevisionId { get; set; }
    [Column("quantity")] public int Quantity { get; set; }
    [Column("status")] public OrderStatus Status { get; set; }
    [Column("sort_order")] public int SortOrder { get; set; }
    [Column("created_at")] public DateTime CreatedAt { get; set; }
    [Column("updated_at")] public DateTime UpdatedAt { get; set; }
    [Column("external_item_id")] public string? ExternalItemId { get; set; }
    [Column("external_product_id")] public string? ExternalProductId { get; set; }
}
