using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace XBrace.Station.Security;

public sealed record WorkstationPage(string Key, string MenuKey, string TabKey, Type PageType, Permission Permission);

public sealed class PageRegistry(IEnumerable<WorkstationPage> pages)
{
    public IReadOnlyList<WorkstationPage> Pages { get; } = pages.ToArray();

    public IEnumerable<WorkstationPage> VisibleTo(WorkstationSession session) =>
        Pages.Where(page => session.Allows(page.Permission));
}

public static class StationPageRegistration
{
    public static IServiceCollection AddStationPage<TPage>(this IServiceCollection services,
        string resourceSuffix, Permission permission) where TPage : class
    {
        services.TryAddTransient<TPage>();
        services.AddSingleton(new WorkstationPage(typeof(TPage).Name, $"Menu_{resourceSuffix}",
            $"TabHeader_{resourceSuffix}", typeof(TPage), permission));
        return services;
    }
}
