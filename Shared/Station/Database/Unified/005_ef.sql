CREATE TABLE IF NOT EXISTS `ef_migrations_history` (
    `migration_id`    varchar(150) NOT NULL,
    `product_version` varchar(32)  NOT NULL,
    CONSTRAINT `PK___EFMigrationsHistory` PRIMARY KEY (`migration_id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

INSERT IGNORE INTO `ef_migrations_history` (`migration_id`, `product_version`) VALUES
    ('20260519083754_AddDataCheckSupport',  '8.0.10'),
    ('20260713022100_AddPlcInstructionSide', '8.0.10'),
    ('20260727022215_AddPerformanceIndexes', '8.0.10');

SELECT `migration_id`, `product_version`
FROM `ef_migrations_history`
ORDER BY `migration_id`;
