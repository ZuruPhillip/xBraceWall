SET NAMES utf8mb4;

CREATE TABLE IF NOT EXISTS `opc_node_group` (
    station_id BIGINT NOT NULL,
    FOREIGN KEY (station_id) REFERENCES station(id),
    `Id`          int          NOT NULL AUTO_INCREMENT,
    `Name`        varchar(64)  CHARACTER SET utf8mb4 NOT NULL COMMENT '分组名称（唯一）',
    `Description` varchar(256) CHARACTER SET utf8mb4 NULL COMMENT '分组描述',
    `SortOrder`   int          NOT NULL DEFAULT 0 COMMENT '排序序号（升序显示）',
    `CreatedAt`   timestamp    NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT `PK_OpcNodeGroup` PRIMARY KEY (`Id`),
    UNIQUE KEY station_group (station_id, Id),
    UNIQUE KEY `UX_OpcNodeGroup_Name` (station_id, `Name`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='OPC 节点分组';

CREATE TABLE IF NOT EXISTS `opc_node` (
    station_id BIGINT NOT NULL,
    FOREIGN KEY (station_id) REFERENCES station(id),
    `Id`               bigint       NOT NULL AUTO_INCREMENT,
    `GroupId`          int          NULL COMMENT '所属分组（NULL=未分组）',
    `NodeId`           varchar(256) CHARACTER SET utf8mb4 NOT NULL COMMENT 'OPC UA NodeId',
    `Description`      varchar(256) CHARACTER SET utf8mb4 NULL COMMENT '节点描述/别名',
    `IsWritable`       tinyint(1)   NOT NULL DEFAULT 0 COMMENT '是否可写',
    `IsShowInRealtime` tinyint(1)   NOT NULL DEFAULT 0 COMMENT '是否在控制页实时参数面板显示',
    `SortOrder`        int          NOT NULL DEFAULT 0 COMMENT '排序序号（升序显示）',
    `CreatedAt`        timestamp    NOT NULL DEFAULT CURRENT_TIMESTAMP,
    `UpdatedAt`        timestamp    NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT `PK_OpcNode` PRIMARY KEY (`Id`),
    UNIQUE KEY `UX_OpcNode_NodeId` (station_id, `NodeId`),
    KEY `IX_OpcNode_GroupId` (`GroupId`),
    CONSTRAINT `FK_OpcNode_OpcNodeGroup_GroupId` FOREIGN KEY (station_id, `GroupId`)
        REFERENCES `opc_node_group` (station_id, `Id`) ON DELETE RESTRICT
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='OPC 节点配置';
