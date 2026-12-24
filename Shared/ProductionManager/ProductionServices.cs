using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ProductionManager.Services;

namespace ProductionManager;

public static class ProductionServices
{
    /// <summary>注册当前环境的生产任务服务。</summary>
    public static IServiceCollection AddXBraceProduction(this IServiceCollection services,
        IConfiguration configuration, ProcessCode process)
    {
        var connection = Station.StationEnvironment.Current.Validate(configuration.GetConnectionString("Default"));
        services.AddSingleton(new ProductionOptions(process, connection)
        {
            AutoInitialize = Station.Database.DatabaseInitializerHostedService.IsAutoInitializeEnabled(configuration)
        });
        // 共享服务使用显式事务，这里不启用连接重试策略。
        services.AddDbContextFactory<ProductionDbContext>(builder =>
        {
            if (string.IsNullOrWhiteSpace(connection))
                return;
            builder.ReplaceService<Microsoft.EntityFrameworkCore.Migrations.IHistoryRepository, Station.Database.SnakeCaseHistoryRepository>().UseMySql(connection, new MySqlServerVersion(new Version(8, 0, 32)),
                mysql => mysql.MigrationsHistoryTable("ef_migrations_history"));
        });
        services.AddSingleton<ProductionSchemaGuard>();
        services.AddHostedService<ProductionSchemaCheck>();
        services.AddTransient<IProductionOrderService, ProductionOrderService>();
        services.AddTransient<IProductionActor, SessionProductionActor>();
        services.AddTransient<IMjsonImportService, MjsonImportService>();
        services.AddTransient<ManualWallCreationService>();
        services.AddTransient<PendingWallEditService>();
        services.AddTransient<IWallReleaseService, WallReleaseService>();
        services.AddTransient<IMouldBatchService, MouldBatchService>();
        services.AddTransient<IProcessTaskService, ProcessTaskService>();
        services.AddTransient<BimWallReader>();
        services.AddTransient<TaskRevisionService>();
        services.AddTransient<IWallDataReader, WallDataReader>();
        return services;
    }
}
