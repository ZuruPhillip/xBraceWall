CREATE TABLE IF NOT EXISTS workstation_user (
    Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    Username VARCHAR(64) NOT NULL,
    NormalizedUsername VARCHAR(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
    DisplayName VARCHAR(128) NOT NULL,
    PasswordHash VARCHAR(512) NOT NULL,
    `Role` INT NOT NULL,
    Enabled TINYINT(1) NOT NULL,
    MustChangePassword TINYINT(1) NOT NULL,
    FailedAttempts INT NOT NULL,
    LockedUntilUtc DATETIME(6) NULL,
    SessionVersion BIGINT NOT NULL,
    Revision BIGINT NOT NULL,
    UNIQUE KEY IX_WorkstationUser_NormalizedUsername (NormalizedUsername)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS workstation_account_guard (
    Id INT NOT NULL PRIMARY KEY
) ENGINE=InnoDB;

INSERT IGNORE INTO workstation_account_guard (Id) VALUES (1);
