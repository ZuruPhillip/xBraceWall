namespace ProductionManager;

/// <summary>墙体工厂的八道工序，数值与 ProcessStep.Code 一致。</summary>
public enum ProcessCode
{
    Batching = 1,
    Demould = 2,
    Curing = 3,
    Cutting = 4,
    Splice = 5,
    Flip = 6,
    Cnc = 7,
    Glue = 8
}

public enum ProcessLine
{
    /// <summary>AAC 砖产线，按模具批次流转。</summary>
    Aac = 1,
    /// <summary>墙体产线，按墙体版本流转。</summary>
    Wall = 2
}

public enum FlowUnit
{
    MouldBatch = 1,
    Wall = 2
}

public enum WallVersionStatus
{
    Pending = 0,
    Released = 1,
    Superseded = 2
}

public enum SliceStatus
{
    Pending = 0,
    Batched = 1,
    Cut = 2
}

public enum ProcessTaskStatus
{
    NotReached = 0,
    Ready = 1,
    InProgress = 2,
    Completed = 3,
    Cancelled = 4
}

public enum ProductionOrderSource { Manual = 1, Mes = 2 }
public enum OrderStatus { Draft, PartiallyReleased, Released, InProgress, Completed, Cancelled }
