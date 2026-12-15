using System.Security.Cryptography;
using System.Text;
using BimWallData.VersionMappers;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using XBrace.Production.Entities;
using XBrace.Station.Security;

namespace XBrace.Production.Services;

public record ImportResult(ImportBatch Batch, List<long> WallIds, List<string> Errors);
public interface IMjsonImportService
{
    Task<ImportResult> ImportFolderAsync(string folder);
    Task<ImportResult> ImportFileAsync(string path);
    Task<ImportResult> ImportLegacyAsync(string project, string code, int floor, string json, int sourceType);
    Task<ImportResult> ImportWallAsync(string project, string code, int floor, string json, int sourceType = 0);
}

public sealed class MjsonImportService(IDbContextFactory<ProductionDbContext> factory, ProductionSchemaGuard guard,
    IProductionActor actor) : IMjsonImportService
{
    private record Input(string Code, int Floor, string Path, string? Text = null, int SourceType = 0, bool Legacy = false);
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public Task<ImportResult> ImportFolderAsync(string folder)
    {
        var root = new DirectoryInfo(folder);
        var inputs = new List<Input>();
        foreach (var dir in root.EnumerateDirectories().OrderBy(d => d.Name))
        {
            if (!int.TryParse(dir.Name, out var floor) || floor < 0) continue;
            var walls = Path.Combine(dir.FullName, "Walls");
            if (!Directory.Exists(walls)) continue;
            inputs.AddRange(Directory.EnumerateFiles(walls, "*.mjson").Order()
                .Select(file => new Input(Path.GetFileNameWithoutExtension(file), checked(floor + 1), file)));
        }
        return ImportAsync(root.Name, root.FullName, inputs);
    }

    public Task<ImportResult> ImportFileAsync(string path)
    {
        var file = new FileInfo(path);
        var dir = file.Directory!;
        var floor = 1;
        var project = dir.Name;
        if (dir.Name.Equals("Walls", StringComparison.OrdinalIgnoreCase) && dir.Parent?.Parent is {} root
            && int.TryParse(dir.Parent.Name, out var index))
        {
            project = root.Name;
            floor = checked(index + 1);
        }
        return ImportAsync(project, file.FullName, [new(Path.GetFileNameWithoutExtension(path), floor, path)]);
    }

    public Task<ImportResult> ImportWallAsync(string project, string code, int floor, string json, int sourceType = 0) =>
        ImportAsync(project, "", [new(code, floor, "", json, sourceType)]);

    public Task<ImportResult> ImportLegacyAsync(string project, string code, int floor, string json, int sourceType) =>
        ImportAsync(project, "", [new(code, floor, "", json, sourceType, Legacy: true)]);

    private async Task<ImportResult> ImportAsync(string project, string path, List<Input> inputs)
    {
        guard.EnsureAvailable();
        var user = await actor.RequireAsync(Permission.EditWall);
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        var batch = await ProductionTransaction.RunAsync(factory, async db =>
        {
            var owner = await db.Projects.SingleOrDefaultAsync(p => p.Code == project);
            if (owner == null)
            {
                owner = new ProductionProject { Code = project, CreatedAt = DateTime.UtcNow };
                db.Projects.Add(owner);
                await db.SaveChangesAsync();
            }
            var entry = new ImportBatch { ProjectId = owner.Id, SourcePath = path, ImportedBy = user,
                HostName = Environment.MachineName, StationName = actor.StationName, CreatedAt = DateTime.UtcNow };
            db.ImportBatches.Add(entry);
            await db.SaveChangesAsync();
            return entry;
        });
        var result = new ImportResult(batch, [], []);
        foreach (var input in inputs)
        {
            try
            {
                var json = input.Text ?? Utf8.GetString(await File.ReadAllBytesAsync(input.Path));
                await actor.RequireAsync(Permission.EditWall);
                var data = JObject.Parse(json.TrimStart('\uFEFF'));
                var id = await ProductionTransaction.RunAsync(factory, async db =>
                {
                    var stats = await db.ImportBatches.SingleAsync(b => b.Id == batch.Id);
                    if (data.ContainsKey("tracks") || data.ContainsKey("nogs"))
                    {
                        stats.Skipped++;
                        return (long?)null;
                    }
                    return await StoreAsync(db, stats, input, json, data);
                });
                if (id.HasValue) result.WallIds.Add(id.Value);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
            {
                result.Errors.Add($"{input.Code}: {ex.GetBaseException().Message}");
                await using var db = await factory.CreateDbContextAsync();
                await db.ImportBatches.Where(b => b.Id == batch.Id)
                    .ExecuteUpdateAsync(u => u.SetProperty(b => b.Failed, b => b.Failed + 1));
            }
        }
        await using var read = await factory.CreateDbContextAsync();
        return result with { Batch = await read.ImportBatches.SingleAsync(b => b.Id == batch.Id) };
    }

    private static async Task<long> StoreAsync(ProductionDbContext db, ImportBatch batch, Input input, string json, JObject data)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(input.Code);
        var hash = Convert.ToHexString(SHA256.HashData(Utf8.GetBytes(json))).ToLowerInvariant();
        var wall = await db.Walls.SingleOrDefaultAsync(w => w.ProjectId == batch.ProjectId && w.WallCode == input.Code);
        if (wall == null)
        {
            wall = new ProductionWall { ProjectId = batch.ProjectId, WallCode = input.Code, CreatedAt = DateTime.UtcNow };
            db.Walls.Add(wall);
            await db.SaveChangesAsync();
            batch.NewWalls++;
        }
        else if (input.Legacy && !await db.WallVersions.AnyAsync(v => v.Id == wall.CurrentVersionId &&
            v.VersionNo == 1 && v.ContentHash == hash && (wall.IsLegacy || v.Status == WallVersionStatus.Pending)))
            throw new InvalidOperationException("历史墙体与中央库已有记录冲突。");
        else if (await db.WallVersions.AnyAsync(v => v.WallId == wall.Id && v.ContentHash == hash))
        {
            batch.Unchanged++;
            return wall.Id;
        }
        else batch.NewVersions++;

        wall.WallName = (string?)data["name"] ?? (string?)data["wallName"] ?? (string?)data["houseNumber"] ?? input.Code;
        wall.Floor = input.Floor;
        wall.WallType = (string?)data["wallType"];
        wall.SourceType = input.SourceType;
        wall.UpdatedAt = DateTime.UtcNow;
        var last = await db.WallVersions.Where(v => v.WallId == wall.Id).MaxAsync(v => (int?)v.VersionNo) ?? 0;
        var version = new WallVersion { WallId = wall.Id, VersionNo = last + 1, ContentHash = hash, BimJson = json,
            SchemaVersion = BimDataVersionResolver.ResolveVersion(json.TrimStart('\uFEFF')), Pn = (string?)data["pn"],
            CoreThickness = data.Value<double>("coreThickness"), CoreHeight = data.Value<double>("coreHeight"),
            AacDensity = data.Value<double>("aacDensity"), CreatedBy = batch.ImportedBy, CreatedAt = DateTime.UtcNow,
            ImportBatchId = batch.Id };
        foreach (var item in (JArray?)data["aacSlices"] ?? new JArray())
        {
            var points = (JArray?)item["contour"] ?? throw new InvalidDataException("缺少砖块轮廓");
            if (points.Count == 0) throw new InvalidDataException("砖块轮廓为空");
            var xs = points.Select(p => (double)p["x"]!).ToArray();
            var ys = points.Select(p => (double)p["y"]!).ToArray();
            var slice = new WallSlice { SliceCode = (string?)item["id"] ?? throw new InvalidDataException("缺少砖块编码"),
                SliceColumn = item.Value<int>("sliceColumn"), Pn = (string?)item["pn"], GluePn = (string?)item["gluePn"],
                Width = xs.Max() - xs.Min(), Height = ys.Max() - ys.Min(), Thickness = version.CoreThickness,
                Density = version.AacDensity, SliceJson = item.ToString(Formatting.None) };
            slice.SpecKey = FormattableString.Invariant($"{slice.Pn}|{slice.Width:G15}|{slice.Height:G15}|{slice.Thickness:G15}|{slice.Density:G15}");
            version.Slices.Add(slice);
        }
        version.SliceCount = version.Slices.Count;
        db.WallVersions.Add(version);
        await db.SaveChangesAsync();
        wall.CurrentVersionId = version.Id;
        return wall.Id;
    }
}
