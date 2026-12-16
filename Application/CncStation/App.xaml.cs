using CncStation.EntityFrameworkCore;
using System.Resources;
using Microsoft.Extensions.DependencyInjection;
using CncStation.Services.Application;
using ProductionManager;
using System.Windows;
using Station;
using Station.Wpf;

namespace CncStation;

public partial class App : Application
{
    private readonly StationRuntime _runtime;

    internal static StationOptions CreateStationOptions() => new(CncStationIdentity.Name,
        new ResourceManager("CncStation.Resources.Strings", typeof(App).Assembly))
    {
        LocalIdentity = CncStationIdentity.LegacyName
    };

    public App()
    {
        _runtime = StationRuntime.Create<AppDbContext>(this, CreateStationOptions(), StationRegistration.Configure);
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
