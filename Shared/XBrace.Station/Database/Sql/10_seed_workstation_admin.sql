-- Use the WorkstationAccountGuard lock shared by administrator creation and changes.
START TRANSACTION;
SELECT Id FROM WorkstationAccountGuard WHERE Id = 1 FOR UPDATE;
INSERT INTO WorkstationUser
    (Username, NormalizedUsername, DisplayName, PasswordHash, `Role`, Enabled, MustChangePassword,
     FailedAttempts, LockedUntilUtc, SessionVersion, Revision)
SELECT 'admin', 'ADMIN', 'admin', 'AQAAAAIAAYagAAAAEDOHlvZEu8YE5tCe2DOS3iHlWH051GTF5uXq0hF9+lBeZ6BDc1mYStguhjP6knlGWA==', 1, 1, 1, 0, NULL, 1, 1
FROM WorkstationAccountGuard
WHERE Id = 1 AND NOT EXISTS (SELECT 1 FROM WorkstationUser);
COMMIT;
