using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ProductionManager;

public sealed class ProductionUnavailableException(string message) : InvalidOperationException(message);

/// <summary>
/// 核对中央库的 SchemaInfo 版本。核对失败时所有生产功能抛出
/// <see cref="ProductionUnavailableException"/>，工站的其他功能照常使用。
/// </summary>
public sealed class ProductionSchemaGuard(IDbContextFactory<ProductionDbContext> factory, ProductionOptions options,
    ILogger<ProductionSchemaGuard> logger)
{
    private bool _noticeTaken;

    /// <summary>为 null 表示中央库可用。</summary>
    public string? Problem { get; private set; } = "尚未核对中央库 AACWallProduction 的结构版本。";

    public bool IsAvailable => Problem == null;

    public async Task CheckAsync(CancellationToken cancellationToken = default)
    {
        Problem = await FindProblemAsync(cancellationToken);
        if (Problem == null)
            logger.LogInformation("中央库结构版本核对通过: Version={Version}", ProductionDbContext.SchemaVersion);
        else
            logger.LogError("中央库不可用，生产功能已停用: {Problem}", Problem);
    }

    public void EnsureAvailable()
    {
        if (Problem != null) throw new ProductionUnavailableException(Problem);
    }

    /// <summary>返回尚未向用户提示过的问题说明，每次启动只返回一次。</summary>
    public string? TakeNotice()
    {
        if (Problem == null || _noticeTaken) return null;
        _noticeTaken = true;
        return Problem;
    }

    private async Task<string?> FindProblemAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(options.ConnectionString))
            return options.ConfigurationProblem ?? "缺少 ConnectionStrings:Production 配置，生产功能已停用。";

        try
        {
            await using var db = await factory.CreateDbContextAsync(cancellationToken);
            if (options.AutoInitialize && db.Database.IsMySql())
                await ProductionInitializer.InitializeAsync(db, options.ConnectionString, logger, cancellationToken);
            else
                await Station.Database.TableNameGuard.CheckAsync(db, cancellationToken);
            var version = await db.SchemaInfos.AsNoTracking().Where(s => s.Id == 1)
                .Select(info => (int?)info.Version).FirstOrDefaultAsync(cancellationToken);
            if (version == ProductionDbContext.SchemaVersion) return null;
            return $"中央库 AACWallProduction 的结构版本为 {version?.ToString() ?? "空"}，" +
                   $"本程序需要版本 {ProductionDbContext.SchemaVersion}，生产功能已停用。";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "中央库初始化或结构检查失败");
            return $"中央库初始化或结构检查失败，生产功能已停用。{ex.GetBaseException().Message}";
        }
    }
}

internal sealed class ProductionSchemaCheck(ProductionSchemaGuard guard) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => guard.CheckAsync(cancellationToken);
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
