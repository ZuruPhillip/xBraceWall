using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using XBrace.Station.Database;
using XBrace.Station.EntityFrameworkCore;
using XBrace.Station.Localization;
using XBrace.Station.Security;
using XBrace.Station.Services.Application;
using XBrace.Station.Services.OpcUa;

namespace XBrace.Station.Extensions;

public static class StationServices
{
    public static IServiceCollection AddXBraceStation<TDbContext>(this IServiceCollection services,
        IConfiguration configuration, StationOptions options) where TDbContext : StationDbContext
    {
        var connection = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("缺少 ConnectionStrings:Default 配置。");
        services.AddDbContextFactory<TDbContext>(builder => builder.UseMySql(connection,
            new MySqlServerVersion(new Version(8, 0, 32)),
            mysql => mysql.EnableRetryOnFailure(3, TimeSpan.FromSeconds(10), null)));
        services.AddSingleton<IDbContextFactory<StationDbContext>, StationDbContextFactory<TDbContext>>();
        services.AddSingleton(options);
        LocalizationService.Instance.Configure(options);
        services.AddSingleton<IOpcUaService, OpcUaService>();
        services.AddTransient<IOpcNodeExcelService, OpcNodeExcelService>();
        services.AddTransient<IOpcNodeAppService, OpcNodeAppService>();
        services.AddTransient<OpcSettingsAppService>();
        services.AddSingleton<PageRegistry>();
        services.AddScoped<WorkstationSession>();
        services.AddScoped<WorkstationAuthorization>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();
        services.AddSingleton<WorkstationAccounts>();
        services.AddHostedService<DatabaseInitializerHostedService>();
        return services;
    }
}
