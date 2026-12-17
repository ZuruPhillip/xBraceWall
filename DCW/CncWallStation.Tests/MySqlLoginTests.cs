using CncWallStation.EntityFrameworkCore;
using CncWallStation.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MySqlConnector;
using Xunit;

namespace CncWallStation.Tests;

public class MySqlLoginTests
{
    private sealed class LoginRehearsalAttribute : FactAttribute
    {
        public LoginRehearsalAttribute()
        {
            if (Environment.GetEnvironmentVariable("DCW_LOGIN_TEST_PIPE") == null)
                Skip = "Requires a disposable local MySQL named-pipe instance.";
        }
    }

    private sealed class Factory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options);
    }

    [LoginRehearsal]
    public async Task EmptyTableAllowsFirstLoginAndRestartPreservesChangedPassword()
    {
        var pipe = Environment.GetEnvironmentVariable("DCW_LOGIN_TEST_PIPE");
        Assert.StartsWith("dcw_login_", pipe);
        var connection = new MySqlConnectionStringBuilder
        {
            Server = ".", ConnectionProtocol = MySqlConnectionProtocol.NamedPipe, PipeName = pipe,
            UserID = "root", Database = "dcw_login_test", SslMode = MySqlSslMode.None
        };
        var factory = new Factory(new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql(connection.ConnectionString, new MySqlServerVersion(new Version(8, 0))).Options);
        var accounts = new WorkstationAccounts(factory, new PasswordHasher<AppUser>(), TimeProvider.System,
            NullLogger<WorkstationAccounts>.Instance);
        await accounts.VerifySchemaAsync();
        await Task.WhenAll(accounts.InitializeEmptyUserTableAsync(), accounts.InitializeEmptyUserTableAsync());
        var admin = Assert.IsType<WorkstationIdentity>(await accounts.AuthenticateAsync("admin", "Zuru123!"));
        Assert.True(admin.MustChangePassword);
        Assert.Equal(WorkstationRole.Administrator, admin.Role);
        await accounts.ChangePasswordAsync(admin, "login-test-only");
        await accounts.InitializeEmptyUserTableAsync();
        Assert.Null(await accounts.AuthenticateAsync("admin", "Zuru123!"));
        var signedIn = Assert.IsType<WorkstationIdentity>(await accounts.AuthenticateAsync("admin", "login-test-only"));
        Assert.False(signedIn.MustChangePassword);
        await using var db = factory.CreateDbContext();
        Assert.Equal(1, await db.WorkstationUsers.CountAsync());
    }
}
