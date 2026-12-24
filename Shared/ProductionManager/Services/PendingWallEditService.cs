using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json.Linq;
using ProductionManager.Entities;
using Station.Localization;
using Station.Security;

namespace ProductionManager.Services;

public sealed record PendingWallDocument(long VersionId, string ContentHash, string Project, string WallCode,
    string WallName, int Floor, string Schema, string Json)
{
    public void WriteBasicInfo(JObject data, string wallName, int floor)
    {
        if (wallName != WallName)
        {
            // houseNumber is independent project data, even when used as a default display name.
            bool hasName = data["name"]?.Type == JTokenType.String;
            if (hasName) data["name"] = wallName;
            if (!hasName || data.ContainsKey("wallName")) data["wallName"] = wallName;
        }
        if (floor != Floor && data.ContainsKey("floor")) data["floor"] = floor;
    }
}

public sealed class PendingWallEditService(IDbContextFactory<ProductionDbContext> factory,
    ProductionSchemaGuard guard, IProductionActor actor)
{
    private static InvalidOperationException Error(string key) => new(LocalizationService.Instance[key]);

    private static async Task<WallVersion> FindPendingAsync(ProductionDbContext db, long id) =>
        await db.WallVersions.Include(v => v.Wall).ThenInclude(w => w.Project)
            .SingleOrDefaultAsync(v => v.Id == id && v.Wall.CurrentVersionId == id && v.Status == WallVersionStatus.Pending)
        ?? throw Error("Manual_PendingOnly");

    public async Task<PendingWallDocument> OpenAsync(long versionId)
    {
        guard.EnsureAvailable();
        await actor.RequireAsync(Permission.EditWall);
        await using var db = await factory.CreateDbContextAsync();
        var v = await FindPendingAsync(db, versionId);
        var json = v.BimJson.TrimStart('\uFEFF');
        RectangleSize(JObject.Parse(json));
        return new(v.Id, v.ContentHash, v.Wall.Project.Code, v.Wall.WallCode, v.Wall.WallName,
            v.Wall.Floor, v.SchemaVersion, json);
    }

    public async Task SaveAsync(PendingWallDocument original, string json, string wallName, int floor)
    {
        guard.EnsureAvailable();
        wallName = wallName.Trim();
        if (wallName.Length > 256 || floor < 1) throw Error("Manual_CreateInvalid");
        await ProductionTransaction.RunAsync(factory, async db =>
        {
            var user = await actor.RequireAsync(Permission.EditWall);
            var version = await FindPendingAsync(db, original.VersionId);
            var wall = version.Wall;
            if (version.ContentHash != original.ContentHash || wall.WallName != original.WallName || wall.Floor != original.Floor)
                throw Error("Manual_EditConflict");

            var before = JObject.Parse(version.BimJson.TrimStart('\uFEFF'));
            var after = JObject.Parse(json);
            foreach (var key in new[] { "id", "project", "projectNumber", "schema" })
                if (!JToken.DeepEquals(before[key], after[key])) throw Error("Manual_EditIdentity");
            var resized = RectangleSize(before) != RectangleSize(after)
                || before.Value<double>("coreHeight") != after.Value<double>("coreHeight");
            if (resized)
            {
                after["aacSlices"] = new JArray();
                await db.WallSlices.Where(s => s.WallVersionId == version.Id).ExecuteDeleteAsync();
                version.SliceCount = 0;
                version.NeedsSliceGeneration = true;
            }
            else if (!JToken.DeepEquals(before["aacSlices"], after["aacSlices"])) throw Error("Manual_EditIdentity");

            original.WriteBasicInfo(after, wallName, floor);
            bool bimChanged = !JToken.DeepEquals(before, after);
            if (!bimChanged && wall.Floor == floor && wall.WallName == wallName) return false;

            if (bimChanged)
            {
                var edited = after.ToString();
                var hash = MjsonImportService.ContentHash(edited);
                if (await db.WallVersions.AnyAsync(v => v.WallId == wall.Id && v.Id != version.Id && v.ContentHash == hash))
                    throw Error("Manual_DuplicateVersion");
                version.BimJson = edited;
                version.ContentHash = hash;
                version.MomJson = null;
                version.CoreHeight = after.Value<double>("coreHeight");
                version.CoreThickness = after.Value<double>("coreThickness");
                wall.WallType = (string?)after["wallType"];
            }
            wall.WallName = wallName;
            wall.Floor = floor;
            wall.UpdatedAt = DateTime.UtcNow;
            if (db.Database.IsMySql())
            {
                if (bimChanged)
                {
                    await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE cnc_wall SET bim_json_data={version.BimJson},mom_json_data=NULL,pipeline_stage=0,status=0,design_edit_number=design_edit_number+1 WHERE central_version_id={version.Id}");
                    await db.Database.ExecuteSqlInterpolatedAsync($"DELETE i FROM cnc_plc_instruction i JOIN cnc_wall c ON c.id=i.wall_id WHERE c.central_version_id={version.Id}");
                }
                await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE cnc_wall SET wall_name={wallName},floor={floor},updated_by={user},updated_at=UTC_TIMESTAMP() WHERE central_version_id={version.Id}");
            }
            return true;
        });
    }

    private static (double Length, double Height, double Thickness) RectangleSize(JObject wall)
    {
        if (wall["aacWallElevation"]?["contour"] is not JArray contour) throw Error("Manual_RectangleOnly");
        var points = new List<(double X, double Y)>();
        foreach (var p in contour)
        {
            if (p is not JObject point || point.Value<double?>("x") is not double x || point.Value<double?>("y") is not double y
                || !double.IsFinite(x) || !double.IsFinite(y)) throw Error("Manual_RectangleOnly");
            if (points.Count == 0 || points[^1] != (x, y)) points.Add((x, y));
        }
        if (points.Count > 1 && points[^1] == points[0]) points.RemoveAt(points.Count - 1);
        // Accept intermediate vertices on straight edges, in either winding order.
        var corners = points.Where((p, i) =>
        {
            var prev = points[(i + points.Count - 1) % points.Count];
            var next = points[(i + 1) % points.Count];
            return !(prev.X == p.X && p.X == next.X && (p.Y - prev.Y) * (next.Y - p.Y) > 0
                || prev.Y == p.Y && p.Y == next.Y && (p.X - prev.X) * (next.X - p.X) > 0);
        }).ToArray();
        if (corners.Length != 4 || corners.Distinct().Count() != 4) throw Error("Manual_RectangleOnly");
        for (int i = 0; i < corners.Length; i++)
        {
            var next = corners[(i + 1) % corners.Length];
            if (corners[i].X != next.X && corners[i].Y != next.Y) throw Error("Manual_RectangleOnly");
        }
        var thickness = wall.Value<double>("coreThickness");
        if (!double.IsFinite(thickness) || thickness < 100 || !double.IsFinite(wall.Value<double>("coreHeight"))) throw Error("Manual_CreateInvalid");
        return (corners.Max(p => p.X) - corners.Min(p => p.X), corners.Max(p => p.Y) - corners.Min(p => p.Y), thickness);
    }
}
