CREATE TABLE IF NOT EXISTS `ef_migrations_history` (
    `MigrationId`    varchar(150) NOT NULL,
    `ProductVersion` varchar(32)  NOT NULL,
    CONSTRAINT `PK___EFMigrationsHistory` PRIMARY KEY (`MigrationId`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

INSERT IGNORE INTO `ef_migrations_history` (`MigrationId`, `ProductVersion`) VALUES
    ('20260519083754_AddDataCheckSupport',  '8.0.10'),
    ('20260713022100_AddPlcInstructionSide', '8.0.10'),
    ('20260727022215_AddPerformanceIndexes', '8.0.10');

SELECT `MigrationId`, `ProductVersion`
FROM `ef_migrations_history`
ORDER BY `MigrationId`;
