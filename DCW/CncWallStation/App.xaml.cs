using CncWallStation.EntityFrameworkCore;
using System.Resources;
using System.Windows;
using XBrace.Station;
using XBrace.Station.Wpf;

namespace CncWallStation;

public partial class App : Application
{
    private readonly StationRuntime _runtime;

    public App()
    {
        var options = new StationOptions("CncWallStation",
            new ResourceManager("CncWallStation.Resources.Strings", typeof(App).Assembly));
        _runtime = StationRuntime.Create<AppDbContext>(this, options, StationRegistration.Configure);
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
