using Microsoft.Extensions.DependencyInjection;
using Station.Security;
using Station.Wpf.Views;

namespace Station.Wpf;

public static class StationPages
{
    public static IServiceCollection AddSharedStationPages(this IServiceCollection services) =>
        services.AddStationPage<OpcNodeConfigPage>("OpcNodeConfig", Permission.Configure)
                .AddStationPage<SettingPage>("Settings", Permission.Configure)
                .AddStationPage<UserManagementPage>("Users", Permission.ManageUsers);
}
