using Microsoft.Extensions.DependencyInjection;
using XBrace.Station.Extensions;
using XBrace.Station.Security;
using ModuleSmokeStation.Views;
using System.Resources;
using System.Windows;
using XBrace.Station;
using XBrace.Station.Wpf;

namespace ModuleSmokeStation;

public partial class App : Application
{
    private readonly StationRuntime _runtime;

    public App()
    {
        var options = new StationOptions("ModuleSmokeStation",
            new ResourceManager("ModuleSmokeStation.Resources.Strings", typeof(App).Assembly));
        _runtime = StationRuntime.Create<AppDbContext>(this, options, services =>
        {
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
