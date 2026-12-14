using Microsoft.Extensions.DependencyInjection;
using XBrace.Station.Extensions;
using XBrace.Station.Security;
using XBraceStation.Views;
using System.Resources;
using System.Windows;
using XBrace.Station;
using XBrace.Station.Wpf;

namespace XBraceStation;

public partial class App : Application
{
    private readonly StationRuntime _runtime;

    public App()
    {
        var options = new StationOptions("XBraceStation",
            new ResourceManager("XBraceStation.Resources.Strings", typeof(App).Assembly));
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
