using CncStation.Views;
using Station.EntityFrameworkCore;
using Station.Wpf.ViewModels;
using Station.Services.OpcUa;
using Station.Security;
using System.Reflection;
using CncStation.EntityFrameworkCore;
using AutoMapper;
using CncStation.Services.Configs;
using CncStation.Services.Mappings;
using CncStation.ViewModels;
using CncStation.Models;
using CncStation.Models.Dtos;
using CncStation.Models.Entities;
using CncStation.Services.Application;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ProductionManager;
using ProductionManager.Services;

namespace CncStation.Test;

public sealed class WorkstationAccessTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly TestTimeProvider _time = new();
    private readonly PasswordHasher<AppUser> _hasher = new();
    private readonly WorkstationSession _session = new();
    private TestDbFactory _factory = null!;
    private WorkstationAccounts _accounts = null!;
    private WorkstationAuthorization _authorization = null!;

    [Fact]
    public void CncStartupUsesRenamedResourcesAndPreservesLocalIdentity()
    {
        var options = App.CreateStationOptions();
        Assert.Equal("CncStation", options.Name);
        Assert.Equal("CncWallStation", options.LocalIdentity);
        Assert.False(string.IsNullOrWhiteSpace(options.Resources.GetString("AppTitle")));
        var assembly = typeof(Station.Wpf.StationRuntime).Assembly;
        using var stream = assembly.GetManifestResourceStream("Station.Wpf.g.resources");
        Assert.NotNull(stream);
        using var resources = new System.Resources.ResourceReader(stream);
        var keys = resources.Cast<System.Collections.DictionaryEntry>().Select(entry => (string)entry.Key);
        Assert.Contains("styles/sharedstyles.baml", keys);
    }

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _connection.CreateCollation("utf8mb4_bin", string.CompareOrdinal);
        _factory = new TestDbFactory(new DbContextOptionsBuilder<CncDbContext>().UseSqlite(_connection).Options);
        await using var db = _factory.CreateDbContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE workstation_user (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                username TEXT NOT NULL, normalized_username TEXT NOT NULL UNIQUE, display_name TEXT NOT NULL,
                password_hash TEXT NOT NULL, enabled INTEGER NOT NULL,
                must_change_password INTEGER NOT NULL, failed_attempts INTEGER NOT NULL,
                locked_until_utc TEXT, session_version INTEGER NOT NULL, revision INTEGER NOT NULL
            );
            CREATE TABLE user_station_role(user_id INTEGER,station_id INTEGER,role_id INTEGER,PRIMARY KEY(user_id,station_id));
            CREATE TABLE station(id INTEGER PRIMARY KEY,enabled INTEGER);
            INSERT INTO station VALUES (0,1);
            """);
        _accounts = new WorkstationAccounts(new StationDbContextFactory<CncDbContext>(_factory), _hasher, _time, NullLogger<WorkstationAccounts>.Instance);
        _authorization = new WorkstationAuthorization(_session, new StationDbContextFactory<CncDbContext>(_factory), NullLogger<WorkstationAuthorization>.Instance);
    }

    [Fact]
    public void StationTablesUseUnprefixedSnakeCase()
    {
        using var db = _factory.CreateDbContext();
        var tables = db.Model.GetRelationalModel().Tables.Select(t => t.Name).Order().ToArray();
        Assert.Equal(new[]
        {
            "cnc_data_check_record", "cnc_machining_exception", "cnc_machining_record", "cnc_plc_instruction", "cnc_validation_error",
            "cnc_wall", "opc_node", "opc_node_group", "opc_write_record", "project", "user_station_role", "workstation_user"
        }, tables);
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
    public async Task EmptyStationGetsAdminAndSubsequentInitializationPreservesChangedPassword()
    {
        await RunAdminSeedAsync();
        await RunAdminSeedAsync();
        await using var db = _factory.CreateDbContext();
        var admin = await db.WorkstationUsers.AsNoTracking().SingleAsync();
        Assert.Equal("admin", admin.Username);
        Assert.Equal("ADMIN", admin.NormalizedUsername);
        admin.Role = (await db.StationRoles.SingleAsync()).Role;
        Assert.Equal(WorkstationRole.Administrator, admin.Role);
        Assert.True(admin.Enabled);
        Assert.True(admin.MustChangePassword);
        Assert.True(admin.SessionVersion > 0);
        Assert.True(admin.Revision > 0);
        await _accounts.ChangePasswordAsync(admin.Identity(), "local-test-replacement");
        await RunAdminSeedAsync();
        Assert.False((await _accounts.AuthenticateAsync("admin", "local-test-replacement"))!.MustChangePassword);
    }

    [Fact]
    public async Task SeedLeavesAnExistingStationAccountAlone()
    {
        await SeedAsync(WorkstationRole.Operator);
        await RunAdminSeedAsync();
        await using var db = _factory.CreateDbContext();
        Assert.Equal(WorkstationRole.Operator, (await db.StationRoles.SingleAsync()).Role);
    }

    private async Task RunAdminSeedAsync()
    {
        using var stream = typeof(WorkstationAccounts).Assembly.GetManifestResourceStream("Unified.006_seed.sql")!;
        using var reader = new System.IO.StreamReader(stream);
        // SQLite uses BEGIN and has no FOR UPDATE clause. The INSERT is identical on both providers.
        var sql = (await reader.ReadToEndAsync()).Replace("START TRANSACTION;", "BEGIN TRANSACTION;").Replace(" FOR UPDATE;", ";")
            .Replace("SET @seeded_admin = IF(ROW_COUNT() = 1, LAST_INSERT_ID(), NULL);", "")
            .Replace("@seeded_admin IS NOT NULL", "changes()=1").Replace("@seeded_admin", "last_insert_rowid()");
        await using var db = _factory.CreateDbContext();
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS workstation_account_guard (Id INTEGER PRIMARY KEY); INSERT OR IGNORE INTO workstation_account_guard VALUES (1);");
        await db.Database.ExecuteSqlRawAsync(sql);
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
            (await db.StationRoles.SingleAsync()).Role = WorkstationRole.ReadOnly;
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
        using var tabs = new MainPageViewModel(new UnexpectedResolution(), NullLogger<MainPageViewModel>.Instance, _session,
            new PageRegistry([new WorkstationPage(nameof(JsonEditPage), "Menu_JsonEditor", "TabHeader_JsonEditor", typeof(JsonEditPage), Permission.EditWall)]));
        tabs.AddOrActivateTab("JsonEditPage", _ => throw new InvalidOperationException("Denied navigation ran its callback."));
        Assert.Empty(tabs.Tabs);

        var opc = DispatchProxy.Create<IOpcUaService, UnexpectedOpc>();
        var plc = new PlcDataAppService(_factory, _authorization, opc, NullLogger<PlcDataAppService>.Instance, null!,null!);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => plc.SaveDraftAsync(1, new List<PlcInstructionEntity>(), "other", null));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => plc.SendAsync(1, Array.Empty<PlcInstructionDto>(), null));
        Assert.NotNull(_session.Current);
        // The test database has no wall or PLC tables. A write or query outside authorization would fail differently.
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LegacyCommandAndProjectionUseIndependentDatabasesAndCanResume(bool interruptedAfterCentralCompletion)
    {
        _session.Start(await SeedAsync(WorkstationRole.Administrator));
        await using var local = new SqliteConnection("Data Source=:memory:");
        await local.OpenAsync();
        local.CreateCollation("utf8mb4_bin", string.CompareOrdinal);
        var jobsDb = new TestDbFactory(new DbContextOptionsBuilder<CncDbContext>().UseSqlite(local).Options);
        await using var jobsContext = jobsDb.CreateDbContext();
        await jobsContext.Database.EnsureCreatedAsync();
        var project = new ProjectEntity("Unit", null, null, "admin", 1);
        jobsContext.Add(project);
        await jobsContext.SaveChangesAsync();
        var legacy = new WallEntity(project.Id, "A", project.ProjectName, 1, "{}");
        legacy.SetAuditStatus(1, "admin");
        jobsContext.Add(legacy);
        await jobsContext.SaveChangesAsync();

        await using var central = new SqliteConnection("Data Source=:memory:");
        await central.OpenAsync();
        var factory = new CentralFactory(new DbContextOptionsBuilder<ProductionDbContext>().UseSqlite(central).Options);
        await using var db = factory.CreateDbContext();
        await db.Database.EnsureCreatedAsync();
        var options = new ProductionOptions(ProcessCode.Cnc, central.ConnectionString);
        var guard = new ProductionSchemaGuard(factory, options, NullLogger<ProductionSchemaGuard>.Instance);
        await guard.CheckAsync();
        var actor = new SessionProductionActor(_authorization, App.CreateStationOptions(), options, _session);
        var imports = new MjsonImportService(factory, guard, actor);
        var releases = new WallReleaseService(factory, guard, actor);
        var reader = new WallDataReader(factory, guard, actor);
        var tasks = new ProcessTaskService(factory, guard, actor);
        var jobs = new CncProductionJobs(jobsDb, imports, releases, reader, tasks, guard, _authorization);
        Assert.Equal(1, await jobs.MigrateAsync());
        Assert.Equal(0, await jobs.MigrateAsync());
        await jobsContext.Entry(legacy).ReloadAsync();
        Assert.Equal(legacy.CentralVersionId, Assert.Single(await tasks.ReadyAsync()).WallVersionId);
        Assert.Equal(8, await db.ProcessTasks.CountAsync());

        var imported = await imports.ImportWallAsync("Other", "A", 2, "{}");
        await jobs.SynchronizeAsync();
        var other = await jobsContext.Walls.SingleAsync(w => w.ProjectName == "Other");
        Assert.NotEqual(legacy.CentralWallId, other.CentralWallId);
        await jobs.AuditAsync(other, true);
        const string revision = """{"revision":2}""";
        await imports.ImportWallAsync("Other", "A", 2, revision);
        Assert.Contains(imported.WallIds.Single(), await jobs.SynchronizeAsync());
        await jobsContext.Entry(other).ReloadAsync();
        Assert.Equal("{}", other.BimJsonData);
        await Assert.ThrowsAsync<InvalidOperationException>(() => jobs.ImportDraftAsync(other, "{}"));
        var mapping = new MapperConfiguration(cfg => cfg.AddProfile<CncStationAutoMapperProfile>());
        mapping.AssertConfigurationIsValid();
        var wallService = new WallAppService(jobsDb, mapping.CreateMapper(), _authorization, NullLogger<WallAppService>.Instance, jobs);
        var editor = new JsonEditPageViewModel(wallService, new JsonKeyTranslationConfig(), _session, reader);
        await editor.SetWallIdAsync("Other/A");
        Assert.False(editor.HasError, editor.ErrorMessage);
        Assert.Contains("revision", editor.JsonText);
        await editor.SetWallIdAsync("A");
        Assert.True(editor.HasError);
        Assert.Empty(editor.FormattedJsonText);
        await jobs.AuditAsync(other, true);
        await jobsContext.Entry(other).ReloadAsync();
        Assert.Equal(revision, other.BimJsonData);
        Assert.Equal(3, await db.WallVersions.CountAsync());

        var plc = new PlcDataAppService(jobsDb, _authorization, DispatchProxy.Create<IOpcUaService, UnexpectedOpc>(),
            NullLogger<PlcDataAppService>.Instance, jobs,new TaskRevisionService(factory,actor));
        var premature = await Assert.ThrowsAsync<InvalidOperationException>(
            () => plc.SendAsync(other.Id, [new PlcInstructionDto()], other.CentralVersionId));
        Assert.Contains("CNC 任务尚未到达", premature.Message);
        var obsolete = await Assert.ThrowsAsync<InvalidOperationException>(
            () => plc.SendAsync(other.Id, [new PlcInstructionDto()], legacy.CentralVersionId));
        Assert.Contains("版本已变更", obsolete.Message);
        Assert.Empty(await jobsContext.OpcWriteRecords.ToListAsync());

        var opc = DispatchProxy.Create<IOpcUaService, RecordingOpc>();
        var allowed = new PlcDataAppService(jobsDb, _authorization, opc, NullLogger<PlcDataAppService>.Instance, jobs,new TaskRevisionService(factory,actor));
        Assert.True(await tasks.ClaimAsync((await jobs.TaskForAsync(legacy)).Id));
        var count = await allowed.SendAsync(legacy.Id, [new PlcInstructionDto { T = 3 }], legacy.CentralVersionId);
        Assert.Equal(9, count);
        var nodes = ((RecordingOpc)(object)opc).Nodes!;
        Assert.Equal(3, nodes.Single(n => n.Key.EndsWith(".T")).Value);
        var logged = await jobsContext.OpcWriteRecords.ToListAsync();
        Assert.Single(logged.GroupBy(r => r.GroupId));
        Assert.Equal(nodes.Keys.Order(), logged.Select(r => r.NodeId).Order());

        var machining = new MachiningAppService(jobsDb, _authorization, NullLogger<MachiningAppService>.Instance,
            jobs, tasks, reader);
        Assert.DoesNotContain(await machining.GetWallQueueAsync(),r=>r.Status==(int)ProcessStatus.加工中);
        legacy.UpdateStatus((int)ProcessStatus.待加工, "admin");
        await jobsContext.SaveChangesAsync();
        Assert.Equal(legacy.Id, Assert.Single(await machining.GetWallQueueAsync()).Id);
        await machining.StartMachiningAsync(legacy.Id, "admin");
        Assert.Empty(await tasks.ReadyAsync());
        Assert.Equal((int)ProcessStatus.加工中, Assert.Single(await machining.GetWallQueueAsync()).Status);
        await Assert.ThrowsAsync<InvalidOperationException>(() => machining.StartMachiningAsync(legacy.Id, "admin"));
        if (interruptedAfterCentralCompletion)
            await tasks.CompleteAsync((await jobs.TaskForAsync(legacy)).Id);
        else
            await machining.CompleteMachiningAsync(legacy.Id, "admin");
        Assert.Empty(await machining.GetWallQueueAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => machining.CompleteMachiningAsync(legacy.Id, "admin"));
        Assert.Single(await jobsContext.MachiningRecords.ToListAsync());
        var glue = await db.ProcessTasks.SingleAsync(t => t.ProcessCode == ProcessCode.Glue && t.WallVersionId == legacy.CentralVersionId);
        Assert.Equal(ProcessTaskStatus.Ready, glue.Status);
    }

    private sealed class CentralFactory(DbContextOptions<ProductionDbContext> options) : IDbContextFactory<ProductionDbContext>
    {
        public ProductionDbContext CreateDbContext() => new(options);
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
        db.StationRoles.Add(new UserStationRole { User = user, StationId = 0, Role = role });
        await db.SaveChangesAsync();
        return user.Identity();
    }

    private sealed class TestTimeProvider : TimeProvider
    {
        public DateTimeOffset Utc { get; set; } = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Utc;
    }

    private sealed class TestDbFactory(DbContextOptions<CncDbContext> options) : IDbContextFactory<CncDbContext>
    {
        public CncDbContext CreateDbContext() => new(options);
    }

    private sealed class UnexpectedResolution : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            throw new InvalidOperationException($"Denied navigation resolved {serviceType}.");
    }

    public class RecordingOpc : DispatchProxy
    {
        public IReadOnlyDictionary<string, object>? Nodes { get; private set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Assert.Equal(nameof(IOpcUaService.WriteNodesAsync), targetMethod?.Name);
            Nodes = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object>>(args![0]);
            return Task.CompletedTask;
        }
    }

    public class UnexpectedOpc : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            throw new InvalidOperationException($"Denied authorization reached OPC: {targetMethod?.Name}.");
    }
}
