using Microsoft.Extensions.DependencyInjection;
using System.Windows.Controls;
using Station.Security;
using Station.Wpf;
using Station.Wpf.ProjectManagement;
using Station.Wpf.Views;
using Xunit;

namespace Station.Tests;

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
            ? [nameof(HomePage), nameof(EditPage), nameof(OpcNodeConfigPage), nameof(SettingPage)]
            : [nameof(HomePage)];
        Assert.Equal(expected, registry.VisibleTo(session).Select(page => page.Key));
        Assert.Equal("Menu_Home", registry.Pages[0].MenuKey);
        Assert.Equal("TabHeader_Home", registry.Pages[0].TabKey);
    }

    [Theory]
    [InlineData(WorkstationRole.Administrator, true)]
    [InlineData(WorkstationRole.Engineer, false)]
    [InlineData(WorkstationRole.Operator, false)]
    [InlineData(WorkstationRole.ReadOnly, false)]
    public void OnlyProjectAdministratorsSeeUserManagement(WorkstationRole role, bool visible)
    {
        var services = new ServiceCollection();
        services.AddProjectManagement();
        services.AddSingleton<PageRegistry>();
        using var provider = services.BuildServiceProvider();
        var registry = provider.GetRequiredService<PageRegistry>();
        var page = Assert.Single(registry.Pages, p => p.PageType == typeof(UserManagementPage));
        Assert.Equal(Permission.ManageUsers, page.Permission);
        Assert.Equal("Menu_Users", page.MenuKey);
        Assert.Equal("TabHeader_Users", page.TabKey);
        using var session = new WorkstationSession();
        Assert.DoesNotContain(page, registry.VisibleTo(session));
        session.Start(new WorkstationIdentity(1, "user", "User", role, 1, false));
        Assert.Equal(visible, registry.VisibleTo(session).Contains(page));
        var create = Assert.Single(registry.Pages, p => p.PageType == typeof(ManualWallCreatePage));
        Assert.Equal(Permission.EditWall, create.Permission);
        Assert.Equal(role is WorkstationRole.Engineer or WorkstationRole.Administrator,
            registry.VisibleTo(session).Contains(create));
    }

    private sealed class HomePage : Page { }
    private sealed class EditPage : Page { }
}
