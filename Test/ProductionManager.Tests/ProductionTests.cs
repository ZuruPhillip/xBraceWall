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
using Newtonsoft.Json.Linq;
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

    [Fact]
    public async Task BimListsPinTaskRevisionAndSeparateProjectsStationsAndPermissions()
    {
        var first = await ImportAsync(Sample);
        await Releases.ReleaseAsync(first);
        var second = await ImportAsync(Sample + " ");
        await Imports.ImportWallAsync("P2", "W", 1, Sample);
        _actor.Process = ProcessCode.Splice;
        _actor.StationId = 11;
        var reader = new BimWallReader(_factory, _actor);
        Assert.Equal(2, (await reader.ListAsync(false, wall: "W")).Count);
        Assert.Equal(second, Assert.Single(await reader.ListAsync(false, "P", "W")).VersionId);
        await using var db = _factory.CreateDbContext();
        var task = await db.ProcessTasks.SingleAsync(t => t.WallVersionId == first && t.ProcessCode == ProcessCode.Splice);
        foreach (var (status, station, visible) in new (ProcessTaskStatus, long?, bool)[] {
            (ProcessTaskStatus.NotReached,null,false), (ProcessTaskStatus.Ready,null,true),
            (ProcessTaskStatus.InProgress,11,true), (ProcessTaskStatus.InProgress,12,false),
            (ProcessTaskStatus.Completed,11,false), (ProcessTaskStatus.Cancelled,11,false) })
        {
            task.Status = status;
            task.StationId = station;
            await db.SaveChangesAsync();
            var rows = await reader.ListAsync(true);
            if (visible) Assert.Equal(first, Assert.Single(rows).VersionId);
            else Assert.Empty(rows);
        }
        task.Status = ProcessTaskStatus.Ready;
        task.StationId = null;
        await db.SaveChangesAsync();
        _actor.LineId = 2;
        Assert.Empty(await reader.ListAsync(true));
        Assert.Equal(Sample, await reader.ReadAsync(first));
        _actor.Deny = Permission.Preview;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reader.ReadAsync(first));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reader.ListAsync(false, preview: true));
        _actor.Deny = Permission.Walls;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reader.ListAsync(true));
    }

    [Fact]
    public async Task WorkPagesClampAndFilterWithoutMixingLatestAndTaskVersions()
    {
        _actor.Process = ProcessCode.Splice;
        var reader = new BimWallReader(_factory, _actor);
        await using var db = _factory.CreateDbContext();
        for (int i = 0; i < 23; i++)
        {
            var code = $"W{i:D2}";
            var json = JObject.Parse(Sample);
            json["wallName"] = $"North wall {i}";
            var source = json.ToString();
            await Imports.ImportWallAsync("Paging", code, 1, source);
            var first = (await reader.ListAsync(false, "Paging", code)).Single();
            await Releases.ReleaseAsync(first.VersionId);
            if (i == 22) await Imports.ImportWallAsync("Paging", code, 1, source + " ");
        }
        await db.ProcessTasks.Where(t => t.ProcessCode == ProcessCode.Splice)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, ProcessTaskStatus.Ready));
        var start = await reader.PageAsync(false, "Paging", "", 1, 10);
        var middle = await reader.PageAsync(false, "Paging", "", 2, 10);
        var end = await reader.PageAsync(false, "Paging", "", 99, 10);
        Assert.Equal((23, 1, 3), (start.Total, start.Page, start.Pages));
        Assert.Equal(23, start.Rows.Concat(middle.Rows).Concat(end.Rows).Select(r => r.VersionId).Distinct().Count());
        Assert.Equal(3, end.Page);
        Assert.Equal(3, end.Rows.Count);
        Assert.Equal(2, end.Rows.Last().Revision);
        var job = (await reader.PageAsync(true, "Paging", "", 3, 10)).Rows.Last();
        Assert.Equal("W22", job.WallCode);
        Assert.Equal("North wall 22", job.WallName);
        Assert.Equal("North wall 22", end.Rows.Last().WallName);
        Assert.Equal(1, job.Revision);
        Assert.Equal(ProcessTaskStatus.Ready, job.Stage);
        Assert.Null(end.Rows.Last().Stage);
        Assert.Equal(1, (await reader.PageAsync(false, "Paging", "W22", 8, 50)).Total);
        var empty = await reader.PageAsync(false, "Unknown", "", 1, 20);
        Assert.Equal((0, 0, 0), (empty.Total, empty.Page, empty.Pages));
        Assert.Empty(empty.Rows);
    }

    private async Task<long> ImportAsync(string json)
    {
        var result = await Imports.ImportWallAsync("P", "W", 1, json);
        Assert.Empty(result.Errors);
        await using var db = _factory.CreateDbContext();
        return (await db.Walls.SingleAsync()).CurrentVersionId!.Value;
    }

    [Theory]
    [InlineData("length")]
    [InlineData("height")]
    [InlineData("thickness")]
    public async Task EditPendingMultiSliceWallInPlace(string dimension)
    {
        var raw = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "TB006", "0", "Walls", "D887AB57-4666-B629-A081-688527919886_1.mjson"));
        var versionId = await ImportAsync(raw);
        var service = new PendingWallEditService(_factory, _guard, _actor);
        var original = await service.OpenAsync(versionId);
        await using var db = _factory.CreateDbContext();
        var item = await db.OrderItems.AsNoTracking().SingleAsync();
        await db.WallVersions.ExecuteUpdateAsync(u => u.SetProperty(v => v.MomJson, "old model"));
        await service.SaveAsync(original, original.Json, "Renamed", 2);
        var renamed = await service.OpenAsync(versionId);
        Assert.Equal(("Renamed", 2), (renamed.WallName, renamed.Floor));
        Assert.Equal(4, await db.WallSlices.CountAsync());
        Assert.True(JToken.DeepEquals(JObject.Parse(raw)["aacSlices"], JObject.Parse(renamed.Json)["aacSlices"]));
        Assert.Null((await db.WallVersions.AsNoTracking().SingleAsync()).MomJson);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveAsync(original, original.Json, "Stale", 1));
        _actor.Deny = Permission.EditWall;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.SaveAsync(renamed, renamed.Json, "No permission", 1));
        _actor.Deny = null;
        var design = JObject.Parse(renamed.Json);
        if (dimension == "thickness") design["coreThickness"] = 300;
        else
        {
            var axis = dimension == "length" ? "x" : "y";
            foreach (var point in design["aacWallElevation"]!["contour"]!.Where(p => p.Value<double>(axis) > 0))
                point[axis] = point.Value<double>(axis) + 100;
            if (dimension == "height") design["coreHeight"] = design.Value<double>("coreHeight") + 100;
        }
        await service.SaveAsync(renamed, design.ToString(), renamed.WallName, renamed.Floor);
        var resized = await service.OpenAsync(versionId);
        await service.SaveAsync(resized, resized.Json, "New name", 3);
        var v = await db.WallVersions.AsNoTracking().SingleAsync();
        Assert.Equal((versionId, 1, WallVersionStatus.Pending, 0, true), (v.Id, v.VersionNo, v.Status, v.SliceCount, v.NeedsSliceGeneration));
        Assert.Empty(await db.WallSlices.ToListAsync());
        Assert.Empty((JArray)JObject.Parse(v.BimJson)["aacSlices"]!);
        Assert.Equal(MjsonImportService.ContentHash(v.BimJson), v.ContentHash);
        Assert.Equal(item.Id, (await db.OrderItems.SingleAsync()).Id);
        Assert.Equal(item.ProductionOrderId, (await db.Orders.SingleAsync()).Id);
        var orders = new ProductionOrderService(_factory, _guard, _actor);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Releases.ReleaseAsync(versionId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.ReleaseItemAsync(item.Id, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => orders.ReleaseAsync(item.ProductionOrderId, default));
        Assert.Empty(await db.ProcessTasks.ToListAsync());
    }

    [Fact]
    public async Task ReleasedOrSupersededEditorCannotSaveAndIrregularOutlineCannotOpen()
    {
        var raw = await File.ReadAllTextAsync(Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "TB006", "0", "Walls"))[0]);
        long id = await ImportAsync(raw);
        var service = new PendingWallEditService(_factory, _guard, _actor);
        var original = await service.OpenAsync(id);
        await Releases.ReleaseAsync(id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveAsync(original, raw, "Stale", 1));
        await Releases.WithdrawAsync(id);
        var irregular = JObject.Parse(raw);
        irregular["aacWallElevation"]!["contour"]![1]!["x"] = 100;
        long next = await ImportAsync(irregular.ToString());
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.OpenAsync(next));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveAsync(original, raw, "Stale", 1));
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
    [InlineData(null, "Dcw_Dev")]
    [InlineData("Test", "Dcw_Test")]
    [InlineData("Production", "Dcw_Pro")]
    public void EnvironmentRequiresItsOwnDatabase(string? name, string database)
    {
        var environment = Station.StationEnvironment.Resolve(name);
        var connection = environment.Validate($"Server=station-db;Database={database}");
        Assert.Equal(database, new MySqlConnectionStringBuilder(connection).Database);
        Assert.Throws<InvalidOperationException>(() => environment.Validate("Database=AACWallProduction"));
    }

    [Theory]
    [InlineData("Dcw_Pro")]
    [InlineData("Dcw_Test")]
    public void DevelopmentRejectsOtherEnvironments(string database) =>
        Assert.Throws<InvalidOperationException>(() => Station.StationEnvironment.Resolve(null).Validate($"Database={database}"));

    [Fact]
    public async Task DeploymentScriptsMatchMappedTablesColumnsAndRoute()
    {
        using var stream = typeof(Station.StationOptions).Assembly.GetManifestResourceStream("Unified.003_production.sql")!;
        using var reader = new StreamReader(stream);
        var schema = (await reader.ReadToEndAsync()).Replace(((char)96).ToString(), "");
        await using var db = _factory.CreateDbContext();
        using var delta=new StreamReader(typeof(Station.StationOptions).Assembly.GetManifestResourceStream("TaskRevisions.sql")!);
        using var mom = new StreamReader(typeof(Station.StationOptions).Assembly.GetManifestResourceStream("WallMomModels.sql")!);
        using var edit = new StreamReader(typeof(Station.StationOptions).Assembly.GetManifestResourceStream("PendingWallEdit.sql")!);
        var changes=await delta.ReadToEndAsync() + "\n" + await mom.ReadToEndAsync() + "\n" + await edit.ReadToEndAsync();
        foreach (var table in db.Model.GetRelationalModel().Tables)
        {
            var match = Regex.Match(schema, @"CREATE TABLE IF NOT EXISTS " + table.Name + @" \((.*?)\) ENGINE=InnoDB;", RegexOptions.Singleline);
            var body=match.Success ? match.Groups[1].Value : Regex.Match(changes,@"CREATE TABLE "+table.Name+@" \((.*?)\);",RegexOptions.Singleline).Groups[1].Value;
            Assert.NotEmpty(body);
            foreach (var column in table.Columns)
                Assert.True(Regex.IsMatch(body,@"(?:^|\s|,)"+column.Name+@"\s+",RegexOptions.Multiline) ||
                    changes.Contains("ALTER TABLE "+table.Name+" ADD "+column.Name+" "), table.Name+"."+column.Name);
        }
        var steps = await db.ProcessSteps.ToListAsync();
        Assert.Equal(8, steps.Count);
        foreach (var step in steps)
            Assert.Contains($"({(int)step.Code}, '{step.Name}', {(int)step.Line}, {step.Sequence}, {(int)step.Unit})", schema);
        Assert.Contains($"INSERT INTO schema_info (id, version) VALUES (1, {ProductionDbContext.SchemaVersion})", schema);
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

            ["ConnectionStrings:Default"] = "Server=station-db;User ID=cnc;Database=Dcw_Dev"
        }).Build();
        return new ServiceCollection().AddLogging().AddXBraceProduction(configuration, ProcessCode.Cnc).BuildServiceProvider();
    }

    [Fact]
    public async Task MesReplayReturnsOriginalOrderAndReleasedRevisionIsProtected()
    {
        var version = await ImportAsync("{}");
        await using var db = _factory.CreateDbContext();
        // Simulate MES referencing a design already registered before the order arrived.
        var oldItem = await db.OrderItems.SingleAsync();
        db.OrderItems.Remove(oldItem);
        await db.SaveChangesAsync();
        var service = new ProductionOrderService(_factory, _guard, _actor);
        var input = new ProductionManager.Contracts.ProductionOrderDto((await db.Projects.SingleAsync()).Id, 1,
            ProductionOrderSource.Mes, [new(version,1,"line-01","W")], SourceSystem:"MES",
            ExternalOrderId:"work/A", ExternalRevision:"1");
        var orderId = await service.CreateAsync(input, default);
        Assert.Equal(orderId, await service.CreateAsync(input, default));
        var originalItem = await db.OrderItems.AsNoTracking().SingleAsync(i => i.ProductionOrderId==orderId);
        Assert.Equal(orderId, await service.CreateAsync(input with { ExternalRevision="2" }, default));
        Assert.Equal(originalItem.Id,(await db.OrderItems.AsNoTracking().SingleAsync(i => i.ProductionOrderId==orderId)).Id);
        await service.ReleaseAsync(orderId, default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync(input with { ExternalRevision="3" }, default));
        Assert.Equal(4, await db.ProcessTasks.CountAsync());
    }

    [Fact]
    public async Task MultiProjectFolderKeepsValidItemsAndReportsFailuresWithoutCreatingEmptyOrders()
    {
        var root = Directory.CreateTempSubdirectory("dcw-import-");
        try
        {
            foreach (var project in new[] { "A", "B" })
            {
                var walls = root.CreateSubdirectory(Path.Combine(project, "0", "Walls"));
                await File.WriteAllTextAsync(Path.Combine(walls.FullName, "W1.mjson"), "{}");
                await File.WriteAllTextAsync(Path.Combine(walls.FullName, "skip.mjson"), "{\"tracks\":[]}");
            }
            var invalid = Path.Combine(root.FullName, "B", "0", "Walls", "invalid.mjson");
            await File.WriteAllTextAsync(invalid, "{");
            var result = await Imports.ImportFolderAsync(root.FullName);
            Assert.Equal(2,result.Projects!.Count);
            Assert.Equal(2,result.Batch.NewWalls);
            Assert.Equal(2,result.SkippedFiles.Count);
            Assert.Single(result.Errors);
            Assert.Equal(2,result.Projects.Select(r => r.OrderNo).Distinct().Count());
            var repeat = await Imports.ImportFolderAsync(root.FullName);
            Assert.All(repeat.Projects!, r => Assert.Null(r.OrderNo));
            await using var db = _factory.CreateDbContext();
            Assert.Equal(2,await db.Orders.CountAsync());
            Assert.Equal(2,await db.OrderItems.CountAsync());
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task DuplicateImportsDoNotCreateEmptyOrders()
    {
        var first = await Imports.ImportWallAsync("P","W",1,"{}");
        var again = await Imports.ImportWallAsync("P","W",1,"{}");
        Assert.Matches("^MO[0-9]{14}$", first.OrderNo!);
        Assert.Null(again.OrderNo);
        await using var db = _factory.CreateDbContext();
        Assert.Single(await db.Orders.ToListAsync());
        Assert.Single(await db.OrderItems.ToListAsync());
    }

    [Fact]
    public async Task ShopFloorRevisionKeepsDesignAndDispatchHistoryAndPassesToNextStations()
    {
        var doc=Newtonsoft.Json.Linq.JObject.Parse(await File.ReadAllTextAsync(Directory.GetFiles(Path.Combine(AppContext.BaseDirectory,"TB006","0","Walls"))[0]));
        doc.Remove("aacSlices");
        var original=doc.ToString();
        await Imports.ImportWallAsync("P","W",1,original);
        await using var db=_factory.CreateDbContext();
        var version=await db.WallVersions.SingleAsync();
        await Releases.ReleaseAsync(version.Id);
        _actor.Process=ProcessCode.Splice;_actor.StationId=2;
        var service=new TaskRevisionService(_factory,_actor);
        var task=(await Tasks.ReadyAsync()).Single(); Assert.True(await Tasks.ClaimAsync(task.Id));
        var first=await service.OpenAsync(task.Id);
        _actor.StationId=7;await Assert.ThrowsAsync<InvalidOperationException>(()=>service.OpenAsync(task.Id));_actor.StationId=2;
        long dispatch=await service.BeginDispatchAsync(task.Id,version.Id,null,Guid.NewGuid().ToString(),null);
        doc["correctionNote"]="splice adjustment";var changed=doc.ToString();
        await Assert.ThrowsAsync<InvalidOperationException>(()=>service.ApplyAsync(first,changed,"inspection"));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>service.VerifyStoppedAsync(task.Id,dispatch,"仍在发送"));
        await service.FinishDispatchAsync(dispatch,false);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>Tasks.CompleteAsync(task.Id));
        await service.VerifyStoppedAsync(task.Id,dispatch,"现场确认停机，第一项已完成");
        var resized=(Newtonsoft.Json.Linq.JObject)doc.DeepClone();
        resized["coreThickness"] = (double)doc["coreThickness"]! + 5;
        await Assert.ThrowsAsync<InvalidOperationException>(()=>service.ApplyAsync(first,resized.ToString(),"现场尺寸不符"));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>Tasks.CompleteAsync(task.Id));
        await service.VerifyStoppedAsync(task.Id,dispatch,"实物复测与设计一致");
        long r=await service.ApplyAsync(first,changed,"inspection");
        await Assert.ThrowsAsync<InvalidOperationException>(()=>Tasks.CompleteAsync(task.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>service.ApplyAsync(first,changed,"stale editor"));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>service.BeginDispatchAsync(task.Id,version.Id,null,Guid.NewGuid().ToString(),2));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>service.BeginDispatchAsync(task.Id,version.Id,r,Guid.NewGuid().ToString(),null));
        long second=await service.BeginDispatchAsync(task.Id,version.Id,r,Guid.NewGuid().ToString(),2);
        await service.FinishDispatchAsync(second,true);
        await Tasks.CompleteAsync(task.Id);
        _actor.Process=ProcessCode.Flip;_actor.StationId=4;
        var flip=(await Tasks.ReadyAsync()).Single();Assert.True(await Tasks.ClaimAsync(flip.Id));await Tasks.CompleteAsync(flip.Id);
        _actor.Process=ProcessCode.Cnc;_actor.StationId=1;
        var cnc=(await Tasks.ReadyAsync()).Single();Assert.True(await Tasks.ClaimAsync(cnc.Id));
        Assert.Equal(changed,(await service.OpenAsync(cnc.Id)).Json);
        var reader=new BimWallReader(_factory,_actor);
        var latest=(await reader.PageAsync(false,"P","W",1,20)).Rows.Single();
        var bound=(await reader.PageAsync(true,"P","W",1,20)).Rows.Single();
        Assert.Equal(original, await reader.ReadAsync(latest)); Assert.Equal(changed,await reader.ReadAsync(bound));
        Assert.Equal(new long?[]{null,r},await db.Dispatches.OrderBy(d=>d.Id).Select(d=>d.RevisionId).ToArrayAsync());
        Assert.Equal(version.Id,(await db.OrderItems.SingleAsync()).WallVersionId);
        Assert.Single(await db.Orders.ToListAsync());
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
        public long? StationId { get; set; }
        public long LineId { get; set; } = 1;
        public long? OperatorId => 7;
        public Permission? Deny { get; set; }
        public Task<string> RequireAsync(Permission permission) => permission == Deny
            ? throw new UnauthorizedAccessException() : Task.FromResult("test");
    }
}
