CREATE TABLE IF NOT EXISTS `project` (
    `id` BIGINT NOT NULL AUTO_INCREMENT,
    `code` VARCHAR(256) NOT NULL,
    `created_at` DATETIME(6) NOT NULL,
    source_folder_path varchar(1024) NULL,
    host_name varchar(256) NULL,
    imported_by varchar(256) NULL,
    total_walls int NOT NULL DEFAULT 0,
    notes text NULL,
    PRIMARY KEY (`id`),
    UNIQUE KEY `UX_Project_Code` (`code`)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `import_batch` (
    `id` BIGINT NOT NULL AUTO_INCREMENT,
    `project_id` BIGINT NOT NULL,
    `source_path` VARCHAR(1024) NOT NULL,
    `host_name` VARCHAR(256) NOT NULL,
    `imported_by` VARCHAR(64) NOT NULL,
    `station_name` VARCHAR(64) NOT NULL,
    `new_walls` INT NOT NULL,
    `new_versions` INT NOT NULL,
    `unchanged` INT NOT NULL,
    `skipped` INT NOT NULL,
    `failed` INT NOT NULL,
    `created_at` DATETIME(6) NOT NULL,
    PRIMARY KEY (`id`),
    KEY `IX_ImportBatch_ProjectId` (`project_id`),
    FOREIGN KEY (`project_id`) REFERENCES `project` (`id`) ON DELETE RESTRICT
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `wall` (
    `id` BIGINT NOT NULL AUTO_INCREMENT,
    `project_id` BIGINT NOT NULL,
    `wall_code` VARCHAR(256) NOT NULL,
    `floor` INT NOT NULL,
    `wall_name` VARCHAR(256) NOT NULL,
    `wall_type` VARCHAR(64) NULL,
    `source_type` INT NOT NULL,
    `priority` INT NOT NULL,
    `current_version_id` BIGINT NULL,
    `released_version_id` BIGINT NULL,
    `is_legacy` TINYINT(1) NOT NULL,
    `created_at` DATETIME(6) NOT NULL,
    `updated_at` DATETIME(6) NOT NULL,
    PRIMARY KEY (`id`),
    UNIQUE KEY `UX_Wall_ProjectId_WallCode` (`project_id`, `wall_code`),
    FOREIGN KEY (`project_id`) REFERENCES `project` (`id`) ON DELETE RESTRICT
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `wall_version` (
    `id` BIGINT NOT NULL AUTO_INCREMENT,
    `wall_id` BIGINT NOT NULL,
    `version_no` INT NOT NULL,
    `content_hash` CHAR(64) NOT NULL,
    `bim_json` MEDIUMTEXT NOT NULL,
    `schema_version` VARCHAR(64) NOT NULL,
    `pn` VARCHAR(64) NULL,
    `core_thickness` DOUBLE NOT NULL,
    `core_height` DOUBLE NOT NULL,
    `aac_density` DOUBLE NOT NULL,
    `slice_count` INT NOT NULL,
    `status` INT NOT NULL,
    `import_batch_id` BIGINT NULL,
    `created_by` VARCHAR(64) NOT NULL,
    `created_at` DATETIME(6) NOT NULL,
    `audited_by` VARCHAR(64) NULL,
    `audited_at` DATETIME(6) NULL,
    PRIMARY KEY (`id`),
    UNIQUE KEY `UX_WallVersion_WallId_VersionNo` (`wall_id`, `version_no`),
    UNIQUE KEY `UX_WallVersion_WallId_ContentHash` (`wall_id`, `content_hash`),
    FOREIGN KEY (`wall_id`) REFERENCES `wall` (`id`) ON DELETE RESTRICT
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `wall_slice` (
    `id` BIGINT NOT NULL AUTO_INCREMENT,
    `wall_version_id` BIGINT NOT NULL,
    `slice_code` VARCHAR(256) NOT NULL,
    `slice_column` INT NOT NULL,
    `pn` VARCHAR(64) NULL,
    `glue_pn` VARCHAR(64) NULL,
    `width` DOUBLE NOT NULL,
    `height` DOUBLE NOT NULL,
    `thickness` DOUBLE NOT NULL,
    `density` DOUBLE NOT NULL,
    `spec_key` VARCHAR(128) NOT NULL,
    `slice_json` JSON NOT NULL,
    `status` INT NOT NULL,
    PRIMARY KEY (`id`),
    UNIQUE KEY `UX_WallSlice_WallVersionId_SliceCode` (`wall_version_id`, `slice_code`),
    KEY `IX_WallSlice_Status_SpecKey` (`status`, `spec_key`),
    FOREIGN KEY (`wall_version_id`) REFERENCES `wall_version` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `mould_batch` (
    `id` BIGINT NOT NULL AUTO_INCREMENT,
    `batch_code` VARCHAR(64) NOT NULL,
    `mould_code` VARCHAR(64) NOT NULL,
    `created_by` VARCHAR(64) NOT NULL,
    `created_at` DATETIME(6) NOT NULL,
    PRIMARY KEY (`id`),
    UNIQUE KEY `UX_MouldBatch_BatchCode` (`batch_code`)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `mould_batch_slice` (
    `id` BIGINT NOT NULL AUTO_INCREMENT,
    `mould_batch_id` BIGINT NOT NULL,
    `wall_slice_id` BIGINT NOT NULL,
    `position_index` INT NOT NULL,
    PRIMARY KEY (`id`),
    UNIQUE KEY `UX_MouldBatchSlice_WallSliceId` (`wall_slice_id`),
    KEY `IX_MouldBatchSlice_MouldBatchId` (`mould_batch_id`),
    FOREIGN KEY (`wall_slice_id`) REFERENCES `wall_slice` (`id`) ON DELETE RESTRICT,
    FOREIGN KEY (`mould_batch_id`) REFERENCES `mould_batch` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `process_step` (
    `code` INT NOT NULL,
    `name` VARCHAR(32) NOT NULL,
    `line` INT NOT NULL,
    `sequence` INT NOT NULL,
    `unit` INT NOT NULL,
    PRIMARY KEY (`code`)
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
    FOREIGN KEY (project_id) REFERENCES project(id),
    FOREIGN KEY (production_line_id) REFERENCES production_line(id),
    FOREIGN KEY (import_batch_id) REFERENCES import_batch(id)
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
    FOREIGN KEY (wall_version_id) REFERENCES wall_version(id)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `process_task` (
    `id` BIGINT NOT NULL AUTO_INCREMENT,
    `process_code` INT NOT NULL,
    `mould_batch_id` BIGINT NULL,
    `wall_version_id` BIGINT NULL,
    `status` INT NOT NULL,
    `station_name` VARCHAR(64) NULL,
    `operator` VARCHAR(64) NULL,
    `ready_at` DATETIME(6) NULL,
    `started_at` DATETIME(6) NULL,
    `completed_at` DATETIME(6) NULL,
    `created_at` DATETIME(6) NOT NULL,
    station_id BIGINT NULL,
    operator_id BIGINT NULL,
    production_order_item_id BIGINT NULL,
    FOREIGN KEY (station_id) REFERENCES station(id),
    FOREIGN KEY (operator_id) REFERENCES workstation_user(id),
    FOREIGN KEY (production_order_item_id) REFERENCES production_order_item(id),
    PRIMARY KEY (`id`),
    UNIQUE KEY `UX_ProcessTask_ProcessCode_MouldBatchId` (`process_code`, `mould_batch_id`),
    UNIQUE KEY `UX_ProcessTask_ProcessCode_WallVersionId` (`process_code`, `wall_version_id`),
    KEY `IX_ProcessTask_ProcessCode_Status` (`process_code`, `status`),
    FOREIGN KEY (`mould_batch_id`) REFERENCES `mould_batch` (`id`) ON DELETE RESTRICT,
    FOREIGN KEY (`wall_version_id`) REFERENCES `wall_version` (`id`) ON DELETE RESTRICT,
    FOREIGN KEY (`process_code`) REFERENCES `process_step` (`code`) ON DELETE RESTRICT,
    CONSTRAINT `CK_ProcessTask_Unit` CHECK ((`mould_batch_id` IS NULL) <> (`wall_version_id` IS NULL))
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `schema_info` (
    `id` INT NOT NULL,
    `version` INT NOT NULL,
    PRIMARY KEY (`id`)
) ENGINE=InnoDB;

INSERT INTO `process_step` (`code`, `name`, `line`, `sequence`, `unit`) VALUES
    (1, 'Batching', 1, 1, 1),
    (2, 'Demould', 1, 2, 1),
    (3, 'Curing', 1, 3, 1),
    (4, 'Cutting', 1, 4, 1),
    (5, 'Splice', 2, 5, 2),
    (6, 'Flip', 2, 6, 2),
    (7, 'Cnc', 2, 7, 2),
    (8, 'Glue', 2, 8, 2)
ON DUPLICATE KEY UPDATE `code` = `process_step`.`code`;

INSERT INTO `schema_info` (`id`, `version`) VALUES (1, 1)
ON DUPLICATE KEY UPDATE `id` = `schema_info`.`id`;
