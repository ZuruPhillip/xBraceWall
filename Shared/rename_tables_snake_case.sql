-- MySQL 8. Select one existing workstation or production schema per invocation.
-- Stop writers, back up the schema, and use a dedicated session without --force.
-- One atomic RENAME TABLE for InnoDB. A conflicting destination aborts the whole rename.
SELECT DATABASE() AS target_schema, @@lower_case_table_names AS name_mode;
SET SESSION group_concat_max_len = 16384;
SELECT GROUP_CONCAT(CONCAT('`', t.TABLE_NAME, '` TO `', m.new_name, '`')
                    ORDER BY m.old_name SEPARATOR ', ')
INTO @moves
FROM information_schema.TABLES AS t
JOIN (
    SELECT 'Project' AS old_name, 'project' AS new_name
    UNION ALL SELECT 'Wall' AS old_name, 'wall' AS new_name
    UNION ALL SELECT 'DataCheckRecord' AS old_name, 'data_check_record' AS new_name
    UNION ALL SELECT 'ValidationError' AS old_name, 'validation_error' AS new_name
    UNION ALL SELECT 'PlcInstruction' AS old_name, 'plc_instruction' AS new_name
    UNION ALL SELECT 'Opc' AS old_name, 'opc' AS new_name
    UNION ALL SELECT 'MachiningException' AS old_name, 'machining_exception' AS new_name
    UNION ALL SELECT 'MachiningRecord' AS old_name, 'machining_record' AS new_name
    UNION ALL SELECT 'OpcNodeGroup' AS old_name, 'opc_node_group' AS new_name
    UNION ALL SELECT 'OpcNode' AS old_name, 'opc_node' AS new_name
    UNION ALL SELECT 'WorkstationUser' AS old_name, 'workstation_user' AS new_name
    UNION ALL SELECT 'WorkstationAccountGuard' AS old_name, 'workstation_account_guard' AS new_name
    UNION ALL SELECT '__EFMigrationsHistory' AS old_name, 'ef_migrations_history' AS new_name
    UNION ALL SELECT 'ImportBatch' AS old_name, 'import_batch' AS new_name
    UNION ALL SELECT 'WallVersion' AS old_name, 'wall_version' AS new_name
    UNION ALL SELECT 'WallSlice' AS old_name, 'wall_slice' AS new_name
    UNION ALL SELECT 'MouldBatch' AS old_name, 'mould_batch' AS new_name
    UNION ALL SELECT 'MouldBatchSlice' AS old_name, 'mould_batch_slice' AS new_name
    UNION ALL SELECT 'ProcessStep' AS old_name, 'process_step' AS new_name
    UNION ALL SELECT 'ProcessTask' AS old_name, 'process_task' AS new_name
    UNION ALL SELECT 'SchemaInfo' AS old_name, 'schema_info' AS new_name
) AS m ON BINARY t.TABLE_NAME IN (BINARY m.old_name, BINARY LOWER(m.old_name))
WHERE t.TABLE_SCHEMA = DATABASE() AND t.TABLE_TYPE = 'BASE TABLE'
  AND BINARY t.TABLE_NAME <> BINARY m.new_name;

SET @ddl = IF(@moves IS NULL, 'SELECT 0 AS tables_to_rename', CONCAT('RENAME TABLE ', @moves));
SELECT @ddl AS planned_statement;
PREPARE rename_tables FROM @ddl;
EXECUTE rename_tables;
DEALLOCATE PREPARE rename_tables;
