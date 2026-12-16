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
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    username VARCHAR(64) NOT NULL,
    normalized_username VARCHAR(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
    display_name VARCHAR(128) NOT NULL,
    password_hash VARCHAR(512) NOT NULL,
    enabled TINYINT(1) NOT NULL,
    must_change_password TINYINT(1) NOT NULL,
    failed_attempts INT NOT NULL,
    locked_until_utc DATETIME(6) NULL,
    session_version BIGINT NOT NULL,
    revision BIGINT NOT NULL,
    UNIQUE KEY IX_WorkstationUser_NormalizedUsername (normalized_username)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS workstation_account_guard (
    id INT NOT NULL PRIMARY KEY
) ENGINE=InnoDB;

INSERT IGNORE INTO workstation_account_guard (id) VALUES (1);

CREATE TABLE IF NOT EXISTS user_station_role (
    user_id BIGINT NOT NULL,
    station_id BIGINT NOT NULL,
    role_id INT NOT NULL,
    PRIMARY KEY(user_id, station_id),
    FOREIGN KEY (user_id) REFERENCES workstation_user(id),
    FOREIGN KEY (station_id) REFERENCES station(id)
);
CREATE TABLE IF NOT EXISTS opc_server (
    station_id BIGINT PRIMARY KEY,
    ip_address VARCHAR(255) NOT NULL DEFAULT '192.168.95.182',
    port INT NOT NULL DEFAULT 4840,
    reconnect_interval_ms INT NOT NULL DEFAULT 1000,
    max_reconnect_interval_ms INT NOT NULL DEFAULT 30000,
    session_timeout_ms INT NOT NULL DEFAULT 30000,
    keep_alive_interval_ms INT NOT NULL DEFAULT 5000,
    security_policy VARCHAR(128) NOT NULL DEFAULT 'None',
    auto_connect BOOLEAN NOT NULL DEFAULT FALSE,
    publishing_interval_ms INT NOT NULL DEFAULT 1000,
    sampling_interval_ms INT NOT NULL DEFAULT 500,
    notify_throttle_ms INT NOT NULL DEFAULT 200,
    accept_untrusted_certificates BOOLEAN NOT NULL DEFAULT FALSE,
    FOREIGN KEY (station_id) REFERENCES station(id)
);

INSERT INTO opc_server(station_id) SELECT id FROM station
ON DUPLICATE KEY UPDATE opc_server.station_id=opc_server.station_id;
