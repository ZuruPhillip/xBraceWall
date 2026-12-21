using AutoMapper;
using CncStation.Services.Application;
using CncStation.Services.DataCheck;
using CncStation.Services.Mappings;
using CncStation.VersionMappers;
using WallInspection.Wpf.ViewModels;
using WallInspection.Wpf.Views;
using Microsoft.Extensions.DependencyInjection;
using Station.Security;

namespace WallInspection.Wpf;

public static class InspectionRegistration
{
    public static void AddCoordinatePreview(this IServiceCollection services)
    {
        services.AddSingleton<BimWallMapperFactory>();
        services.AddTransient<Station.Wpf.ManualWall.IWallCoordinatePreview, WallCoordinatePreview>();
    }

    // Requires production services and the shared CNC projection context for the selected environment.
    public static IServiceCollection AddWallInspection(this IServiceCollection services)
    {
        services.AddSingleton<IMapper>(_ => {
            var config = new MapperConfiguration(cfg => cfg.AddProfile<CncStationAutoMapperProfile>());
            config.AssertConfigurationIsValid();
            return config.CreateMapper();
        });
        services.AddTransient<WallModelActions>();
        services.AddTransient<Station.Wpf.Bim.IWallModelActions>(sp => sp.GetRequiredService<WallModelActions>());
        services.AddScoped<CncProductionJobs>();
        services.AddTransient<IWallAppService, WallAppService>();
        services.AddSingleton<DataCheckValidatorFactory>();
        services.AddCoordinatePreview();
        services.AddTransient<IDataCheckService, DataCheckService>();
        services.AddTransient<ExportService>();
        services.AddTransient<MomDataRenderViewModel>();
        services.AddTransient<DataCheckViewModel>();
        services.AddStationPage<MomDataRenderPage>("MomRender", Permission.Preview);
        services.AddStationPage<DataCheckPage>("DataCheck", Permission.Precheck);
        return services;
    }
}
