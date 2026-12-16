namespace ProductionManager.Contracts;

public sealed record ProductionOrderDto(long ProjectId, long ProductionLineId, ProductionOrderSource SourceType,
    IReadOnlyList<ProductionOrderItemDto> Items, long? ImportBatchId = null, int Priority = 0,
    DateTime? PlannedStartTime = null, DateTime? PlannedEndTime = null, string? SourceSystem = null,
    string? ExternalOrderId = null, string? ExternalOrderNo = null, string? ExternalRevision = null);
