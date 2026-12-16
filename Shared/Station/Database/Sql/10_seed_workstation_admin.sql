-- Use the workstation_account_guard lock shared by administrator creation and changes.
START TRANSACTION;
SELECT Id FROM workstation_account_guard WHERE Id = 1 FOR UPDATE;
INSERT INTO workstation_user
    (Username, NormalizedUsername, DisplayName, PasswordHash, `Role`, Enabled, MustChangePassword,
     FailedAttempts, LockedUntilUtc, SessionVersion, Revision)
SELECT 'admin', 'ADMIN', 'admin', 'AQAAAAIAAYagAAAAEPbBUuz7rRnNWDMPg4863TAmo7poiFbgekcNZzWk2dYdU2qbDnhco21ESPFieoqNVA==', 1, 1, 1, 0, NULL, 1, 1
FROM workstation_account_guard
WHERE Id = 1 AND NOT EXISTS (SELECT 1 FROM workstation_user);
COMMIT;
