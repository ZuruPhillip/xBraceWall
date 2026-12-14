namespace XBrace.Station.Database;

/// <summary>工站专有的建表、升级及兼容性检查。实现应支持重复执行。</summary>
public interface IStationSchema
{
    Task CreateOrUpgradeAsync(CancellationToken cancellationToken);
    Task EnsureCompatibilityAsync(CancellationToken cancellationToken);
}
