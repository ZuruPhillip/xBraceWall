using Microsoft.Extensions.DependencyInjection;
using XBrace.Station.Extensions;
using XBrace.Station.Security;
using SpliceStation.Views;
using System.Resources;
using System.Windows;
using XBrace.Station;
using XBrace.Station.Wpf;

namespace SpliceStation;

public partial class App : Application
{
    private readonly StationRuntime _runtime;

    public App()
    {
        var options = new StationOptions("SpliceStation",
            new ResourceManager("SpliceStation.Resources.Strings", typeof(App).Assembly));
        _runtime = StationRuntime.Create<AppDbContext>(this, options, (services, configuration) =>
        {
            XBrace.Production.ProductionServices.AddXBraceProduction(services, configuration, XBrace.Production.ProcessCode.Splice);
            services.AddConventionalServices(typeof(App).Assembly);
            services.AddStationPage<HomePage>("Home", Permission.Walls);
        });
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        await _runtime.StartAsync(e.Args, (services, _) =>
        {
            if (services.GetRequiredService<XBrace.Production.ProductionSchemaGuard>().TakeNotice() is string notice)
                MessageBox.Show(notice, "AACWallProduction");
            return Task.FromResult(false);
        });
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        await _runtime.StopAsync();
        base.OnExit(e);
    }
}
