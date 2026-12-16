using Microsoft.Extensions.DependencyInjection;
using Station.Extensions;
using Station.Security;
using XBraceStation.Views;
using System.Resources;
using System.Windows;
using Station;
using Station.Wpf;

namespace XBraceStation;

public partial class App : Application
{
    private readonly StationRuntime _runtime;

    public App()
    {
        var options = new StationOptions("XBraceStation",
            new ResourceManager("XBraceStation.Resources.Strings", typeof(App).Assembly));
        _runtime = StationRuntime.Create<AppDbContext>(this, options, (services, configuration) =>
        {
            if (!Enum.TryParse<ProductionManager.ProcessCode>(configuration["Station:Process"], true, out var process)
                || !Enum.IsDefined(process)) throw new InvalidOperationException("请设置工站对应的 Station:Process。");
            ProductionManager.ProductionServices.AddXBraceProduction(services, configuration, process);
            services.AddConventionalServices(typeof(App).Assembly);
            services.AddStationPage<HomePage>("Home", Permission.Walls);
        });
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        await _runtime.StartAsync(e.Args);
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        await _runtime.StopAsync();
        base.OnExit(e);
    }
}
