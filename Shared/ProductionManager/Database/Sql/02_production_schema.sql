CREATE TABLE IF NOT EXISTS `project` (
    `Id` BIGINT NOT NULL AUTO_INCREMENT,
    `Code` VARCHAR(256) NOT NULL,
    `CreatedAt` DATETIME(6) NOT NULL,
    source_folder_path varchar(1024) NULL,
    host_name varchar(256) NULL,
    imported_by varchar(256) NULL,
    total_walls int NOT NULL DEFAULT 0,
    notes text NULL,
    PRIMARY KEY (`Id`),
    UNIQUE KEY `UX_Project_Code` (`Code`)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `import_batch` (
    `Id` BIGINT NOT NULL AUTO_INCREMENT,
    `ProjectId` BIGINT NOT NULL,
    `SourcePath` VARCHAR(1024) NOT NULL,
    `HostName` VARCHAR(256) NOT NULL,
    `ImportedBy` VARCHAR(64) NOT NULL,
    `StationName` VARCHAR(64) NOT NULL,
    `NewWalls` INT NOT NULL,
    `NewVersions` INT NOT NULL,
    `Unchanged` INT NOT NULL,
    `Skipped` INT NOT NULL,
    `Failed` INT NOT NULL,
    `CreatedAt` DATETIME(6) NOT NULL,
    PRIMARY KEY (`Id`),
    KEY `IX_ImportBatch_ProjectId` (`ProjectId`),
    FOREIGN KEY (`ProjectId`) REFERENCES `project` (`Id`) ON DELETE RESTRICT
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `wall` (
    `Id` BIGINT NOT NULL AUTO_INCREMENT,
    `ProjectId` BIGINT NOT NULL,
    `WallCode` VARCHAR(256) NOT NULL,
    `Floor` INT NOT NULL,
    `WallName` VARCHAR(256) NOT NULL,
    `WallType` VARCHAR(64) NULL,
    `SourceType` INT NOT NULL,
    `Priority` INT NOT NULL,
    `CurrentVersionId` BIGINT NULL,
    `ReleasedVersionId` BIGINT NULL,
    `IsLegacy` TINYINT(1) NOT NULL,
    `CreatedAt` DATETIME(6) NOT NULL,
    `UpdatedAt` DATETIME(6) NOT NULL,
    PRIMARY KEY (`Id`),
    UNIQUE KEY `UX_Wall_ProjectId_WallCode` (`ProjectId`, `WallCode`),
    FOREIGN KEY (`ProjectId`) REFERENCES `project` (`Id`) ON DELETE RESTRICT
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `wall_version` (
    `Id` BIGINT NOT NULL AUTO_INCREMENT,
    `WallId` BIGINT NOT NULL,
    `VersionNo` INT NOT NULL,
    `ContentHash` CHAR(64) NOT NULL,
    `BimJson` MEDIUMTEXT NOT NULL,
    `SchemaVersion` VARCHAR(64) NOT NULL,
    `Pn` VARCHAR(64) NULL,
    `CoreThickness` DOUBLE NOT NULL,
    `CoreHeight` DOUBLE NOT NULL,
    `AacDensity` DOUBLE NOT NULL,
    `SliceCount` INT NOT NULL,
    `Status` INT NOT NULL,
    `ImportBatchId` BIGINT NULL,
    `CreatedBy` VARCHAR(64) NOT NULL,
    `CreatedAt` DATETIME(6) NOT NULL,
    `AuditedBy` VARCHAR(64) NULL,
    `AuditedAt` DATETIME(6) NULL,
    PRIMARY KEY (`Id`),
    UNIQUE KEY `UX_WallVersion_WallId_VersionNo` (`WallId`, `VersionNo`),
    UNIQUE KEY `UX_WallVersion_WallId_ContentHash` (`WallId`, `ContentHash`),
    FOREIGN KEY (`WallId`) REFERENCES `wall` (`Id`) ON DELETE RESTRICT
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `wall_slice` (
    `Id` BIGINT NOT NULL AUTO_INCREMENT,
    `WallVersionId` BIGINT NOT NULL,
    `SliceCode` VARCHAR(256) NOT NULL,
    `SliceColumn` INT NOT NULL,
    `Pn` VARCHAR(64) NULL,
    `GluePn` VARCHAR(64) NULL,
    `Width` DOUBLE NOT NULL,
    `Height` DOUBLE NOT NULL,
    `Thickness` DOUBLE NOT NULL,
    `Density` DOUBLE NOT NULL,
    `SpecKey` VARCHAR(128) NOT NULL,
    `SliceJson` JSON NOT NULL,
    `Status` INT NOT NULL,
    PRIMARY KEY (`Id`),
    UNIQUE KEY `UX_WallSlice_WallVersionId_SliceCode` (`WallVersionId`, `SliceCode`),
    KEY `IX_WallSlice_Status_SpecKey` (`Status`, `SpecKey`),
    FOREIGN KEY (`WallVersionId`) REFERENCES `wall_version` (`Id`) ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `mould_batch` (
    `Id` BIGINT NOT NULL AUTO_INCREMENT,
    `BatchCode` VARCHAR(64) NOT NULL,
    `MouldCode` VARCHAR(64) NOT NULL,
    `CreatedBy` VARCHAR(64) NOT NULL,
    `CreatedAt` DATETIME(6) NOT NULL,
    PRIMARY KEY (`Id`),
    UNIQUE KEY `UX_MouldBatch_BatchCode` (`BatchCode`)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `mould_batch_slice` (
    `Id` BIGINT NOT NULL AUTO_INCREMENT,
    `MouldBatchId` BIGINT NOT NULL,
    `WallSliceId` BIGINT NOT NULL,
    `PositionIndex` INT NOT NULL,
    PRIMARY KEY (`Id`),
    UNIQUE KEY `UX_MouldBatchSlice_WallSliceId` (`WallSliceId`),
    KEY `IX_MouldBatchSlice_MouldBatchId` (`MouldBatchId`),
    FOREIGN KEY (`WallSliceId`) REFERENCES `wall_slice` (`Id`) ON DELETE RESTRICT,
    FOREIGN KEY (`MouldBatchId`) REFERENCES `mould_batch` (`Id`) ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `process_step` (
    `Code` INT NOT NULL,
    `Name` VARCHAR(32) NOT NULL,
    `Line` INT NOT NULL,
    `Sequence` INT NOT NULL,
    `Unit` INT NOT NULL,
    PRIMARY KEY (`Code`)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS production_order (
    id BIGINT PRIMARY KEY AUTO_INCREMENT,
    order_no VARCHAR(40) NOT NULL,
    project_id BIGINT NOT NULL,
    production_line_id BIGINT NOT NULL,
    source_type INT NOT NULL,
    import_batch_id BIGINT NULL,
    priority INT NOT NULL,
    status INT NOT NULL,
    planned_start_time DATETIME(6) NULL,
    planned_end_time DATETIME(6) NULL,
    actual_start_time DATETIME(6) NULL,
    actual_end_time DATETIME(6) NULL,
    created_by VARCHAR(64) NOT NULL,
    created_at DATETIME(6) NOT NULL,
    updated_at DATETIME(6) NOT NULL,
    source_system VARCHAR(128) NULL,
    external_order_id VARCHAR(128) NULL,
    external_order_no VARCHAR(128) NULL,
    external_revision VARCHAR(128) NULL,
    received_at DATETIME(6) NULL,
    UNIQUE KEY ux_order_no (order_no),
    UNIQUE KEY ux_order_external (source_system, external_order_id),
    UNIQUE KEY ux_order_batch (import_batch_id),
    FOREIGN KEY (project_id) REFERENCES project(Id),
    FOREIGN KEY (production_line_id) REFERENCES production_line(id),
    FOREIGN KEY (import_batch_id) REFERENCES import_batch(Id)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS production_order_item (
    id BIGINT PRIMARY KEY AUTO_INCREMENT,
    production_order_id BIGINT NOT NULL,
    wall_version_id BIGINT NOT NULL,
    quantity INT NOT NULL CHECK (quantity=1),
    status INT NOT NULL,
    sort_order INT NOT NULL,
    created_at DATETIME(6) NOT NULL,
    updated_at DATETIME(6) NOT NULL,
    external_item_id VARCHAR(128) NULL,
    external_product_id VARCHAR(128) NULL,
    UNIQUE KEY ux_order_item_version (wall_version_id),
    UNIQUE KEY ux_order_item_external (production_order_id, external_item_id),
    FOREIGN KEY (production_order_id) REFERENCES production_order(id),
    FOREIGN KEY (wall_version_id) REFERENCES wall_version(Id)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `process_task` (
    `Id` BIGINT NOT NULL AUTO_INCREMENT,
    `ProcessCode` INT NOT NULL,
    `MouldBatchId` BIGINT NULL,
    `WallVersionId` BIGINT NULL,
    `Status` INT NOT NULL,
    `StationName` VARCHAR(64) NULL,
    `Operator` VARCHAR(64) NULL,
    `ReadyAt` DATETIME(6) NULL,
    `StartedAt` DATETIME(6) NULL,
    `CompletedAt` DATETIME(6) NULL,
    `CreatedAt` DATETIME(6) NOT NULL,
    station_id BIGINT NULL,
    operator_id BIGINT NULL,
    production_order_item_id BIGINT NULL,
    FOREIGN KEY (station_id) REFERENCES station(id),
    FOREIGN KEY (operator_id) REFERENCES workstation_user(Id),
    FOREIGN KEY (production_order_item_id) REFERENCES production_order_item(id),
    PRIMARY KEY (`Id`),
    UNIQUE KEY `UX_ProcessTask_ProcessCode_MouldBatchId` (`ProcessCode`, `MouldBatchId`),
    UNIQUE KEY `UX_ProcessTask_ProcessCode_WallVersionId` (`ProcessCode`, `WallVersionId`),
    KEY `IX_ProcessTask_ProcessCode_Status` (`ProcessCode`, `Status`),
    FOREIGN KEY (`MouldBatchId`) REFERENCES `mould_batch` (`Id`) ON DELETE RESTRICT,
    FOREIGN KEY (`WallVersionId`) REFERENCES `wall_version` (`Id`) ON DELETE RESTRICT,
    FOREIGN KEY (`ProcessCode`) REFERENCES `process_step` (`Code`) ON DELETE RESTRICT,
    CONSTRAINT `CK_ProcessTask_Unit` CHECK ((`MouldBatchId` IS NULL) <> (`WallVersionId` IS NULL))
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `schema_info` (
    `Id` INT NOT NULL,
    `Version` INT NOT NULL,
    PRIMARY KEY (`Id`)
) ENGINE=InnoDB;

INSERT INTO `process_step` (`Code`, `Name`, `Line`, `Sequence`, `Unit`) VALUES
    (1, 'Batching', 1, 1, 1),
    (2, 'Demould', 1, 2, 1),
    (3, 'Curing', 1, 3, 1),
    (4, 'Cutting', 1, 4, 1),
    (5, 'Splice', 2, 5, 2),
    (6, 'Flip', 2, 6, 2),
    (7, 'Cnc', 2, 7, 2),
    (8, 'Glue', 2, 8, 2)
ON DUPLICATE KEY UPDATE `Code` = `process_step`.`Code`;

INSERT INTO `schema_info` (`Id`, `Version`) VALUES (1, 1)
ON DUPLICATE KEY UPDATE `Id` = `schema_info`.`Id`;
