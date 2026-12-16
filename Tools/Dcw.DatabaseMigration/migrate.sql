INSERT INTO project (`Id`, `Code`, `CreatedAt`)
SELECT s.`Id`, s.`Code`, s.`CreatedAt`
FROM AACWallProduction.project s ;

INSERT INTO import_batch (`Id`, `ProjectId`, `SourcePath`, `HostName`, `ImportedBy`, `StationName`, `NewWalls`, `NewVersions`, `Unchanged`, `Skipped`, `Failed`, `CreatedAt`)
SELECT s.`Id`, s.`ProjectId`, s.`SourcePath`, s.`HostName`, s.`ImportedBy`, s.`StationName`, s.`NewWalls`, s.`NewVersions`, s.`Unchanged`, s.`Skipped`, s.`Failed`, s.`CreatedAt`
FROM AACWallProduction.import_batch s ;

INSERT INTO wall (`Id`, `ProjectId`, `WallCode`, `Floor`, `WallName`, `WallType`, `SourceType`, `Priority`, `CurrentVersionId`, `ReleasedVersionId`, `IsLegacy`, `CreatedAt`, `UpdatedAt`)
SELECT s.`Id`, s.`ProjectId`, s.`WallCode`, s.`Floor`, s.`WallName`, s.`WallType`, s.`SourceType`, s.`Priority`, s.`CurrentVersionId`, s.`ReleasedVersionId`, s.`IsLegacy`, s.`CreatedAt`, s.`UpdatedAt`
FROM AACWallProduction.wall s ;

INSERT INTO wall_version (`Id`, `WallId`, `VersionNo`, `ContentHash`, `BimJson`, `SchemaVersion`, `Pn`, `CoreThickness`, `CoreHeight`, `AacDensity`, `SliceCount`, `Status`, `ImportBatchId`, `CreatedBy`, `CreatedAt`, `AuditedBy`, `AuditedAt`)
SELECT s.`Id`, s.`WallId`, s.`VersionNo`, s.`ContentHash`, s.`BimJson`, s.`SchemaVersion`, s.`Pn`, s.`CoreThickness`, s.`CoreHeight`, s.`AacDensity`, s.`SliceCount`, s.`Status`, s.`ImportBatchId`, s.`CreatedBy`, s.`CreatedAt`, s.`AuditedBy`, s.`AuditedAt`
FROM AACWallProduction.wall_version s ;

INSERT INTO wall_slice (`Id`, `WallVersionId`, `SliceCode`, `SliceColumn`, `Pn`, `GluePn`, `Width`, `Height`, `Thickness`, `Density`, `SpecKey`, `SliceJson`, `Status`)
SELECT s.`Id`, s.`WallVersionId`, s.`SliceCode`, s.`SliceColumn`, s.`Pn`, s.`GluePn`, s.`Width`, s.`Height`, s.`Thickness`, s.`Density`, s.`SpecKey`, s.`SliceJson`, s.`Status`
FROM AACWallProduction.wall_slice s ;

INSERT INTO mould_batch (`Id`, `BatchCode`, `MouldCode`, `CreatedBy`, `CreatedAt`)
SELECT s.`Id`, s.`BatchCode`, s.`MouldCode`, s.`CreatedBy`, s.`CreatedAt`
FROM AACWallProduction.mould_batch s ;

INSERT INTO mould_batch_slice (`Id`, `MouldBatchId`, `WallSliceId`, `PositionIndex`)
SELECT s.`Id`, s.`MouldBatchId`, s.`WallSliceId`, s.`PositionIndex`
FROM AACWallProduction.mould_batch_slice s ;


INSERT INTO project(Code,CreatedAt)
SELECT ProjectName,MIN(ImportTime) FROM DcwCncStation.project GROUP BY ProjectName
ON DUPLICATE KEY UPDATE project.Id=project.Id;
UPDATE project p JOIN (
    SELECT c.*, ROW_NUMBER() OVER (PARTITION BY ProjectName ORDER BY ImportTime DESC,Id DESC) AS rn
    FROM DcwCncStation.project c
) s ON s.ProjectName=p.Code AND s.rn=1
SET p.source_folder_path=s.SourceFolderPath,p.host_name=s.HostName,p.imported_by=s.ImportedBy,
    p.total_walls=s.TotalWalls,p.notes=s.Notes;
SET @cnc=(SELECT id FROM station WHERE station_code='CNC_01');
SET @splice=(SELECT id FROM station WHERE station_code='SPLICE_01');
SET @line=(SELECT production_line_id FROM station WHERE id=@cnc);
-- Accounts
INSERT INTO workstation_user (`Username`, `NormalizedUsername`, `DisplayName`, `PasswordHash`, `Enabled`, `MustChangePassword`, `FailedAttempts`, `LockedUntilUtc`, `SessionVersion`, `Revision`)
SELECT s.`Username`, s.`NormalizedUsername`, s.`DisplayName`, s.`PasswordHash`, s.`Enabled`, s.`MustChangePassword`, s.`FailedAttempts`, s.`LockedUntilUtc`, s.`SessionVersion`, s.`Revision`
FROM DcwCncStation.workstation_user s WHERE NOT EXISTS (SELECT 1 FROM SpliceStation.workstation_user u WHERE u.NormalizedUsername=s.NormalizedUsername) OR JSON_UNQUOTE(JSON_EXTRACT(@mapping, CONCAT('$.',JSON_QUOTE(s.NormalizedUsername))))='DcwCncStation';

INSERT INTO workstation_user (`Username`, `NormalizedUsername`, `DisplayName`, `PasswordHash`, `Enabled`, `MustChangePassword`, `FailedAttempts`, `LockedUntilUtc`, `SessionVersion`, `Revision`)
SELECT s.`Username`, s.`NormalizedUsername`, s.`DisplayName`, s.`PasswordHash`, s.`Enabled`, s.`MustChangePassword`, s.`FailedAttempts`, s.`LockedUntilUtc`, s.`SessionVersion`, s.`Revision`
FROM SpliceStation.workstation_user s WHERE NOT EXISTS (SELECT 1 FROM DcwCncStation.workstation_user u WHERE u.NormalizedUsername=s.NormalizedUsername) OR JSON_UNQUOTE(JSON_EXTRACT(@mapping, CONCAT('$.',JSON_QUOTE(s.NormalizedUsername))))='SpliceStation';

-- CNC nodes
INSERT INTO user_station_role(user_id,station_id,role_id)
SELECT u.Id,@cnc,s.Role FROM DcwCncStation.workstation_user s JOIN workstation_user u ON u.NormalizedUsername=s.NormalizedUsername;
INSERT INTO opc_node_group (`Name`, `Description`, `SortOrder`, `CreatedAt`, `station_id`)
SELECT s.`Name`, s.`Description`, s.`SortOrder`, s.`CreatedAt`, @cnc
FROM DcwCncStation.opc_node_group s ;

INSERT INTO opc_node (`GroupId`, `NodeId`, `Description`, `IsWritable`, `IsShowInRealtime`, `SortOrder`, `CreatedAt`, `UpdatedAt`, `station_id`)
SELECT g.Id, s.`NodeId`, s.`Description`, s.`IsWritable`, s.`IsShowInRealtime`, s.`SortOrder`, s.`CreatedAt`, s.`UpdatedAt`, @cnc
FROM DcwCncStation.opc_node s LEFT JOIN DcwCncStation.opc_node_group old ON old.Id=s.GroupId LEFT JOIN opc_node_group g ON g.station_id=@cnc AND g.Name=old.Name;

-- Splice nodes
INSERT INTO user_station_role(user_id,station_id,role_id)
SELECT u.Id,@splice,s.Role FROM SpliceStation.workstation_user s JOIN workstation_user u ON u.NormalizedUsername=s.NormalizedUsername;
INSERT INTO opc_node_group (`Name`, `Description`, `SortOrder`, `CreatedAt`, `station_id`)
SELECT s.`Name`, s.`Description`, s.`SortOrder`, s.`CreatedAt`, @splice
FROM SpliceStation.opc_node_group s ;

INSERT INTO opc_node (`GroupId`, `NodeId`, `Description`, `IsWritable`, `IsShowInRealtime`, `SortOrder`, `CreatedAt`, `UpdatedAt`, `station_id`)
SELECT g.Id, s.`NodeId`, s.`Description`, s.`IsWritable`, s.`IsShowInRealtime`, s.`SortOrder`, s.`CreatedAt`, s.`UpdatedAt`, @splice
FROM SpliceStation.opc_node s LEFT JOIN SpliceStation.opc_node_group old ON old.Id=s.GroupId LEFT JOIN opc_node_group g ON g.station_id=@splice AND g.Name=old.Name;


-- Historical orders
INSERT INTO production_order(order_no,project_id,production_line_id,source_type,import_batch_id,priority,status,created_by,created_at,updated_at)
SELECT CONCAT('MO',DATE_FORMAT(h.created,'%Y%m%d'),LPAD(ROW_NUMBER() OVER (PARTITION BY DATE(h.created) ORDER BY h.project_id,h.batch_id),6,'0')),
h.project_id,@line,1,h.batch_id,0,0,h.actor,h.created,h.created FROM (
    SELECT w.ProjectId project_id,v.ImportBatchId batch_id,MIN(v.CreatedAt) created,MIN(v.CreatedBy) actor
    FROM wall_version v JOIN wall w ON w.Id=v.WallId GROUP BY w.ProjectId,v.ImportBatchId
) h;
INSERT INTO production_order_item(production_order_id,wall_version_id,quantity,status,sort_order,created_at,updated_at)
SELECT o.id,v.Id,1,CASE WHEN v.Status=2 THEN 5 WHEN EXISTS (SELECT 1 FROM AACWallProduction.process_task t WHERE t.WallVersionId=v.Id AND t.ProcessCode=8 AND t.Status=3) THEN 4
WHEN EXISTS (SELECT 1 FROM AACWallProduction.process_task t WHERE t.WallVersionId=v.Id AND (t.Status IN (2,3) OR t.StartedAt IS NOT NULL)) THEN 3
WHEN v.Status=1 THEN 2 ELSE 0 END,ROW_NUMBER() OVER (PARTITION BY o.id ORDER BY v.Id),v.CreatedAt,v.CreatedAt
FROM wall_version v JOIN wall w ON w.Id=v.WallId JOIN production_order o ON o.project_id=w.ProjectId AND o.import_batch_id <=> v.ImportBatchId;
UPDATE production_order o JOIN (
    SELECT production_order_id,CASE WHEN SUM(status<>5)=0 THEN 5 WHEN SUM(status NOT IN (4,5))=0 THEN 4
    WHEN SUM(status IN (3,4))>0 THEN 3 WHEN SUM(status=0)=0 THEN 2 WHEN SUM(status=2)>0 THEN 1 ELSE 0 END state
    FROM production_order_item GROUP BY production_order_id
) i ON o.id=i.production_order_id SET o.status=i.state;
INSERT INTO process_task (`Id`, `ProcessCode`, `MouldBatchId`, `WallVersionId`, `Status`, `StationName`, `Operator`, `ReadyAt`, `StartedAt`, `CompletedAt`, `CreatedAt`, `production_order_item_id`, `station_id`, `operator_id`)
SELECT s.`Id`, s.`ProcessCode`, s.`MouldBatchId`, s.`WallVersionId`, s.`Status`, s.`StationName`, s.`Operator`, s.`ReadyAt`, s.`StartedAt`, s.`CompletedAt`, s.`CreatedAt`, i.id, CASE WHEN s.StationName IN ('CncWallStation','CncStation') THEN @cnc WHEN s.StationName='SpliceStation' THEN @splice END, u.Id
FROM AACWallProduction.process_task s LEFT JOIN production_order_item i ON i.wall_version_id=s.WallVersionId LEFT JOIN workstation_user u ON u.NormalizedUsername=UPPER(s.Operator);

-- CNC extensions
INSERT INTO cnc_wall (`Id`, `ProjectId`, `WallId`, `ProjectName`, `Floor`, `WallName`, `BimJsonData`, `PipelineStage`, `MomJsonData`, `Priority`, `Status`, `AuditStatus`, `CentralWallId`, `CentralVersionId`, `SourceType`, `SchemaVersion`, `IsDeleted`, `StartProductionTime`, `EndProductionTime`, `ImportTime`, `UpdatedAt`, `UpdatedBy`)
SELECT s.`Id`, p.Id, s.`WallId`, s.`ProjectName`, s.`Floor`, s.`WallName`, s.`BimJsonData`, s.`PipelineStage`, s.`MomJsonData`, s.`Priority`, s.`Status`, s.`AuditStatus`, w.Id, v.Id, s.`SourceType`, s.`SchemaVersion`, s.`IsDeleted`, s.`StartProductionTime`, s.`EndProductionTime`, s.`ImportTime`, s.`UpdatedAt`, s.`UpdatedBy`
FROM DcwCncStation.wall s JOIN project p ON p.Code=s.ProjectName JOIN wall w ON w.ProjectId=p.Id AND w.WallCode=s.WallId JOIN wall_version v ON v.WallId=w.Id AND (v.Id=s.CentralVersionId OR (s.CentralVersionId IS NULL AND v.ContentHash=SHA2(s.BimJsonData,256)));

INSERT INTO cnc_data_check_record (`Id`, `WallId`, `Version`, `BimScore`, `MomScore`, `ErrorCount`, `CriticalCount`, `Operator`, `CheckTime`, `DurationMs`, `Result`)
SELECT s.`Id`, s.`WallId`, s.`Version`, s.`BimScore`, s.`MomScore`, s.`ErrorCount`, s.`CriticalCount`, s.`Operator`, s.`CheckTime`, s.`DurationMs`, s.`Result`
FROM DcwCncStation.data_check_record s ;

INSERT INTO cnc_validation_error (`Id`, `WallId`, `GroupId`, `DataCheckGroupId`, `PipelineStage`, `ErrorCode`, `ErrorMessage`, `ErrorMessageEn`, `Severity`, `ErrorCategory`, `FeatureCategory`, `CreatedAt`)
SELECT s.`Id`, s.`WallId`, s.`GroupId`, s.`DataCheckGroupId`, s.`PipelineStage`, s.`ErrorCode`, s.`ErrorMessage`, s.`ErrorMessageEn`, s.`Severity`, s.`ErrorCategory`, s.`FeatureCategory`, s.`CreatedAt`
FROM DcwCncStation.validation_error s ;

INSERT INTO cnc_plc_instruction (`Id`, `WallId`, `T`, `F`, `D`, `X0`, `Y0`, `Z0`, `X1`, `Y1`, `Z1`, `SortOrder`, `Side`, `HandlerName`, `FeatureName`, `Description`, `UpdatedBy`, `UpdatedAt`)
SELECT s.`Id`, s.`WallId`, s.`T`, s.`F`, s.`D`, s.`X0`, s.`Y0`, s.`Z0`, s.`X1`, s.`Y1`, s.`Z1`, s.`SortOrder`, s.`Side`, s.`HandlerName`, s.`FeatureName`, s.`Description`, s.`UpdatedBy`, s.`UpdatedAt`
FROM DcwCncStation.plc_instruction s ;

INSERT INTO cnc_machining_record (`Id`, `WallId`, `Operator`, `StartTime`, `EndTime`, `TotalDurationSeconds`, `Status`)
SELECT s.`Id`, s.`WallId`, s.`Operator`, s.`StartTime`, s.`EndTime`, s.`TotalDurationSeconds`, s.`Status`
FROM DcwCncStation.machining_record s ;

INSERT INTO cnc_machining_exception (`Id`, `WallId`, `ExceptionType`, `CustomType`, `Description`, `PhotoPaths`, `Registrant`, `CreatedAt`, `OccurredAt`, `FrequencyCount`, `IsResolved`, `RepairMethod`, `Resolver`, `RepairDuration`, `CompletionTime`, `ImprovementSuggestion`, `Remarks`)
SELECT s.`Id`, s.`WallId`, s.`ExceptionType`, s.`CustomType`, s.`Description`, s.`PhotoPaths`, s.`Registrant`, s.`CreatedAt`, s.`OccurredAt`, s.`FrequencyCount`, s.`IsResolved`, s.`RepairMethod`, s.`Resolver`, s.`RepairDuration`, s.`CompletionTime`, s.`ImprovementSuggestion`, s.`Remarks`
FROM DcwCncStation.machining_exception s ;

INSERT INTO opc_write_record (`Id`, `WallId`, `GroupId`, `NodeId`, `Value`, `CreatedAt`, `station_id`)
SELECT s.`Id`, s.`WallId`, s.`GroupId`, s.`NodeId`, s.`Value`, s.`CreatedAt`, @cnc
FROM DcwCncStation.opc s ;


UPDATE cnc_wall c JOIN production_order_item i ON i.wall_version_id=c.CentralVersionId
SET c.production_order_item_id=i.id;

UPDATE process_task t JOIN station s ON (t.StationName IN ('CncWallStation','CncStation') AND s.station_code='CNC_01')
    OR (t.StationName='SpliceStation' AND s.station_code='SPLICE_01')
LEFT JOIN workstation_user u ON u.NormalizedUsername=UPPER(t.Operator)
SET t.station_id=s.id,t.operator_id=u.Id WHERE t.station_id IS NULL;
UPDATE production_order_item i JOIN (
    SELECT production_order_item_id item_id, MAX(Status=2 OR StartedAt IS NOT NULL) started,
           MAX(ProcessCode=8 AND Status=3) finished FROM process_task GROUP BY production_order_item_id
) t ON t.item_id=i.id SET i.status=CASE WHEN t.finished THEN 4 WHEN t.started THEN 3 ELSE i.status END;
UPDATE production_order o JOIN (
    SELECT i.production_order_id, MIN(t.StartedAt) started, MAX(t.CompletedAt) finished,
        COUNT(DISTINCT CASE WHEN i.status<>5 THEN i.id END) active_items,
        COUNT(DISTINCT CASE WHEN i.status=4 THEN i.id END) done_items,
        MAX(i.status IN (3,4)) in_production FROM production_order_item i
    LEFT JOIN process_task t ON t.production_order_item_id=i.id GROUP BY i.production_order_id
) r ON r.production_order_id=o.id SET o.actual_start_time=r.started,
    o.actual_end_time=IF(r.active_items>0 AND r.active_items=r.done_items,r.finished,NULL),
    o.status=CASE WHEN r.active_items>0 AND r.active_items=r.done_items THEN 4 WHEN r.in_production THEN 3 ELSE o.status END;
