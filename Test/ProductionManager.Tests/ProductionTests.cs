using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MySqlConnector;
using ProductionManager.Services;
using Station.Security;
using Xunit;

namespace ProductionManager.Tests;

public sealed class ProductionTests : IAsyncLifetime
{
    private readonly string _connection = $"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False";
    private readonly Actor _actor = new();
    private SqliteConnection _anchor = null!;
    private Factory _factory = null!;
    private ProductionSchemaGuard _guard = null!;
    private MjsonImportService Imports => new(_factory, _guard, _actor);
    private WallReleaseService Releases => new(_factory, _guard, _actor);
    private MouldBatchService Moulds => new(_factory, _guard, _actor);
    private ProcessTaskService Tasks => new(_factory, _guard, _actor);
    private const string Sample = """{"aacSlices":[{"id":"a","contour":[{"x":0,"y":0},{"x":1,"y":2}]},{"id":"b","contour":[{"x":0,"y":0}]}]}""";

    public async Task InitializeAsync()
    {
        _anchor = new(_connection);
        await _anchor.OpenAsync();
        _factory = new(new DbContextOptionsBuilder<ProductionDbContext>().UseSqlite(_connection).Options);
        await using var db = _factory.CreateDbContext();
        await db.Database.EnsureCreatedAsync();
        _guard = new(_factory, new(ProcessCode.Cnc, _connection), NullLogger<ProductionSchemaGuard>.Instance);
        await _guard.CheckAsync();
    }

    public Task DisposeAsync() => _anchor.DisposeAsync().AsTask();

    [Fact]
    public async Task Tb006ImportsOriginalFilesAndDeduplicatesWithinWall()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "TB006");
        var result = await Imports.ImportFolderAsync(path);
        Assert.Empty(result.Errors);
        Assert.Equal(8, result.Batch.NewWalls);
        var again = await Imports.ImportFolderAsync(path);
        Assert.Equal(8, again.Batch.Unchanged);
        Assert.Equal(0, again.Batch.NewVersions);
        await using var db = _factory.CreateDbContext();
        Assert.Equal(53, await db.WallSlices.CountAsync());
        Assert.True(await db.WallSlices.GroupBy(s => s.SliceCode).AnyAsync(g => g.Count() > 1));
        var file = Directory.GetFiles(Path.Combine(path, "0", "Walls"))[0];
        var json = await File.ReadAllTextAsync(file);
        var changed = await Imports.ImportWallAsync("TB006", Path.GetFileNameWithoutExtension(file), 1, json + " ");
        Assert.Equal(1, changed.Batch.NewVersions);
        var version = await db.WallVersions.SingleAsync(v => v.VersionNo == 2);
        Assert.Equal(WallVersionStatus.Pending, version.Status);
        Assert.Equal(json + " ", version.BimJson);
    }

    [Fact]
    public async Task FileAndFolderImportsPreserveIdenticalUtf8BytesAndProjectIdentity()
    {
        var root = Directory.CreateTempSubdirectory("xbrace-import-");
        try
        {
            var walls = root.CreateSubdirectory(Path.Combine("3", "Walls"));
            var file = Path.Combine(walls.FullName, "W1.mjson");
            var bytes = Encoding.UTF8.GetBytes("\uFEFF{\r\n  \"name\": \"测试墙\"\r\n}\r\n");
            await File.WriteAllBytesAsync(file, bytes);
            var first = await Imports.ImportFileAsync(file);
            var retry = await Imports.ImportFolderAsync(root.FullName);
            Assert.Empty(first.Errors);
            Assert.Equal(1, first.Batch.NewWalls);
            Assert.Equal(1, retry.Batch.Unchanged);
            Assert.Equal(first.WallIds.Single(), retry.WallIds.Single());
            await using var db = _factory.CreateDbContext();
            var wall = await db.Walls.Include(w => w.Project).SingleAsync();
            Assert.Equal(root.Name, wall.Project.Code);
            Assert.Equal(4, wall.Floor);
            var version = await db.WallVersions.SingleAsync();
            Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), version.ContentHash);
            Assert.Equal(bytes, Encoding.UTF8.GetBytes(version.BimJson));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private async Task<long> ImportAsync(string json)
    {
        var result = await Imports.ImportWallAsync("P", "W", 1, json);
        Assert.Empty(result.Errors);
        await using var db = _factory.CreateDbContext();
        return (await db.Walls.SingleAsync()).CurrentVersionId!.Value;
    }

    [Fact]
    public async Task TwoMouldsMustFinishBeforeWallCanFlow()
    {
        var id = await ImportAsync(Sample);
        Assert.Empty(await Moulds.PendingAsync());
        await Releases.ReleaseAsync(id);
        await using var db = _factory.CreateDbContext();
        var wallTasks = await db.ProcessTasks.AsNoTracking().ToListAsync();
        Assert.Equal(4, wallTasks.Count);
        Assert.All(wallTasks, t => Assert.Equal(ProcessTaskStatus.NotReached, t.Status));
        var slices = await Moulds.PendingAsync();
        foreach (var slice in slices)
        {
            _actor.Process = ProcessCode.Batching;
            await Moulds.CreateAsync(slice.SliceCode, "M", [slice.Id]);
            foreach (var step in new[] { ProcessCode.Batching, ProcessCode.Demould, ProcessCode.Curing, ProcessCode.Cutting })
                await RunNextAsync(step);
            _actor.Process = ProcessCode.Splice;
            Assert.Equal(slice == slices[^1] ? 1 : 0, (await Tasks.ReadyAsync()).Count);
        }
        foreach (var step in new[] { ProcessCode.Splice, ProcessCode.Flip, ProcessCode.Cnc, ProcessCode.Glue })
            await RunNextAsync(step);
        Assert.All(await db.ProcessTasks.AsNoTracking().ToListAsync(), t => Assert.Equal(ProcessTaskStatus.Completed, t.Status));
    }

    private async Task RunNextAsync(ProcessCode process)
    {
        _actor.Process = process;
        var task = Assert.Single(await Tasks.ReadyAsync());
        Assert.True(await Tasks.ClaimAsync(task.Id));
        await Tasks.CompleteAsync(task.Id);
    }

    [Fact]
    public async Task ReplacesUnstartedReleaseAndRefusesAfterBatching()
    {
        var first = await ImportAsync(Sample);
        await Releases.ReleaseAsync(first);
        await Releases.WithdrawAsync(first);
        await Releases.ReleaseAsync(first);
        var second = await ImportAsync(Sample + " ");
        await Releases.ReleaseAsync(second);
        await using var db = _factory.CreateDbContext();
        Assert.Equal(4, await db.ProcessTasks.CountAsync(t => t.Status == ProcessTaskStatus.Cancelled));
        var slice = (await Moulds.PendingAsync())[0];
        await Moulds.CreateAsync("M1", "A", [slice.Id]);
        var third = await ImportAsync(Sample + "  ");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Releases.ReleaseAsync(third));
        Assert.Equal(second, (await db.Walls.SingleAsync()).ReleasedVersionId);
        Assert.Equal(WallVersionStatus.Pending, (await db.WallVersions.FindAsync(third))!.Status);
    }

    [Fact]
    public async Task TwoConnectionsCanOnlyClaimOnce()
    {
        var version = await ImportAsync("{}");
        await Releases.ReleaseAsync(version);
        _actor.Process = ProcessCode.Splice;
        var id = Assert.Single(await Tasks.ReadyAsync()).Id;
        using var gate = new Barrier(2);
        async Task<bool> Claim() { gate.SignalAndWait(); return await Tasks.ClaimAsync(id); }
        var claimed = await Task.WhenAll(Task.Run(Claim), Task.Run(Claim));
        Assert.Single(claimed.Where(c => c));
    }

    [Fact]
    public async Task RenameScriptOnlyChangesExactLegacyNamesAndCanRunTwice()
    {
        var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Sql", "03_rename_cnc_station.sql"));
        // Run the DML in isolation with SQLite's transaction syntax.
        sql = sql.Replace("USE `AACWallProduction`;", "").Replace("START TRANSACTION;", "BEGIN;");
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE process_task (StationName TEXT);
            CREATE TABLE import_batch (StationName TEXT);
            INSERT INTO process_task VALUES ('CncWallStation'), ('CncStation'), ('SpliceStation'), ('cncwallstation'), (NULL);
            INSERT INTO import_batch SELECT * FROM process_task;
            """;
        await command.ExecuteNonQueryAsync();
        for (var pass = 0; pass < 2; pass++)
        {
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
            foreach (var table in new[] { "process_task", "import_batch" })
            {
                command.CommandText = $"SELECT COALESCE(StationName, '-') FROM {table} ORDER BY rowid";
                await using var reader = await command.ExecuteReaderAsync();
                var actual = new List<string>();
                while (await reader.ReadAsync()) actual.Add(reader.GetString(0));
                Assert.Equal(new[] { "CncStation", "CncStation", "SpliceStation", "cncwallstation", "-" }, actual);
            }
        }
    }

    [Theory]
    [InlineData("CncWallStation")]
    [InlineData("CncStation")]
    public async Task CncCanResumeResetAndFinishExistingClaims(string owner)
    {
        var version = await ImportAsync(Sample);
        await Releases.InitializeLegacyAsync(version, ProcessTaskStatus.Ready);
        _actor.Process = ProcessCode.Cnc;
        var id = Assert.Single(await Tasks.ReadyAsync()).Id;
        Assert.True(await Tasks.ClaimAsync(id));
        Assert.Equal("CncStation", (await Tasks.ForWallAsync(version))!.StationName);
        await using var db = _factory.CreateDbContext();
        var task = db.ProcessTasks.Where(t => t.Id == id);
        await task.ExecuteUpdateAsync(u => u.SetProperty(t => t.StationName, owner));
        _actor.NameOverride = "AnotherStation";
        Assert.Empty(await Tasks.ReadyAsync(true));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Tasks.ResetAsync(id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Tasks.CompleteAsync(id));
        _actor.NameOverride = CncStationIdentity.Name;
        Assert.Equal(id, Assert.Single(await Tasks.ReadyAsync(true)).Id);
        await Tasks.ResetAsync(id);
        Assert.True(await Tasks.ClaimAsync(id));
        await task.ExecuteUpdateAsync(u => u.SetProperty(t => t.StationName, owner));
        await Tasks.CompleteAsync(id);
        Assert.Equal(ProcessTaskStatus.Completed, (await Tasks.ForWallAsync(version))!.Status);
    }

    [Fact]
    public async Task MigratingAgainPreservesAdvancedTaskAndHistory()
    {
        var first = await ImportAsync(Sample);
        await Releases.InitializeLegacyAsync(first, ProcessTaskStatus.Ready);
        _actor.Process = ProcessCode.Cnc;
        Assert.True(await Tasks.ClaimAsync(Assert.Single(await Tasks.ReadyAsync()).Id));
        await Releases.InitializeLegacyAsync(await ImportAsync(Sample), ProcessTaskStatus.Ready);
        await using var db = _factory.CreateDbContext();
        Assert.True((await db.Walls.SingleAsync()).IsLegacy);
        Assert.Single(await db.WallVersions.ToListAsync());
        Assert.Equal(8, await db.ProcessTasks.CountAsync());
        Assert.Equal(ProcessTaskStatus.InProgress, (await Tasks.ForWallAsync(first))!.Status);
    }

    [Fact]
    public async Task VersionMismatchDisablesProductionAndReportsOnce()
    {
        await using var db = _factory.CreateDbContext();
        await db.SchemaInfos.ExecuteUpdateAsync(u => u.SetProperty(s => s.Version, 2));
        await _guard.CheckAsync();
        Assert.False(_guard.IsAvailable);
        Assert.NotNull(_guard.TakeNotice());
        Assert.Null(_guard.TakeNotice());
        await Assert.ThrowsAsync<ProductionUnavailableException>(() => Imports.ImportWallAsync("P", "W", 1, "{}"));
        Assert.Empty(await db.ImportBatches.ToListAsync());
    }

    [Fact]
    public async Task InvalidWallRollsBackAndLgsIsCountedSeparately()
    {
        var bad = await Imports.ImportWallAsync("P", "bad", 1, """{"aacSlices":[{"id":"bad","contour":[]}]}""");
        Assert.Equal(1, bad.Batch.Failed);
        var lgs = await Imports.ImportWallAsync("P", "lgs", 1, """{"nogs":[]}""");
        Assert.Equal(1, lgs.Batch.Skipped);
        await using var db = _factory.CreateDbContext();
        Assert.Empty(await db.Walls.ToListAsync());
    }

    [Fact]
    public async Task ScrappingACutSliceBlocksSpliceUntilTheReplacementIsCut()
    {
        await Releases.ReleaseAsync(await ImportAsync(Sample));
        var ids = (await Moulds.PendingAsync()).Select(s => s.Id).ToArray();
        await Moulds.CreateAsync("m1", "m", ids);
        foreach (var step in new[] { ProcessCode.Batching, ProcessCode.Demould, ProcessCode.Curing, ProcessCode.Cutting })
            await RunNextAsync(step);
        await Moulds.ScrapAsync(ids[0]);
        _actor.Process = ProcessCode.Splice;
        Assert.Empty(await Tasks.ReadyAsync());
        _actor.Process = ProcessCode.Batching;
        Assert.Equal(ids[0], Assert.Single(await Moulds.PendingAsync()).Id);
        await Moulds.CreateAsync("m2", "m", [ids[0]]);
        foreach (var step in new[] { ProcessCode.Batching, ProcessCode.Demould, ProcessCode.Curing, ProcessCode.Cutting, ProcessCode.Splice })
            await RunNextAsync(step);
    }

    [Theory]
    [InlineData("Database=AACWallProduction", "station-db", "cnc")]
    [InlineData("Server=shared-db;User ID=production;Database=AACWallProduction", "shared-db", "production")]
    public void ResolvesProductionConnectionAndGeneratesMySqlModel(string production, string server, string user)
    {
        using var services = Register(production);
        var options = services.GetRequiredService<ProductionOptions>();
        var connection = new MySqlConnectionStringBuilder(options.ConnectionString);
        Assert.Equal("AACWallProduction", connection.Database);
        Assert.Equal(server, connection.Server);
        Assert.Equal(user, connection.UserID);
        using var db = services.GetRequiredService<IDbContextFactory<ProductionDbContext>>().CreateDbContext();
        var ddl = db.Database.GenerateCreateScript();
        Assert.Contains("MEDIUMTEXT", ddl, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CK_ProcessTask_Unit", ddl);
        Assert.Contains("UX_WallVersion_WallId_ContentHash", ddl);
        Assert.Equal(10, db.Model.GetEntityTypes().Count());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("bad setting")]
    public async Task InvalidProductionConfigurationLeavesStationHostRunning(string? production)
    {
        using var services = Register(production);
        await services.GetRequiredService<IHostedService>().StartAsync(default);
        var guard = services.GetRequiredService<ProductionSchemaGuard>();
        Assert.False(guard.IsAvailable);
        Assert.Contains("ConnectionStrings:Production", guard.TakeNotice());
        Assert.Throws<ProductionUnavailableException>(guard.EnsureAvailable);
    }

    [Fact]
    public async Task DeploymentScriptsMatchMappedTablesColumnsAndRoute()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Sql");
        var create = await File.ReadAllTextAsync(Path.Combine(folder, "01_create_production_database.sql"));
        var schema = await File.ReadAllTextAsync(Path.Combine(folder, "02_production_schema.sql"));
        foreach (var name in new[] { "01_create_production_database.sql", "02_production_schema.sql" })
        {
            using var stream = typeof(ProductionDbContext).Assembly.GetManifestResourceStream(name);
            Assert.NotNull(stream);
            using var reader = new StreamReader(stream);
            Assert.Equal(await File.ReadAllTextAsync(Path.Combine(folder, name)), await reader.ReadToEndAsync());
        }
        Assert.Contains("CREATE DATABASE IF NOT EXISTS `AACWallProduction`", create);
        Assert.Contains("utf8mb4_0900_ai_ci", create);
        Assert.Contains("USE `AACWallProduction`", schema);
        var tables = Regex.Matches(schema, @"CREATE TABLE IF NOT EXISTS `(?<name>\w+)` \((?<body>.*?)\) ENGINE=InnoDB;", RegexOptions.Singleline)
            .ToDictionary(m => m.Groups["name"].Value, m => m.Groups["body"].Value);
        await using var db = _factory.CreateDbContext();
        var entities = db.Model.GetRelationalModel().Tables.ToList();
        Assert.Equal(entities.Count, tables.Count);
        foreach (var table in entities)
        {
            Assert.Matches("^[a-z]+(_[a-z]+)*$", table.Name);
            Assert.False(table.Name.StartsWith("tb_", StringComparison.Ordinal));
            var body = tables[table.Name];
            var columns = Regex.Matches(body, @"^    `(\w+)` ", RegexOptions.Multiline)
                .Select(match => match.Groups[1].Value);
            Assert.Equal(table.Columns.Select(column => column.Name).Order(), columns.Order());
            foreach (var unique in table.Indexes.Where(i => i.IsUnique))
                Assert.Contains($"UNIQUE KEY `{unique.Name}` ({string.Join(", ", unique.Columns.Select(c => $"`{c.Name}`"))})", body);
        }
        var steps = await db.ProcessSteps.ToListAsync();
        Assert.Equal(8, steps.Count);
        foreach (var step in steps)
            Assert.Contains($"({(int)step.Code}, '{step.Name}', {(int)step.Line}, {step.Sequence}, {(int)step.Unit})", schema);
        Assert.Contains($"INSERT INTO `schema_info` (`Id`, `Version`) VALUES (1, {ProductionDbContext.SchemaVersion})", schema);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("invalid", true)]
    public void CentralDatabaseUsesStationInitializationSetting(string? setting, bool expected)
    {
        using var services = Register("Database=AACWallProduction", setting);
        Assert.Equal(expected, services.GetRequiredService<ProductionOptions>().AutoInitialize);
    }

    private static ServiceProvider Register(string? production, string? setting = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Database:AutoInitialize"] = setting,
            ["ConnectionStrings:Production"] = production,
            ["ConnectionStrings:Default"] = "Server=station-db;User ID=cnc;Database=local"
        }).Build();
        return new ServiceCollection().AddLogging().AddXBraceProduction(configuration, ProcessCode.Cnc).BuildServiceProvider();
    }

    private sealed class Factory(DbContextOptions<ProductionDbContext> options) : IDbContextFactory<ProductionDbContext>
    {
        public ProductionDbContext CreateDbContext() => new(options);
    }

    private sealed class Actor : IProductionActor
    {
        public ProcessCode Process { get; set; } = ProcessCode.Batching;
        public string? NameOverride { get; set; }
        public string StationName => NameOverride ?? (Process == ProcessCode.Cnc ? CncStationIdentity.Name : Process.ToString());
        public Task<string> RequireAsync(Permission permission) => Task.FromResult("test");
    }
}
