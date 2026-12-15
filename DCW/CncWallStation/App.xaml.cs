using CncWallStation.EntityFrameworkCore;
using System.Resources;
using Microsoft.Extensions.DependencyInjection;
using CncWallStation.Services.Application;
using XBrace.Production;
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
        await _runtime.StartAsync(e.Args, async (services, args) =>
        {
            var guard = services.GetRequiredService<ProductionSchemaGuard>();
            if (args.SequenceEqual(new[] { "--migrate-to-production" }))
            {
                var count = await services.GetRequiredService<CncProductionJobs>().MigrateAsync();
                MessageBox.Show($"已迁移 {count} 面墙体。", "AACWallProduction");
                return true;
            }
            if (guard.TakeNotice() is string notice) MessageBox.Show(notice, "AACWallProduction");
            return false;
        });
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        await _runtime.StopAsync();
        base.OnExit(e);
    }
}
