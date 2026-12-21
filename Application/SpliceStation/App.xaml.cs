using Microsoft.Extensions.DependencyInjection;
using Station.Extensions;
using Station.Security;
using SpliceStation.Views;
using System.Resources;
using System.Windows;
using Station;
using Station.Wpf;

namespace SpliceStation;

public partial class App : Application
{
    private readonly StationRuntime _runtime;

    public App()
    {
        var options = new StationOptions("SpliceStation",
            new ResourceManager("SpliceStation.Resources.Strings", typeof(App).Assembly));
        _runtime = StationRuntime.Create<SpliceDbContext>(this, options, (services, configuration) =>
        {
            ProductionManager.ProductionServices.AddXBraceProduction(services, configuration, ProductionManager.ProcessCode.Splice);
            WallInspection.Wpf.InspectionRegistration.AddCoordinatePreview(services);
            services.AddConventionalServices(typeof(App).Assembly);
            services.AddStationPage<HomePage>("Home", Permission.Walls);
            services.AddStationPage<Station.Wpf.Bim.StationWorkPage>("SpliceWork", Permission.Walls);
            Station.Wpf.Bim.BimPreviewRegistration.AddBimPreview(services);
        });
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        await _runtime.StartAsync(e.Args, (services, _) =>
        {
            if (services.GetRequiredService<ProductionManager.ProductionSchemaGuard>().TakeNotice() is string notice)
                MessageBox.Show(notice, "生产管理");
            return Task.FromResult(false);
        });
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        await _runtime.StopAsync();
        base.OnExit(e);
    }
}
