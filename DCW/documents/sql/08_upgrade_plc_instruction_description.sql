-- ============================================================================
-- 升级脚本：plc_instruction 表补充「描述」列
-- 适用场景：已有数据库升级到 PLC 指令页面展示特征描述（表格 Z1 列之后）的版本
-- 说明：
--   1) 程序启动时会自动检查并补充该列（即使 Database:AutoInitialize = false），
--      若数据库账号没有 ALTER 权限，请手工执行本脚本。
--   2) 历史指令该列为空串，界面描述列显示为空，不影响既有指令数据。
--   3) 描述仅用于界面展示与草稿保存，不参与 CSV 导出与 OPC 下发。
-- ============================================================================

SET @col_exists = (
    SELECT COUNT(*)
    FROM INFORMATION_SCHEMA.COLUMNS
    WHERE TABLE_SCHEMA = DATABASE()
      AND TABLE_NAME = 'plc_instruction'
      AND COLUMN_NAME = 'Description'
);

SET @ddl = IF(@col_exists = 0,
    'ALTER TABLE `plc_instruction` ADD COLUMN `Description` VARCHAR(128) NOT NULL DEFAULT '''' COMMENT ''来源特征描述'' AFTER `FeatureName`',
    'SELECT ''plc_instruction.Description 已存在，跳过'' AS Result');

PREPARE stmt FROM @ddl;
EXECUTE stmt;
DEALLOCATE PREPARE stmt;
