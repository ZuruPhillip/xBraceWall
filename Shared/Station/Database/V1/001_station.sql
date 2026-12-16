CREATE TABLE IF NOT EXISTS production_line (
    id BIGINT PRIMARY KEY AUTO_INCREMENT,
    line_code VARCHAR(64) NOT NULL UNIQUE,
    line_name VARCHAR(128) NOT NULL,
    enabled BOOLEAN NOT NULL DEFAULT TRUE
);
CREATE TABLE IF NOT EXISTS station (
    id BIGINT PRIMARY KEY AUTO_INCREMENT,
    production_line_id BIGINT NOT NULL,
    station_code VARCHAR(64) NOT NULL UNIQUE,
    station_name VARCHAR(128) NOT NULL,
    process_code INT NOT NULL,
    enabled BOOLEAN NOT NULL DEFAULT TRUE,
    FOREIGN KEY (production_line_id) REFERENCES production_line(id)
);
INSERT INTO production_line(line_code,line_name) VALUES ('LINE_01','生产线 1')
ON DUPLICATE KEY UPDATE id=id;
INSERT INTO station(production_line_id,station_code,station_name,process_code,enabled)
SELECT l.id, s.code, s.name, s.process, s.active FROM production_line l
CROSS JOIN (SELECT 'CNC_01' code, 'CNC 加工工站' name, 7 process, 1 active
    UNION ALL SELECT 'SPLICE_01', '拼接工站', 5, 1
    UNION ALL SELECT 'GLUE_01', '涂胶工站', 8, 0) s
WHERE l.line_code='LINE_01'
ON DUPLICATE KEY UPDATE station.id=station.id;
CREATE TABLE IF NOT EXISTS workstation_user (
    Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    Username VARCHAR(64) NOT NULL,
    NormalizedUsername VARCHAR(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
    DisplayName VARCHAR(128) NOT NULL,
    PasswordHash VARCHAR(512) NOT NULL,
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

CREATE TABLE IF NOT EXISTS user_station_role (
    user_id BIGINT NOT NULL,
    station_id BIGINT NOT NULL,
    role_id INT NOT NULL,
    PRIMARY KEY(user_id, station_id),
    FOREIGN KEY (user_id) REFERENCES workstation_user(Id),
    FOREIGN KEY (station_id) REFERENCES station(id)
);
CREATE TABLE IF NOT EXISTS opc_server (
    station_id BIGINT PRIMARY KEY,
    config_json JSON NOT NULL,
    FOREIGN KEY (station_id) REFERENCES station(id)
);
