using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ProductionManager.Services;

namespace ProductionManager;

public static class ProductionServices
{
    /// <summary>
    /// 注册中央库 AACWallProduction 的访问和共享生产服务。
    /// 连接串取 ConnectionStrings:Production，<paramref name="process"/> 为本工站所属工序。
    /// </summary>
    public static IServiceCollection AddXBraceProduction(this IServiceCollection services,
        IConfiguration configuration, ProcessCode process)
    {
        var connection = configuration.GetConnectionString("Production");
        // A database-only setting shares this station's configured MySQL server and credentials.
        string? problem = null;
        try
        {
            var target = new MySqlConnector.MySqlConnectionStringBuilder(connection);
            if (target.Count == 1 && target.Database.Length > 0)
            {
                var server = new MySqlConnector.MySqlConnectionStringBuilder(configuration.GetConnectionString("Default"));
                server.Database = target.Database;
                connection = server.ConnectionString;
            }
        }
        catch (ArgumentException)
        {
            connection = null;
            problem = "中央库连接配置无效，请检查 ConnectionStrings:Production。";
        }
        services.AddSingleton(new ProductionOptions(process, connection, problem)
        {
            AutoInitialize = Station.Database.DatabaseInitializerHostedService.IsAutoInitializeEnabled(configuration)
        });
        // 共享服务使用显式事务，这里不启用连接重试策略。
        services.AddDbContextFactory<ProductionDbContext>(builder =>
        {
            if (string.IsNullOrWhiteSpace(connection))
                return;
            builder.UseMySql(connection, new MySqlServerVersion(new Version(8, 0, 32)),
                mysql => mysql.MigrationsHistoryTable("ef_migrations_history"));
        });
        services.AddSingleton<ProductionSchemaGuard>();
        services.AddHostedService<ProductionSchemaCheck>();
        services.AddTransient<IProductionActor, SessionProductionActor>();
        services.AddTransient<IMjsonImportService, MjsonImportService>();
        services.AddTransient<IWallReleaseService, WallReleaseService>();
        services.AddTransient<IMouldBatchService, MouldBatchService>();
        services.AddTransient<IProcessTaskService, ProcessTaskService>();
        services.AddTransient<IWallDataReader, WallDataReader>();
        return services;
    }
}
