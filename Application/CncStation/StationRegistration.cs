using AutoMapper;
using Microsoft.Extensions.Configuration;
using ProductionManager;
using CncStation.Services.Application;
using CncStation.Services.Configs;
using CncStation.Services.DataCheck;
using CncStation.Services.ManualWall.Versions;
using CncStation.Services.Mappings;
using CncStation.VersionMappers;
using CncStation.Views;
using Microsoft.Extensions.DependencyInjection;
using Station.Database;
using Station.Extensions;
using Station.Security;

namespace CncStation;

internal static class StationRegistration
{
    internal static void Configure(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(_ =>
        {
            var config = new MapperConfiguration(cfg => cfg.AddProfile<CncStationAutoMapperProfile>());
            config.AssertConfigurationIsValid();
            return config.CreateMapper();
        });
        services.AddConventionalServices(typeof(App).Assembly);
        services.AddXBraceProduction(configuration, ProcessCode.Cnc);
        services.AddScoped<CncProductionJobs>();
        services.AddTransient<BimJsonDeserializer>();
        services.AddSingleton<JsonKeyTranslationConfig>();
        services.AddSingleton<DataCheckValidatorFactory>();
        services.AddSingleton<BimWallMapperFactory>();
        services.AddSingleton<BimWallEditorRegistry>();
        services.AddTransient<ExceptionReportExportService>();
        services.AddTransient<ReportExportService>();

        services.AddStationPage<WallListPage>("WallList", Permission.Walls);
        services.AddStationPage<ProductionOrdersPage>("ProductionOrders", Permission.Walls);
        services.AddStationPage<ManualWallCreatePage>("ManualWallCreate", Permission.EditWall);
        services.AddStationPage<Station.Wpf.Bim.StationWorkPage>("CncWork", Permission.Walls);
        Station.Wpf.Bim.BimPreviewRegistration.AddBimPreview(services);
        services.AddStationPage<MomDataRenderPage>("MomRender", Permission.Preview);
        services.AddStationPage<JsonEditPage>("JsonEditor", Permission.EditWall);
        services.AddStationPage<DataCheckPage>("DataCheck", Permission.Precheck);
        services.AddStationPage<PlcDataPage>("PlcData", Permission.ViewPlc);
        services.AddStationPage<ControllerPage>("Controller", Permission.Control);
        services.AddStationPage<ExceptionReportPage>("ExceptionReport", Permission.ViewExceptions);
        services.AddStationPage<ReportPage>("Report", Permission.ViewReports);
    }
}
