using Microsoft.EntityFrameworkCore;

namespace ProductionManager.Services;

internal static class CncWallProjection
{
    internal static async Task ApplyAsync(ProductionDbContext db, long wallId)
    {
        if (!db.Database.IsMySql()) return;
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE i FROM cnc_plc_instruction i JOIN cnc_wall c ON c.id=i.wall_id
            JOIN wall w ON w.id=c.central_wall_id
            WHERE w.id={wallId} AND c.central_version_id<>COALESCE(w.released_version_id,w.current_version_id)
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO cnc_wall(project_id,wall_id,project_name,floor,wall_name,bim_json_data,pipeline_stage,priority,status,
                audit_status,central_wall_id,central_version_id,production_order_item_id,source_type,schema_version,updated_by)
            SELECT w.project_id,w.wall_code,p.code,w.floor,w.wall_name,v.bim_json,0,w.priority,0,
                w.released_version_id IS NOT NULL,w.id,v.id,i.id,w.source_type,v.schema_version,COALESCE(v.audited_by,v.created_by)
            FROM wall w JOIN project p ON p.id=w.project_id JOIN wall_version v ON v.id=COALESCE(w.released_version_id,w.current_version_id)
            JOIN production_order_item i ON i.wall_version_id=v.id WHERE w.id={wallId}
            ON DUPLICATE KEY UPDATE
                cnc_wall.is_deleted=IF(cnc_wall.central_version_id=v.id,cnc_wall.is_deleted,0),
                cnc_wall.mom_json_data=IF(cnc_wall.central_version_id=v.id,cnc_wall.mom_json_data,NULL),
                cnc_wall.pipeline_stage=IF(cnc_wall.central_version_id=v.id,cnc_wall.pipeline_stage,0),
                cnc_wall.status=IF(cnc_wall.central_version_id=v.id,cnc_wall.status,0),
                cnc_wall.bim_json_data=IF(cnc_wall.central_version_id=v.id AND cnc_wall.effective_revision_id IS NOT NULL,cnc_wall.bim_json_data,v.bim_json),cnc_wall.effective_revision_id=IF(cnc_wall.central_version_id=v.id,cnc_wall.effective_revision_id,NULL),cnc_wall.schema_version=v.schema_version,cnc_wall.floor=w.floor,
                cnc_wall.wall_name=w.wall_name,cnc_wall.audit_status=(w.released_version_id IS NOT NULL),
                cnc_wall.central_version_id=v.id,cnc_wall.production_order_item_id=i.id,cnc_wall.updated_at=UTC_TIMESTAMP()
            """);
    }
}
