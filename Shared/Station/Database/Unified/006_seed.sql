-- Use the workstation_account_guard lock shared by administrator creation and changes.
START TRANSACTION;
SELECT id FROM workstation_account_guard WHERE id = 1 FOR UPDATE;
INSERT INTO workstation_user
    (username, normalized_username, display_name, password_hash, enabled, must_change_password,
     failed_attempts, locked_until_utc, session_version, revision)
SELECT 'admin', 'ADMIN', 'admin', 'AQAAAAIAAYagAAAAEPbBUuz7rRnNWDMPg4863TAmo7poiFbgekcNZzWk2dYdU2qbDnhco21ESPFieoqNVA==', 1, 1, 0, NULL, 1, 1
FROM workstation_account_guard
WHERE id = 1 AND NOT EXISTS (SELECT 1 FROM workstation_user);
SET @seeded_admin = IF(ROW_COUNT() = 1, LAST_INSERT_ID(), NULL);
INSERT INTO user_station_role(user_id, station_id, role_id)
SELECT @seeded_admin, id, 1 FROM station WHERE enabled AND @seeded_admin IS NOT NULL;
COMMIT;
