-- ============================================================================
-- 升级脚本：Wall 表补充「数据来源」列
-- 适用场景：已有数据库升级到支持「手动创建」页面 / 墙体清单「数据来源」列的版本
-- 说明：
--   1) 程序启动时会自动检查并补充该列（即使 Database:AutoInitialize = false），
--      若数据库账号没有 ALTER 权限，请手工执行本脚本。
--   2) 历史数据默认 0（自动导入），「手动创建」页面保存的墙体写入 1。
-- ============================================================================

SET @col_exists = (
    SELECT COUNT(*)
    FROM INFORMATION_SCHEMA.COLUMNS
    WHERE TABLE_SCHEMA = DATABASE()
      AND TABLE_NAME = 'Wall'
      AND COLUMN_NAME = 'SourceType'
);

SET @ddl = IF(@col_exists = 0,
    'ALTER TABLE `Wall` ADD COLUMN `SourceType` TINYINT NOT NULL DEFAULT 0 COMMENT ''数据来源：0=自动导入，1=手动创建'' AFTER `AuditStatus`',
    'SELECT ''Wall.SourceType 已存在，跳过'' AS Result');

PREPARE stmt FROM @ddl;
EXECUTE stmt;
DEALLOCATE PREPARE stmt;
