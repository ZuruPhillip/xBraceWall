using Microsoft.Extensions.DependencyInjection;
using Station.Security;

namespace Station.Wpf.Bim;

public static class BimPreviewRegistration
{
    public static IServiceCollection AddBimPreview(this IServiceCollection services)
    {
        services.AddTransient<BimWallList>();
        return services.AddStationPage<BimDataRenderPage>("BimRender", Permission.Preview);
    }
}
