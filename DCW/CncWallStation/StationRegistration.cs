using AutoMapper;
using Microsoft.Extensions.Configuration;
using XBrace.Production;
using CncWallStation.Services.Application;
using CncWallStation.Services.Configs;
using CncWallStation.Services.DataCheck;
using CncWallStation.Services.ManualWall.Versions;
using CncWallStation.Services.Mappings;
using CncWallStation.VersionMappers;
using CncWallStation.Views;
using Microsoft.Extensions.DependencyInjection;
using XBrace.Station.Database;
using XBrace.Station.Extensions;
using XBrace.Station.Security;

namespace CncWallStation;

internal static class StationRegistration
{
    internal static void Configure(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(_ =>
        {
            var config = new MapperConfiguration(cfg => cfg.AddProfile<CncWallStationAutoMapperProfile>());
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
        services.AddSingleton<IStationSchema, CncStationSchema>();

        services.AddStationPage<WallListPage>("WallList", Permission.Walls);
        services.AddStationPage<ManualWallCreatePage>("ManualWallCreate", Permission.EditWall);
        services.AddStationPage<BimDataRenderPage>("BimRender", Permission.Preview);
        services.AddStationPage<MomDataRenderPage>("MomRender", Permission.Preview);
        services.AddStationPage<JsonEditPage>("JsonEditor", Permission.EditWall);
        services.AddStationPage<DataCheckPage>("DataCheck", Permission.Precheck);
        services.AddStationPage<PlcDataPage>("PlcData", Permission.ViewPlc);
        services.AddStationPage<ControllerPage>("Controller", Permission.Control);
        services.AddStationPage<ExceptionReportPage>("ExceptionReport", Permission.ViewExceptions);
        services.AddStationPage<ReportPage>("Report", Permission.ViewReports);
    }
}
