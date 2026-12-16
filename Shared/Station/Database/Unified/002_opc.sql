SET NAMES utf8mb4;

CREATE TABLE IF NOT EXISTS `opc_node_group` (
    station_id BIGINT NOT NULL,
    FOREIGN KEY (station_id) REFERENCES station(id),
    `id`          int          NOT NULL AUTO_INCREMENT,
    `name`        varchar(64)  CHARACTER SET utf8mb4 NOT NULL COMMENT '分组名称（唯一）',
    `description` varchar(256) CHARACTER SET utf8mb4 NULL COMMENT '分组描述',
    `sort_order`   int          NOT NULL DEFAULT 0 COMMENT '排序序号（升序显示）',
    `created_at`   timestamp    NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT `PK_OpcNodeGroup` PRIMARY KEY (`id`),
    UNIQUE KEY station_group (station_id, id),
    UNIQUE KEY `UX_OpcNodeGroup_Name` (station_id, `name`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='OPC 节点分组';

CREATE TABLE IF NOT EXISTS `opc_node` (
    `id`               bigint       NOT NULL AUTO_INCREMENT,
    station_id BIGINT NOT NULL,
    FOREIGN KEY (station_id) REFERENCES station(id),
    `group_id`          int          NULL COMMENT '所属分组（NULL=未分组）',
    `node_id`           varchar(256) CHARACTER SET utf8mb4 NOT NULL COMMENT 'OPC UA NodeId',
    `description`      varchar(256) CHARACTER SET utf8mb4 NULL COMMENT '节点描述/别名',
    `is_writable`       tinyint(1)   NOT NULL DEFAULT 0 COMMENT '是否可写',
    `is_show_in_realtime` tinyint(1)   NOT NULL DEFAULT 0 COMMENT '是否在控制页实时参数面板显示',
    `sort_order`        int          NOT NULL DEFAULT 0 COMMENT '排序序号（升序显示）',
    `created_at`        timestamp    NOT NULL DEFAULT CURRENT_TIMESTAMP,
    `updated_at`        timestamp    NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT `PK_OpcNode` PRIMARY KEY (`id`),
    UNIQUE KEY `UX_OpcNode_NodeId` (station_id, `node_id`),
    KEY `IX_OpcNode_GroupId` (`group_id`),
    CONSTRAINT `FK_OpcNode_OpcNodeGroup_GroupId` FOREIGN KEY (station_id, `group_id`)
        REFERENCES `opc_node_group` (station_id, `id`) ON DELETE RESTRICT
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='OPC 节点配置';
