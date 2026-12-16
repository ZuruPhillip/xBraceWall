using CncStation.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Station.Database;

namespace CncStation.Services.Application;

public sealed class CncStationSchema(IDbContextFactory<AppDbContext> factory, ILogger<CncStationSchema> logger) : IStationSchema
{
    public async Task EnsureCompatibilityAsync(CancellationToken cancellationToken)
    {
        try
        {
            await EnsureWallSourceTypeColumnAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex,
                "无法升级本地 Wall 表，请核对数据库权限并执行 07 和 10 升级脚本。");
        }
    }

    /// <summary>
    /// 确保 Wall 表存在 SourceType 列（0=自动导入，1=手动创建）。
    /// 说明：统一使用 COUNT(*) 标量查询（列名必须为 Value），避免字符串结果集映射差异。
    /// </summary>
    private async Task EnsureWallSourceTypeColumnAsync(CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);

        // 表不存在（全新库且未执行 EnsureCreated）时直接跳过
        var wallTableCount = db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS Value FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'wall'"
        ).AsEnumerable().FirstOrDefault();

        if (wallTableCount == 0)
            return;

        var columns = db.Database.SqlQueryRaw<string>(
            "SELECT COLUMN_NAME AS Value FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'wall'"
        ).AsEnumerable().ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!columns.Contains("CentralWallId"))
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE wall ADD COLUMN CentralWallId BIGINT NULL", cancellationToken);
        if (!columns.Contains("CentralVersionId"))
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE wall ADD COLUMN CentralVersionId BIGINT NULL", cancellationToken);
        var hasIndex = await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS Value FROM INFORMATION_SCHEMA.STATISTICS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'wall' AND INDEX_NAME = 'UX_Wall_CentralWallId'"
        ).SingleAsync(cancellationToken);
        if (hasIndex == 0)
            await db.Database.ExecuteSqlRawAsync("CREATE UNIQUE INDEX UX_Wall_CentralWallId ON wall (CentralWallId)", cancellationToken);

        var columnCount = db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS Value FROM INFORMATION_SCHEMA.COLUMNS " +
            "WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'wall' AND COLUMN_NAME = 'SourceType'"
        ).AsEnumerable().FirstOrDefault();

        if (columnCount > 0)
            return;

        await db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE wall ADD COLUMN SourceType TINYINT NOT NULL DEFAULT 0",
            cancellationToken);

        logger.LogInformation("Wall 表已补充 SourceType 列（数据来源：0=自动导入，1=手动创建）");
    }


    public async Task CreateOrUpgradeAsync(CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await EnsureCompatibilityAsync(cancellationToken);

        // ===== PlcInstruction =====
        await db.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS plc_instruction (
                Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
                WallId BIGINT NOT NULL,
                T INT NOT NULL,
                F INT NOT NULL,
                D INT NOT NULL,
                Side INT NOT NULL DEFAULT 0,
                X0 FLOAT NOT NULL,
                Y0 FLOAT NOT NULL,
                Z0 FLOAT NOT NULL,
                X1 FLOAT NOT NULL,
                Y1 FLOAT NOT NULL,
                Z1 FLOAT NOT NULL,
                SortOrder INT NOT NULL,
                HandlerName VARCHAR(64) NOT NULL,
                FeatureName VARCHAR(64) NOT NULL,
                Description VARCHAR(128) NOT NULL DEFAULT '',
                UpdatedBy VARCHAR(64) NULL,
                UpdatedAt TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
                INDEX IX_PlcInstruction_WallId (WallId),
                INDEX IX_PlcInstruction_WallId_SortOrder (WallId, SortOrder),
                INDEX IX_PlcInstruction_WallId_Side (WallId, Side),
                CONSTRAINT FK_PlcInstruction_Wall FOREIGN KEY (WallId) REFERENCES wall(Id) ON DELETE CASCADE
            );", cancellationToken);

        // ===== PlcInstruction 升级：为已存在的表补 Side 列 =====
        var plcSideColumnCount = db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS Value FROM INFORMATION_SCHEMA.COLUMNS " +
            "WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'plc_instruction' AND COLUMN_NAME = 'Side'"
        ).AsEnumerable().FirstOrDefault();

        if (plcSideColumnCount == 0)
        {
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE plc_instruction ADD COLUMN Side INT NOT NULL DEFAULT 0",
                cancellationToken);
        }

        // ===== PlcInstruction 升级：为已存在的表补 Description 列（来源特征描述）=====
        var plcDescriptionColumnCount = db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS Value FROM INFORMATION_SCHEMA.COLUMNS " +
            "WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'plc_instruction' AND COLUMN_NAME = 'Description'"
        ).AsEnumerable().FirstOrDefault();

        if (plcDescriptionColumnCount == 0)
        {
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE plc_instruction ADD COLUMN Description VARCHAR(128) NOT NULL DEFAULT ''",
                cancellationToken);
        }

        // 检查并补建 WallId+Side 索引
        var plcSideIndexExists = db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS Value FROM INFORMATION_SCHEMA.STATISTICS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'plc_instruction' AND INDEX_NAME = 'IX_PlcInstruction_WallId_Side'"
        ).AsEnumerable().FirstOrDefault();

        if (plcSideIndexExists == 0)
        {
            await db.Database.ExecuteSqlRawAsync(
                "CREATE INDEX IX_PlcInstruction_WallId_Side ON plc_instruction (WallId, Side)",
                cancellationToken);
        }

        // ===== Opc =====
        await db.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS opc (
                Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
                WallId BIGINT NOT NULL,
                GroupId VARCHAR(64) NOT NULL,
                NodeId VARCHAR(256) NOT NULL,
                Value VARCHAR(128) NOT NULL,
                CreatedAt TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
                INDEX IX_Opc_GroupId (GroupId),
                INDEX IX_Opc_WallId (WallId)
            );", cancellationToken);

        // ===== MachiningException =====
        await db.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS machining_exception (
                Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
                WallId BIGINT NOT NULL,
                ExceptionType INT NOT NULL,
                CustomType VARCHAR(128) NULL,
                Description MEDIUMTEXT NOT NULL,
                PhotoPaths TEXT NULL,
                Registrant VARCHAR(64) NOT NULL,
                CreatedAt TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
                OccurredAt DATETIME NULL,
                FrequencyCount INT NOT NULL DEFAULT 1,
                IsResolved TINYINT(1) NOT NULL DEFAULT 0,
                RepairMethod VARCHAR(512) NULL,
                Resolver VARCHAR(64) NULL,
                RepairDuration DECIMAL(10,2) NULL,
                CompletionTime DATETIME NULL,
                ImprovementSuggestion TEXT NULL,
                Remarks TEXT NULL,
                INDEX IX_MachiningException_WallId (WallId),
                CONSTRAINT FK_MachiningException_Wall FOREIGN KEY (WallId) REFERENCES wall(Id) ON DELETE CASCADE
            );", cancellationToken);

        // ===== MachiningException 升级：先查已有列，仅补缺失列 =====
        var existingColumns = db.Database.SqlQueryRaw<string>(
            "SELECT COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'machining_exception'"
        ).ToHashSet();

        if (existingColumns.Contains("Operator") && !existingColumns.Contains("Registrant"))
        {
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE machining_exception CHANGE COLUMN Operator Registrant VARCHAR(64) NOT NULL",
                cancellationToken);
        }

        var columnsToAdd = new[]
        {
            ("OccurredAt", "ALTER TABLE machining_exception ADD COLUMN OccurredAt DATETIME NULL"),
            ("FrequencyCount", "ALTER TABLE machining_exception ADD COLUMN FrequencyCount INT NOT NULL DEFAULT 1"),
            ("RepairMethod", "ALTER TABLE machining_exception ADD COLUMN RepairMethod VARCHAR(512) NULL"),
            ("Resolver", "ALTER TABLE machining_exception ADD COLUMN Resolver VARCHAR(64) NULL"),
            ("RepairDuration", "ALTER TABLE machining_exception ADD COLUMN RepairDuration DECIMAL(10,2) NULL"),
            ("CompletionTime", "ALTER TABLE machining_exception ADD COLUMN CompletionTime DATETIME NULL"),
            ("ImprovementSuggestion", "ALTER TABLE machining_exception ADD COLUMN ImprovementSuggestion TEXT NULL"),
            ("Remarks", "ALTER TABLE machining_exception ADD COLUMN Remarks TEXT NULL"),
        };

        foreach (var (columnName, sql) in columnsToAdd)
        {
            if (!existingColumns.Contains(columnName))
                await db.Database.ExecuteSqlRawAsync(sql, cancellationToken);
        }

        // ===== MachiningRecord =====
        await db.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS machining_record (
                Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
                WallId BIGINT NOT NULL,
                Operator VARCHAR(64) NOT NULL,
                StartTime TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
                EndTime TIMESTAMP NULL,
                TotalDurationSeconds BIGINT NULL,
                Status INT NOT NULL,
                INDEX IX_MachiningRecord_WallId (WallId),
                CONSTRAINT FK_MachiningRecord_Wall FOREIGN KEY (WallId) REFERENCES wall(Id) ON DELETE CASCADE
            );", cancellationToken);
    }
}
