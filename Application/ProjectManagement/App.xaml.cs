using Microsoft.Extensions.DependencyInjection;
using ProductionManager;
using Station;
using Station.Wpf;
using Station.Wpf.ProjectManagement;
using System.Resources;
using System.Windows;

namespace ProjectManagement;

public partial class App : Application
{
    private readonly StationRuntime runtime;
    public App()
    {
        var options = new StationOptions("ProjectManagement",new ResourceManager("ProjectManagement.Resources.Strings",typeof(App).Assembly));
        runtime = StationRuntime.Create<CncStation.EntityFrameworkCore.CncDbContext>(this,options,(s,c)=>{
            s.AddXBraceProduction(c,ProcessCode.Cnc);
            s.AddProjectManagement(services => WallInspection.Wpf.InspectionRegistration.AddWallInspection(services));
        }, projectOnly:true);
    }
    protected override async void OnStartup(StartupEventArgs e) { base.OnStartup(e); await runtime.StartAsync(e.Args); }
    protected override async void OnExit(ExitEventArgs e) { await runtime.StopAsync(); base.OnExit(e); }
}
