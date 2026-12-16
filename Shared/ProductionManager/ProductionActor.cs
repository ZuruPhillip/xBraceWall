using Station;
using Station.Security;

namespace ProductionManager;

/// <summary>调用共享服务的工站身份：工站名、所属工序和当前登录用户。</summary>
public interface IProductionActor
{
    long LineId => 1;
    long? StationId => null;
    long? OperatorId => null;
    string StationName { get; }
    ProcessCode Process { get; }

    /// <summary>校验当前会话拥有指定权限并返回用户名，否则抛出 UnauthorizedAccessException。</summary>
    Task<string> RequireAsync(Permission permission);
}

public sealed record ProductionOptions(ProcessCode Process, string? ConnectionString, string? ConfigurationProblem = null)
{
    public bool AutoInitialize { get; init; }
}

public sealed class SessionProductionActor(WorkstationAuthorization authorization, StationOptions station,
    ProductionOptions options, WorkstationSession session) : IProductionActor
{
    public long LineId => station.LineId;
    public long? StationId => station.Id;
    public long? OperatorId => session.Current?.Id;
    public string StationName => station.Name;
    public ProcessCode Process => options.Process;

    public async Task<string> RequireAsync(Permission permission) =>
        (await authorization.RequireAsync(permission)).Username;
}
