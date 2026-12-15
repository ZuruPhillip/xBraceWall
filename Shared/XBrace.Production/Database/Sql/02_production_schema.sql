USE `AACWallProduction`;

CREATE TABLE IF NOT EXISTS `Project` (
    `Id` BIGINT NOT NULL AUTO_INCREMENT,
    `Code` VARCHAR(256) NOT NULL,
    `CreatedAt` DATETIME(6) NOT NULL,
    PRIMARY KEY (`Id`),
    UNIQUE KEY `UX_Project_Code` (`Code`)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `ImportBatch` (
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
    FOREIGN KEY (`ProjectId`) REFERENCES `Project` (`Id`) ON DELETE RESTRICT
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `Wall` (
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
    FOREIGN KEY (`ProjectId`) REFERENCES `Project` (`Id`) ON DELETE RESTRICT
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `WallVersion` (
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
    FOREIGN KEY (`WallId`) REFERENCES `Wall` (`Id`) ON DELETE RESTRICT
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `WallSlice` (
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
    FOREIGN KEY (`WallVersionId`) REFERENCES `WallVersion` (`Id`) ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `MouldBatch` (
    `Id` BIGINT NOT NULL AUTO_INCREMENT,
    `BatchCode` VARCHAR(64) NOT NULL,
    `MouldCode` VARCHAR(64) NOT NULL,
    `CreatedBy` VARCHAR(64) NOT NULL,
    `CreatedAt` DATETIME(6) NOT NULL,
    PRIMARY KEY (`Id`),
    UNIQUE KEY `UX_MouldBatch_BatchCode` (`BatchCode`)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `MouldBatchSlice` (
    `Id` BIGINT NOT NULL AUTO_INCREMENT,
    `MouldBatchId` BIGINT NOT NULL,
    `WallSliceId` BIGINT NOT NULL,
    `PositionIndex` INT NOT NULL,
    PRIMARY KEY (`Id`),
    UNIQUE KEY `UX_MouldBatchSlice_WallSliceId` (`WallSliceId`),
    KEY `IX_MouldBatchSlice_MouldBatchId` (`MouldBatchId`),
    FOREIGN KEY (`WallSliceId`) REFERENCES `WallSlice` (`Id`) ON DELETE RESTRICT,
    FOREIGN KEY (`MouldBatchId`) REFERENCES `MouldBatch` (`Id`) ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `ProcessStep` (
    `Code` INT NOT NULL,
    `Name` VARCHAR(32) NOT NULL,
    `Line` INT NOT NULL,
    `Sequence` INT NOT NULL,
    `Unit` INT NOT NULL,
    PRIMARY KEY (`Code`)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `ProcessTask` (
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
    PRIMARY KEY (`Id`),
    UNIQUE KEY `UX_ProcessTask_ProcessCode_MouldBatchId` (`ProcessCode`, `MouldBatchId`),
    UNIQUE KEY `UX_ProcessTask_ProcessCode_WallVersionId` (`ProcessCode`, `WallVersionId`),
    KEY `IX_ProcessTask_ProcessCode_Status` (`ProcessCode`, `Status`),
    FOREIGN KEY (`MouldBatchId`) REFERENCES `MouldBatch` (`Id`) ON DELETE RESTRICT,
    FOREIGN KEY (`WallVersionId`) REFERENCES `WallVersion` (`Id`) ON DELETE RESTRICT,
    FOREIGN KEY (`ProcessCode`) REFERENCES `ProcessStep` (`Code`) ON DELETE RESTRICT,
    CONSTRAINT `CK_ProcessTask_Unit` CHECK ((`MouldBatchId` IS NULL) <> (`WallVersionId` IS NULL))
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `SchemaInfo` (
    `Id` INT NOT NULL,
    `Version` INT NOT NULL,
    PRIMARY KEY (`Id`)
) ENGINE=InnoDB;

INSERT INTO `ProcessStep` (`Code`, `Name`, `Line`, `Sequence`, `Unit`) VALUES
    (1, 'Batching', 1, 1, 1),
    (2, 'Demould', 1, 2, 1),
    (3, 'Curing', 1, 3, 1),
    (4, 'Cutting', 1, 4, 1),
    (5, 'Splice', 2, 5, 2),
    (6, 'Flip', 2, 6, 2),
    (7, 'Cnc', 2, 7, 2),
    (8, 'Glue', 2, 8, 2)
ON DUPLICATE KEY UPDATE `Code` = `ProcessStep`.`Code`;

INSERT INTO `SchemaInfo` (`Id`, `Version`) VALUES (1, 1)
ON DUPLICATE KEY UPDATE `Id` = `SchemaInfo`.`Id`;
