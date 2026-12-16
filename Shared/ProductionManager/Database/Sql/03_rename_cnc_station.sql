-- Run in a dedicated MySQL batch session without --force after backup and shutdown.
USE `AACWallProduction`;
START TRANSACTION;

-- Exact byte comparisons also exclude case variants on case-insensitive databases.
SELECT 'process_task' AS SourceTable, COUNT(*) AS LegacyRows
FROM `process_task` WHERE HEX(`StationName`) = HEX('CncWallStation')
UNION ALL
SELECT 'import_batch', COUNT(*) FROM `import_batch` WHERE HEX(`StationName`) = HEX('CncWallStation');

UPDATE `process_task` SET `StationName` = 'CncStation'
WHERE HEX(`StationName`) = HEX('CncWallStation');
UPDATE `import_batch` SET `StationName` = 'CncStation'
WHERE HEX(`StationName`) = HEX('CncWallStation');

SELECT 'process_task' AS SourceTable, COUNT(*) AS RemainingLegacyRows
FROM `process_task` WHERE HEX(`StationName`) = HEX('CncWallStation')
UNION ALL
SELECT 'import_batch', COUNT(*) FROM `import_batch` WHERE HEX(`StationName`) = HEX('CncWallStation');
COMMIT;
