using Microsoft.EntityFrameworkCore;

namespace ProductionManager.Services;

internal static class CncWallProjection
{
    internal static async Task ApplyAsync(ProductionDbContext db, long wallId)
    {
        if (!db.Database.IsMySql()) return;
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE i FROM cnc_plc_instruction i JOIN cnc_wall c ON c.Id=i.WallId
            JOIN wall w ON w.Id=c.CentralWallId
            WHERE w.Id={wallId} AND c.CentralVersionId<>COALESCE(w.ReleasedVersionId,w.CurrentVersionId)
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO cnc_wall(ProjectId,WallId,ProjectName,Floor,WallName,BimJsonData,PipelineStage,Priority,Status,
                AuditStatus,CentralWallId,CentralVersionId,production_order_item_id,SourceType,SchemaVersion,UpdatedBy)
            SELECT w.ProjectId,w.WallCode,p.Code,w.Floor,w.WallName,v.BimJson,0,w.Priority,0,
                w.ReleasedVersionId IS NOT NULL,w.Id,v.Id,i.id,w.SourceType,v.SchemaVersion,COALESCE(v.AuditedBy,v.CreatedBy)
            FROM wall w JOIN project p ON p.Id=w.ProjectId JOIN wall_version v ON v.Id=COALESCE(w.ReleasedVersionId,w.CurrentVersionId)
            JOIN production_order_item i ON i.wall_version_id=v.Id WHERE w.Id={wallId}
            ON DUPLICATE KEY UPDATE
                cnc_wall.IsDeleted=IF(cnc_wall.CentralVersionId=v.Id,cnc_wall.IsDeleted,0),
                cnc_wall.MomJsonData=IF(cnc_wall.CentralVersionId=v.Id,cnc_wall.MomJsonData,NULL),
                cnc_wall.PipelineStage=IF(cnc_wall.CentralVersionId=v.Id,cnc_wall.PipelineStage,0),
                cnc_wall.Status=IF(cnc_wall.CentralVersionId=v.Id,cnc_wall.Status,0),
                cnc_wall.BimJsonData=v.BimJson,cnc_wall.SchemaVersion=v.SchemaVersion,cnc_wall.Floor=w.Floor,
                cnc_wall.WallName=w.WallName,cnc_wall.AuditStatus=(w.ReleasedVersionId IS NOT NULL),
                cnc_wall.CentralVersionId=v.Id,cnc_wall.production_order_item_id=i.id,cnc_wall.UpdatedAt=UTC_TIMESTAMP()
            """);
    }
}
