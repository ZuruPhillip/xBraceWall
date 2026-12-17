using System.Reflection;
using CncWallStation.EntityFrameworkCore;
using CncWallStation.Models.Dtos;
using CncWallStation.Models.Entities;
using CncWallStation.Security;
using CncWallStation.Services.Application;
using CncWallStation.Services.OpcUa;
using CncWallStation.ViewModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CncWallStation.Tests;

public sealed class WorkstationAccessTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly TestTimeProvider _time = new();
    private readonly PasswordHasher<AppUser> _hasher = new();
    private readonly WorkstationSession _session = new();
    private TestDbFactory _factory = null!;
    private WorkstationAccounts _accounts = null!;
    private WorkstationAuthorization _authorization = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _connection.CreateCollation("utf8mb4_bin", string.CompareOrdinal);
        _factory = new TestDbFactory(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options);
        await using var db = _factory.CreateDbContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE WorkstationUser (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Username TEXT NOT NULL, NormalizedUsername TEXT NOT NULL UNIQUE, DisplayName TEXT NOT NULL,
                PasswordHash TEXT NOT NULL, Role INTEGER NOT NULL, Enabled INTEGER NOT NULL,
                MustChangePassword INTEGER NOT NULL, FailedAttempts INTEGER NOT NULL,
                LockedUntilUtc TEXT, SessionVersion INTEGER NOT NULL, Revision INTEGER NOT NULL
            );
            """);
        _accounts = new WorkstationAccounts(_factory, _hasher, _time, NullLogger<WorkstationAccounts>.Instance);
        _authorization = new WorkstationAuthorization(_session, _factory, NullLogger<WorkstationAuthorization>.Instance);
    }

    public async Task DisposeAsync()
    {
        _session.Dispose();
        await _connection.DisposeAsync();
    }

    [Theory]
    [InlineData(WorkstationRole.Administrator, true, true, true, true)]
    [InlineData(WorkstationRole.Engineer, true, false, false, false)]
    [InlineData(WorkstationRole.Operator, false, true, false, false)]
    [InlineData(WorkstationRole.ReadOnly, false, false, false, false)]
    public void EnforcesRoleMatrix(WorkstationRole role, bool audit, bool send, bool configure, bool manageUsers)
    {
        var expected = new Dictionary<Permission, bool>
        {
            [Permission.AuditWall] = audit,
            [Permission.PlcSend] = send,
            [Permission.Configure] = configure,
            [Permission.ManageUsers] = manageUsers
        };
        Assert.All(expected, entry => Assert.Equal(entry.Value, WorkstationAccess.Allows(role, entry.Key)));
        Assert.True(WorkstationAccess.Allows(role, Permission.Walls));
        Assert.False(WorkstationAccess.Allows((WorkstationRole)0, Permission.Walls));
    }

    [Fact]
    public async Task StartingWithExistingOperatorDoesNotCreateDefaultAdministrator()
    {
        await SeedAsync(WorkstationRole.Operator);
        await _accounts.InitializeEmptyUserTableAsync();
        Assert.Null(await _accounts.AuthenticateAsync("admin", "Zuru123!"));
        Assert.NotNull(await _accounts.AuthenticateAsync("Test.User", "temporary-sample"));
    }

    [Fact]
    public async Task LocksOnFifthFailureUntilFifteenMinutesPass()
    {
        await SeedAsync(WorkstationRole.Operator);
        for (var attempt = 0; attempt < 5; attempt++)
            Assert.Null(await _accounts.AuthenticateAsync("TEST.USER", "incorrect"));

        Assert.Null(await _accounts.AuthenticateAsync("Test.User", "temporary-sample"));
        _time.Utc = _time.Utc.AddMinutes(15);
        Assert.NotNull(await _accounts.AuthenticateAsync("test.user", "temporary-sample"));
    }

    [Fact]
    public async Task RequiresPasswordChangeBeforeStartingSession()
    {
        await SeedAsync(WorkstationRole.Operator, mustChange: true);
        var pending = Assert.IsType<WorkstationIdentity>(
            await _accounts.AuthenticateAsync("Test.User", "temporary-sample"));
        Assert.Throws<InvalidOperationException>(() => _session.Start(pending));

        var tooShort = await Assert.ThrowsAsync<AccountInputException>(
            () => _accounts.ChangePasswordAsync(pending, "12345"));
        Assert.Equal("Auth_PasswordLength", tooShort.Message);

        const string sixDigitPassword = "012345";
        var changed = await _accounts.ChangePasswordAsync(pending, sixDigitPassword);
        _session.Start(changed);
        Assert.False(changed.MustChangePassword);
        Assert.True(changed.SessionVersion > pending.SessionVersion);
        Assert.Null(await _accounts.AuthenticateAsync("Test.User", "temporary-sample"));
        Assert.NotNull(await _accounts.AuthenticateAsync("Test.User", sixDigitPassword));
    }

    [Fact]
    public async Task RejectsStaleRoleAndClearsSession()
    {
        var account = await SeedAsync(WorkstationRole.Operator);
        _session.Start(account);
        var invalidated = false;
        _session.Invalidated += (_, _) => invalidated = true;
        await using (var db = _factory.CreateDbContext())
        {
            var stored = await db.WorkstationUsers.SingleAsync();
            stored.Role = WorkstationRole.ReadOnly;
            stored.SessionVersion++;
            await db.SaveChangesAsync();
        }

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _authorization.RequireAsync(Permission.PlcSend));
        Assert.True(invalidated);
        Assert.Null(_session.Current);
        Assert.True(_session.Cancellation.IsCancellationRequested);
    }

    [Fact]
    public async Task DeniedActionDoesNotOpenPageWriteDatabaseOrCallOpc()
    {
        _session.Start(await SeedAsync(WorkstationRole.ReadOnly));
        using var tabs = new MainPageViewModel(new UnexpectedResolution(), NullLogger<MainPageViewModel>.Instance, _session);
        tabs.AddOrActivateTab("JsonEditPage", _ => throw new InvalidOperationException("Denied navigation ran its callback."));
        Assert.Empty(tabs.Tabs);

        var opc = DispatchProxy.Create<IOpcUaService, UnexpectedOpc>();
        var plc = new PlcDataAppService(_factory, _authorization, opc, NullLogger<PlcDataAppService>.Instance);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => plc.SaveDraftAsync(1, new List<PlcInstructionEntity>(), "other"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => plc.SendAsync(1, Array.Empty<PlcInstructionDto>()));
        Assert.NotNull(_session.Current);
        // The test database has no wall or PLC tables. A write or query outside authorization would fail differently.
    }

    private async Task<WorkstationIdentity> SeedAsync(WorkstationRole role, bool mustChange = false)
    {
        var user = new AppUser
        {
            Username = "Test.User", NormalizedUsername = "TEST.USER", DisplayName = "Test user", Role = role,
            MustChangePassword = mustChange, SessionVersion = 1
        };
        user.PasswordHash = _hasher.HashPassword(user, "temporary-sample");
        await using var db = _factory.CreateDbContext();
        db.WorkstationUsers.Add(user);
        await db.SaveChangesAsync();
        return user.Identity();
    }

    private sealed class TestTimeProvider : TimeProvider
    {
        public DateTimeOffset Utc { get; set; } = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Utc;
    }

    private sealed class TestDbFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options);
    }

    private sealed class UnexpectedResolution : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            throw new InvalidOperationException($"Denied navigation resolved {serviceType}.");
    }

    public class UnexpectedOpc : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            throw new InvalidOperationException($"Denied authorization reached OPC: {targetMethod?.Name}.");
    }
}
