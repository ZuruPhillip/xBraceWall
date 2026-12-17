using Microsoft.Extensions.Configuration;
using ProductionManager;
using CncStation.Services.Application;
using CncStation.Services.Configs;
using ProductionManager.ManualWall.Versions;
using CncStation.Views;
using Microsoft.Extensions.DependencyInjection;
using Station.Extensions;
using Station.Security;

namespace CncStation;

internal static class StationRegistration
{
    internal static void Configure(IServiceCollection services, IConfiguration configuration)
    {
        services.AddConventionalServices(typeof(App).Assembly);
        services.AddXBraceProduction(configuration, ProcessCode.Cnc);
        services.AddTransient<Station.Wpf.Bim.IStationTaskCheck,CncTaskCheck>();
        services.AddTransient<BimJsonDeserializer>();
        services.AddSingleton<JsonKeyTranslationConfig>();
        services.AddSingleton<BimWallEditorRegistry>();
        services.AddTransient<ExceptionReportExportService>();
        services.AddTransient<ReportExportService>();

        services.AddTransient(sp => new Station.Wpf.Bim.StationWorkPage(
            sp.GetRequiredService<Station.Wpf.Bim.BimWallList>(), showChecks: true));
        services.AddStationPage<Station.Wpf.Bim.StationWorkPage>("CncWork", Permission.Walls);
        Station.Wpf.Bim.BimPreviewRegistration.AddBimPreview(services);
        WallInspection.Wpf.InspectionRegistration.AddWallInspection(services);
        services.AddStationPage<PlcDataPage>("PlcData", Permission.ViewPlc);
        services.AddStationPage<ControllerPage>("Controller", Permission.Control);
        services.AddStationPage<ExceptionReportPage>("ExceptionReport", Permission.ViewExceptions);
        services.AddStationPage<ReportPage>("Report", Permission.ViewReports);
    }
}
