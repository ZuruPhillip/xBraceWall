namespace ProductionManager.Contracts;

public sealed record ProductionOrderItemDto(long WallVersionId, int SortOrder, string? ExternalItemId = null,
    string? ExternalProductId = null, int Quantity = 1);
