using System.IO;
using CncWallStation.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MySqlConnector;

namespace CncWallStation.Services.Application
{
    /// <summary>
    /// 数据库初始化：EnsureCreated + 手动补建/升级表结构。
    /// 说明：当前沿用 EnsureCreated + 手动 DDL 方案。建议后续迁移至 EF Core Migrations
    /// （用 db.Database.Migrate() 替代本类的全部手动 SQL）。
    /// 开关：appsettings.json → Database:AutoInitialize。
    ///   生产环境置为 false，跳过全部自动建表逻辑，库结构由 documents/sql 下的脚本负责；
    ///   缺省或值非法时按 true 处理，保持既有行为不变。
    /// </summary>
    public class DatabaseInitializerHostedService : IHostedService
    {
        /// <summary>控制是否在启动时自动建库建表的配置键。</summary>
        public const string AutoInitializeConfigKey = "Database:AutoInitialize";

        private readonly IDbContextFactory<AppDbContext> _dbFactory;
        private readonly IConfiguration _configuration;
        private readonly ILogger<DatabaseInitializerHostedService> _logger;

        /// <summary>
        /// 第 N 次失败后的等待时间（数组长度 + 1 即最大尝试次数）。
        /// 用途：MySQL 服务器若未开启 skip_name_resolve，会反查客户端 IP 的主机名；
        /// 反查首次超时（常见 15s，正好等于默认 Connect Timeout）时本次连接会以
        /// "Connect Timeout expired / Got timeout reading communication packets" 失败，
        /// 但服务器此时已缓存了解析结果，重试通常可立即连上，不应让整个应用启动失败。
        /// </summary>
        private static readonly TimeSpan[] RetryDelays =
        {
            TimeSpan.FromSeconds(2),
            TimeSpan.FromSeconds(5),
        };

        public DatabaseInitializerHostedService(
            IDbContextFactory<AppDbContext> dbFactory,
            IConfiguration configuration,
            ILogger<DatabaseInitializerHostedService> logger)
        {
            _dbFactory = dbFactory;
            _configuration = configuration;
            _logger = logger;
        }

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            if (!IsAutoInitializeEnabled(_configuration, _logger))
            {
                _logger.LogInformation(
                    "数据库自动初始化已禁用（{ConfigKey} = false），跳过建库/建表与升级脚本；" +
                    "库结构应由 documents/sql 下的脚本手工维护。",
                    AutoInitializeConfigKey);

                // 兼容性列与建表脚本无关：程序代码已依赖 Wall.SourceType，
                // 若库中没有该列，墙体查询会直接抛 Unknown column 错误。
                // 因此该步骤不随开关跳过（失败只告警，不阻断启动）。
                await TryEnsureCompatibilityColumnsAsync(cancellationToken);
                return;
            }

            _logger.LogInformation("开始初始化数据库...");

            await ExecuteWithRetryAsync(InitializeSchemaAsync, cancellationToken);

            _logger.LogInformation("数据库初始化完成");
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        /// <summary>
        /// 读取 <see cref="AutoInitializeConfigKey"/> 开关。
        /// 未配置或无法解析为布尔值时按 true 处理，避免历史部署因缺少配置项而行为突变。
        /// </summary>
        internal static bool IsAutoInitializeEnabled(IConfiguration configuration, ILogger? logger = null)
        {
            var raw = configuration[AutoInitializeConfigKey];
            if (string.IsNullOrWhiteSpace(raw))
            {
                return true;
            }

            if (bool.TryParse(raw.Trim(), out var enabled))
            {
                return enabled;
            }

            logger?.LogWarning("配置项 {ConfigKey} 的值无效，按 true 处理。", AutoInitializeConfigKey);
            return true;
        }

        /// <summary>
        /// 仅在“可恢复的连接类错误”上重试；一旦重试次数用尽，异常照常抛出，由上层提示启动失败。
        /// </summary>
        private async Task ExecuteWithRetryAsync(
            Func<CancellationToken, Task> operation,
            CancellationToken cancellationToken)
        {
            var maxAttempts = RetryDelays.Length + 1;

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    await operation(cancellationToken);
                    return;
                }
                catch (Exception ex) when (attempt < maxAttempts && IsRetriable(ex))
                {
                    var delay = RetryDelays[attempt - 1];
                    _logger.LogWarning(
                        "数据库初始化第 {Attempt}/{MaxAttempts} 次尝试失败，{DelaySeconds} 秒后重试。原因：{Reason}",
                        attempt, maxAttempts, delay.TotalSeconds, ex.Message);

                    await Task.Delay(delay, cancellationToken);
                }
            }
        }

        private static bool IsRetriable(Exception ex)
        {
            // 取消 / 关闭流程不重试
            if (ex is OperationCanceledException)
                return false;

            // 账号或库权限错误重试无意义，直接抛出
            if (ex is MySqlException
                {
                    ErrorCode: MySqlErrorCode.AccessDenied
                        or MySqlErrorCode.DatabaseAccessDenied
                        or MySqlErrorCode.UnknownDatabase
                })
            {
                return false;
            }

            // 连接超时、网络抖动、服务端临时拒绝（如连接数已满）等
            return ex is System.Data.Common.DbException or TimeoutException;
        }

        /// <summary>
        /// 程序代码依赖的「兼容性列」检查：无论 AutoInitialize 是否开启都必须执行。
        /// 失败只记录日志，不阻断应用启动（数据库不可用时由业务调用报错）。
        /// </summary>
        private async Task TryEnsureCompatibilityColumnsAsync(CancellationToken cancellationToken)
        {
            try
            {
                await EnsureWallSourceTypeColumnAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "检查/补充 Wall.SourceType 列失败，墙体相关查询可能报 Unknown column 'w.SourceType'。" +
                    "请手工执行：ALTER TABLE Wall ADD COLUMN SourceType TINYINT NOT NULL DEFAULT 0;");
            }
        }

        /// <summary>
        /// 确保 Wall 表存在 SourceType 列（0=自动导入，1=手动创建）。
        /// 说明：统一使用 COUNT(*) 标量查询（列名必须为 Value），避免字符串结果集映射差异。
        /// </summary>
        private async Task EnsureWallSourceTypeColumnAsync(CancellationToken cancellationToken)
        {
            await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

            // 表不存在（全新库且未执行 EnsureCreated）时直接跳过
            var wallTableCount = db.Database.SqlQueryRaw<int>(
                "SELECT COUNT(*) AS Value FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'Wall'"
            ).AsEnumerable().FirstOrDefault();

            if (wallTableCount == 0)
                return;

            var columnCount = db.Database.SqlQueryRaw<int>(
                "SELECT COUNT(*) AS Value FROM INFORMATION_SCHEMA.COLUMNS " +
                "WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'Wall' AND COLUMN_NAME = 'SourceType'"
            ).AsEnumerable().FirstOrDefault();

            if (columnCount > 0)
                return;

            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE Wall ADD COLUMN SourceType TINYINT NOT NULL DEFAULT 0",
                cancellationToken);

            _logger.LogInformation("Wall 表已补充 SourceType 列（数据来源：0=自动导入，1=手动创建）");
        }

        private async Task InitializeSchemaAsync(CancellationToken cancellationToken)
        {
            await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

            await db.Database.EnsureCreatedAsync(cancellationToken);

            using var accountSchema = typeof(DatabaseInitializerHostedService).Assembly
                .GetManifestResourceStream("WorkstationUsers.sql")
                ?? throw new InvalidOperationException("Workstation account schema is missing.");
            using var accountSchemaReader = new StreamReader(accountSchema);
            var accountSql = await accountSchemaReader.ReadToEndAsync(cancellationToken);
            foreach (var statement in accountSql.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                await db.Database.ExecuteSqlRawAsync(statement, cancellationToken);

            // ===== Wall 升级：为已存在的表补 SourceType 列（0=自动导入，1=手动创建）=====
            await TryEnsureCompatibilityColumnsAsync(cancellationToken);

            // ===== PlcInstruction =====
            await db.Database.ExecuteSqlRawAsync(@"
                CREATE TABLE IF NOT EXISTS PlcInstruction (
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
                    CONSTRAINT FK_PlcInstruction_Wall FOREIGN KEY (WallId) REFERENCES Wall(Id) ON DELETE CASCADE
                );", cancellationToken);

            // ===== PlcInstruction 升级：为已存在的表补 Side 列 =====
            var plcSideColumnCount = db.Database.SqlQueryRaw<int>(
                "SELECT COUNT(*) AS Value FROM INFORMATION_SCHEMA.COLUMNS " +
                "WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'PlcInstruction' AND COLUMN_NAME = 'Side'"
            ).AsEnumerable().FirstOrDefault();

            if (plcSideColumnCount == 0)
            {
                await db.Database.ExecuteSqlRawAsync(
                    "ALTER TABLE PlcInstruction ADD COLUMN Side INT NOT NULL DEFAULT 0",
                    cancellationToken);
            }

            // ===== PlcInstruction 升级：为已存在的表补 Description 列（来源特征描述）=====
            var plcDescriptionColumnCount = db.Database.SqlQueryRaw<int>(
                "SELECT COUNT(*) AS Value FROM INFORMATION_SCHEMA.COLUMNS " +
                "WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'PlcInstruction' AND COLUMN_NAME = 'Description'"
            ).AsEnumerable().FirstOrDefault();

            if (plcDescriptionColumnCount == 0)
            {
                await db.Database.ExecuteSqlRawAsync(
                    "ALTER TABLE PlcInstruction ADD COLUMN Description VARCHAR(128) NOT NULL DEFAULT ''",
                    cancellationToken);
            }

            // 检查并补建 WallId+Side 索引
            var plcSideIndexExists = db.Database.SqlQueryRaw<int>(
                "SELECT COUNT(*) AS Value FROM INFORMATION_SCHEMA.STATISTICS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'PlcInstruction' AND INDEX_NAME = 'IX_PlcInstruction_WallId_Side'"
            ).AsEnumerable().FirstOrDefault();

            if (plcSideIndexExists == 0)
            {
                await db.Database.ExecuteSqlRawAsync(
                    "CREATE INDEX IX_PlcInstruction_WallId_Side ON PlcInstruction (WallId, Side)",
                    cancellationToken);
            }

            // ===== Opc =====
            await db.Database.ExecuteSqlRawAsync(@"
                CREATE TABLE IF NOT EXISTS Opc (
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
                CREATE TABLE IF NOT EXISTS MachiningException (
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
                    CONSTRAINT FK_MachiningException_Wall FOREIGN KEY (WallId) REFERENCES Wall(Id) ON DELETE CASCADE
                );", cancellationToken);

            // ===== MachiningException 升级：先查已有列，仅补缺失列 =====
            var existingColumns = db.Database.SqlQueryRaw<string>(
                "SELECT COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'MachiningException'"
            ).ToHashSet();

            if (existingColumns.Contains("Operator") && !existingColumns.Contains("Registrant"))
            {
                await db.Database.ExecuteSqlRawAsync(
                    "ALTER TABLE MachiningException CHANGE COLUMN Operator Registrant VARCHAR(64) NOT NULL",
                    cancellationToken);
            }

            var columnsToAdd = new[]
            {
                ("OccurredAt", "ALTER TABLE MachiningException ADD COLUMN OccurredAt DATETIME NULL"),
                ("FrequencyCount", "ALTER TABLE MachiningException ADD COLUMN FrequencyCount INT NOT NULL DEFAULT 1"),
                ("RepairMethod", "ALTER TABLE MachiningException ADD COLUMN RepairMethod VARCHAR(512) NULL"),
                ("Resolver", "ALTER TABLE MachiningException ADD COLUMN Resolver VARCHAR(64) NULL"),
                ("RepairDuration", "ALTER TABLE MachiningException ADD COLUMN RepairDuration DECIMAL(10,2) NULL"),
                ("CompletionTime", "ALTER TABLE MachiningException ADD COLUMN CompletionTime DATETIME NULL"),
                ("ImprovementSuggestion", "ALTER TABLE MachiningException ADD COLUMN ImprovementSuggestion TEXT NULL"),
                ("Remarks", "ALTER TABLE MachiningException ADD COLUMN Remarks TEXT NULL"),
            };

            foreach (var (columnName, sql) in columnsToAdd)
            {
                if (!existingColumns.Contains(columnName))
                    await db.Database.ExecuteSqlRawAsync(sql, cancellationToken);
            }

            // ===== MachiningRecord =====
            await db.Database.ExecuteSqlRawAsync(@"
                CREATE TABLE IF NOT EXISTS MachiningRecord (
                    Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
                    WallId BIGINT NOT NULL,
                    Operator VARCHAR(64) NOT NULL,
                    StartTime TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    EndTime TIMESTAMP NULL,
                    TotalDurationSeconds BIGINT NULL,
                    Status INT NOT NULL,
                    INDEX IX_MachiningRecord_WallId (WallId),
                    CONSTRAINT FK_MachiningRecord_Wall FOREIGN KEY (WallId) REFERENCES Wall(Id) ON DELETE CASCADE
                );", cancellationToken);
            // ===== OpcNodeGroup / OpcNode（OPC 节点配置页）=====
            await db.Database.ExecuteSqlRawAsync(@"
                CREATE TABLE IF NOT EXISTS OpcNodeGroup (
                    Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
                    Name VARCHAR(64) NOT NULL,
                    Description VARCHAR(256) NULL,
                    SortOrder INT NOT NULL DEFAULT 0,
                    CreatedAt TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    UNIQUE KEY UX_OpcNodeGroup_Name (Name)
                );", cancellationToken);

            await db.Database.ExecuteSqlRawAsync(@"
                CREATE TABLE IF NOT EXISTS OpcNode (
                    Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
                    GroupId INT NULL,
                    NodeId VARCHAR(256) NOT NULL,
                    Description VARCHAR(256) NULL,
                    IsWritable TINYINT(1) NOT NULL DEFAULT 0,
                    IsShowInRealtime TINYINT(1) NOT NULL DEFAULT 0,
                    SortOrder INT NOT NULL DEFAULT 0,
                    CreatedAt TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    UpdatedAt TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    UNIQUE KEY UX_OpcNode_NodeId (NodeId),
                    KEY IX_OpcNode_GroupId (GroupId),
                    CONSTRAINT FK_OpcNode_OpcNodeGroup_GroupId
                        FOREIGN KEY (GroupId) REFERENCES OpcNodeGroup (Id) ON DELETE SET NULL
                );", cancellationToken);
        }
    }
}
