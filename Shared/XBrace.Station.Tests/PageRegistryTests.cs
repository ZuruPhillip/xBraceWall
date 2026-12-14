using Microsoft.Extensions.DependencyInjection;
using System.Windows.Controls;
using XBrace.Station.Security;
using XBrace.Station.Wpf;
using XBrace.Station.Wpf.Views;
using Xunit;

namespace XBrace.Station.Tests;

public sealed class PageRegistryTests
{
    [Theory]
    [InlineData(WorkstationRole.Administrator, true)]
    [InlineData(WorkstationRole.ReadOnly, false)]
    public void PreservesRegistrationOrderAndFiltersByPermission(WorkstationRole role, bool administrator)
    {
        var services = new ServiceCollection();
        services.AddSingleton<PageRegistry>();
        services.AddStationPage<HomePage>("Home", Permission.Walls);
        services.AddStationPage<EditPage>("Edit", Permission.EditWall);
        services.AddSharedStationPages();
        using var provider = services.BuildServiceProvider();
        using var session = new WorkstationSession();
        var registry = provider.GetRequiredService<PageRegistry>();
        Assert.Empty(registry.VisibleTo(session));
        session.Start(new WorkstationIdentity(1, "user", "User", role, 1, false));
        string[] expected = administrator
            ? [nameof(HomePage), nameof(EditPage), nameof(OpcNodeConfigPage), nameof(SettingPage), nameof(UserManagementPage)]
            : [nameof(HomePage)];
        Assert.Equal(expected, registry.VisibleTo(session).Select(page => page.Key));
        Assert.Equal("Menu_Home", registry.Pages[0].MenuKey);
        Assert.Equal("TabHeader_Home", registry.Pages[0].TabKey);
    }

    private sealed class HomePage : Page { }
    private sealed class EditPage : Page { }
}
