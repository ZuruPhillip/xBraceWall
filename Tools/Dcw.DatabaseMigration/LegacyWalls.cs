using Microsoft.EntityFrameworkCore;
using MySqlConnector;
using Newtonsoft.Json.Linq;
using ProductionManager;
using ProductionManager.Entities;
using ProductionManager.Services;

internal static class LegacyWalls
{
    private sealed record Wall(long Id, long ProjectId, string Code, string Json, int Floor, int Source,
        bool Audited, int Status, string Operator, DateTime Imported);

    public static async Task CreateMissingAsync(MySqlConnection connection, MySqlTransaction transaction)
    {
        var options = new DbContextOptionsBuilder<ProductionDbContext>().UseMySql(connection,
            new MySqlServerVersion(new Version(8,0,32))).Options;
        await using var db = new ProductionDbContext(options);
        await db.Database.UseTransactionAsync(transaction);
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "SELECT production_line_id FROM station WHERE station_code='CNC_01'";
        var line = Convert.ToInt64(await cmd.ExecuteScalarAsync());
        cmd.CommandText = """
            SELECT c.Id,p.Id,c.WallId,c.BimJsonData,c.Floor,c.SourceType,c.AuditStatus,c.Status,
                COALESCE(c.UpdatedBy,old.ImportedBy,'migration'),c.ImportTime
            FROM DcwCncStation.wall c JOIN project p ON p.Code=c.ProjectName
            JOIN DcwCncStation.project old ON old.Id=c.ProjectId
            LEFT JOIN wall w ON w.project_id=p.Id AND w.wall_code=c.WallId WHERE w.Id IS NULL ORDER BY c.Id
            """;
        var rows = new List<Wall>();
        await using (var reader = await cmd.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                rows.Add(new(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2), reader.GetString(3),
                    reader.GetInt32(4), reader.GetInt32(5), reader.GetInt32(6)==1, reader.GetInt32(7),
                    reader.GetString(8), reader.GetDateTime(9)));
        foreach (var group in rows.GroupBy(r => r.ProjectId))
        {
            var first = group.First();
            var batch = new ImportBatch { ProjectId=group.Key, CreatedAt=first.Imported, ImportedBy=first.Operator,
                StationName=CncStationIdentity.Name, SourcePath="DcwCncStation", HostName="migration" };
            db.ImportBatches.Add(batch);
            await db.SaveChangesAsync();
            foreach (var wall in group)
            {
                var id = await MjsonImportService.StoreWallAsync(db, batch, wall.Code, wall.Floor, wall.Source, true,
                    wall.Json, JObject.Parse(wall.Json.TrimStart('\uFEFF')), line);
                var version = (await db.Walls.SingleAsync(w => w.Id == id)).CurrentVersionId!.Value;
                ProcessTaskStatus? status = !wall.Audited ? null : wall.Status switch
                {
                    0 or 1 => ProcessTaskStatus.Ready,
                    >= 6 and <= 8 => ProcessTaskStatus.Completed,
                    >= 2 and <= 5 => ProcessTaskStatus.InProgress,
                    _ => throw new InvalidOperationException($"未知历史加工状态，CNC 墙体 {wall.Id}")
                };
                await WallReleaseService.InitializeLegacyAsync(db, version, status, wall.Operator, CncStationIdentity.Name);
                await db.SaveChangesAsync();
            }
        }
    }
}
