namespace ProductionManager.Contracts;

public enum ProductionEvent { Started, Completed, Exception }
public sealed record ProductionResultDto(long OrderId, long ItemId, long TaskId, long StationId,
    ProcessCode Process, ProductionEvent Event, DateTime OccurredAt, string Operator, string? Detail);
