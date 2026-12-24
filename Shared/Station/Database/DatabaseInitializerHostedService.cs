using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MySqlConnector;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Station.Database;

public sealed class DatabaseInitializerHostedService(IConfiguration configuration, StationOptions station,
    ILogger<DatabaseInitializerHostedService> logger) : IHostedService
{
    public const string AutoInitializeConfigKey = "Database:AutoInitialize";
    public static bool IsAutoInitializeEnabled(IConfiguration config, ILogger? logger = null) =>
        !bool.TryParse(config[AutoInitializeConfigKey], out var enabled) || enabled;

    public async Task StartAsync(CancellationToken ct)
    {
        var connection = station.EnvironmentInfo.Validate(configuration.GetConnectionString("Default"));
        await UnifiedDatabase.OpenAsync(connection, IsAutoInitializeEnabled(configuration), true, ct);
        await using var db = new MySqlConnection(connection);
        await db.OpenAsync(ct);
        await using var command = db.CreateCommand();
        command.CommandText = """
            SELECT s.id, s.production_line_id, s.process_code, l.line_code FROM station s
            JOIN production_line l ON l.id=s.production_line_id
            WHERE s.station_code=@code AND s.enabled AND l.enabled
            """;
        command.Parameters.AddWithValue("@code", station.Code);
        await using var row = await command.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct)) throw new InvalidOperationException($"工站 {station.Code} 未配置或已禁用。");
        station.LineCode = row.GetString(3);
        station.Id = row.GetInt64(0);
        station.LineId = row.GetInt64(1);
        station.ProcessCode = row.GetInt32(2);
        logger.LogInformation("工站 {Station} 已连接 {Database}", station.Code, station.EnvironmentInfo.Database);
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}

public static class UnifiedDatabase
{
    // An optional migration already deployed in Dcw_Dev. This client never installs it.
    private const string PendingWallEdit = "pending_wall_edit_1";
    private const string PendingWallEditChecksum = "E8593A56540CBA6E3E7C61961930332E4ECF60535C42FFE40950F211CD6E2FAF";

    internal static void ValidatePendingWallEdit(string database, int version, string checksum, bool succeeded)
    {
        if (database != "Dcw_Dev" || version != 1 || !succeeded ||
            !string.Equals(checksum, PendingWallEditChecksum, StringComparison.Ordinal))
            throw new InvalidOperationException($"{database} 的 {PendingWallEdit} 版本、校验和或执行状态不兼容。");
    }

    internal static void ValidateMigrationManifest(string database, IEnumerable<string> scripts,
        IEnumerable<string> recordedModules)
    {
        var supported = new HashSet<string>(StringComparer.Ordinal)
        {
            TaskRevisionUpgrade.Name, TaskRevisionUpgrade.MomModels, "legacy_data", "column_upgrade"
        };
        foreach (var script in scripts)
        {
            supported.Add(script);
            supported.Add("v2." + script);
        }

        var unknown = recordedModules.Where(module => !supported.Contains(module))
            .Distinct(StringComparer.Ordinal).OrderBy(module => module, StringComparer.Ordinal).ToArray();
        if (unknown.Length != 0)
            throw new InvalidOperationException(
                $"数据库结构版本高于客户端：{database}。\n" +
                $"不支持的迁移模块：{string.Join(", ", unknown)}。\n" +
                "请使用包含对应迁移的客户端，不要删除迁移历史。");
    }

    public static async Task OpenAsync(string connection, bool initialize, bool seedAdmin, CancellationToken ct)
    {
        var settings = new MySqlConnectionStringBuilder(connection);
        var database = settings.Database;
        if (database is not ("Dcw_Dev" or "Dcw_Test" or "Dcw_Pro")) throw new ArgumentException("未知目标数据库");
        settings.Database = "";
        settings.Pooling = false;
        settings.AllowUserVariables = true;
        await using var server = new MySqlConnection(settings.ConnectionString);
        await server.OpenAsync(ct);
        async Task<object?> Execute(string sql, params (string Key, object Value)[] parameters)
        {
            await using var cmd = new MySqlCommand(sql, server) { CommandTimeout = 120 };
            foreach (var item in parameters) cmd.Parameters.AddWithValue(item.Key, item.Value);
            return await cmd.ExecuteScalarAsync(ct);
        }
        if (Convert.ToInt32(await Execute("SELECT GET_LOCK(@lock,60)", ("@lock", $"xBraceWall:{database}"))) != 1)
            throw new TimeoutException("等待数据库初始化锁超时。");
        if (initialize && Convert.ToInt32(await Execute("SELECT COUNT(*) FROM information_schema.schemata WHERE schema_name=@db", ("@db", database))) == 0)
            await Execute($"CREATE DATABASE {database} CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci");
        await server.ChangeDatabaseAsync(database, ct);
        if (initialize)
        {
            var hasHistory = Convert.ToInt32(await Execute("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE() AND table_name='schema_migration_history'"));
            if (hasHistory == 0 && Convert.ToInt32(await Execute("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE()")) != 0)
                throw new InvalidOperationException("目标库已有未登记版本的表，请先核对迁移基线。");
            if (hasHistory == 0)
                await Execute("""
                    CREATE TABLE IF NOT EXISTS schema_migration_history (
                        module_name VARCHAR(80) PRIMARY KEY, version INT NOT NULL,
                        checksum CHAR(64) NOT NULL, executed_at DATETIME(6) NOT NULL,
                        succeeded BOOLEAN NOT NULL)
                    """);
        }
        var assembly = typeof(UnifiedDatabase).Assembly;
        var scripts = assembly.GetManifestResourceNames().Where(n => n.StartsWith("Unified.")).Order().ToArray();
        var recordedModules = new List<string>();
        var hasPendingWallEdit = false;
        await using (var manifest = new MySqlCommand("SELECT module_name, version, checksum, succeeded FROM schema_migration_history",server))
        await using (var rows = await manifest.ExecuteReaderAsync(ct))
            while (await rows.ReadAsync(ct))
<<<<<<< HEAD
            {
                var module = rows.GetString(0);
                if (module == PendingWallEdit)
                {
                    ValidatePendingWallEdit(database, rows.GetInt32(1), rows.GetString(2), rows.GetBoolean(3));
                    hasPendingWallEdit = true;
                }
                else recordedModules.Add(module);
            }
        ValidateMigrationManifest(database, scripts, recordedModules);
        if (hasPendingWallEdit)
        {
            // Validate this external schema without installing or replaying migrations on it.
            initialize = false;
            var matchingColumns = await Execute("""
                SELECT COUNT(*) FROM information_schema.columns
                WHERE table_schema = DATABASE() AND is_nullable = 'NO' AND column_default = '0'
                  AND ((table_name = 'cnc_wall' AND column_name = 'design_edit_number' AND column_type = 'bigint')
                    OR (table_name = 'wall_version' AND column_name = 'needs_slice_generation' AND column_type = 'tinyint(1)'))
                """);
            if (Convert.ToInt32(matchingColumns) != 2)
                throw new InvalidOperationException($"{database} 的 {PendingWallEdit} 字段不兼容，请核对 cnc_wall.design_edit_number 和 wall_version.needs_slice_generation。");
        }
=======
                if (rows.GetString(0) is not (TaskRevisionUpgrade.Name or TaskRevisionUpgrade.MomModels or TaskRevisionUpgrade.PendingWallEdit or "legacy_data" or "column_upgrade") && !scripts.Contains(rows.GetString(0)) && !scripts.Any(n => "v2."+n == rows.GetString(0)))
                    throw new InvalidOperationException("数据库结构版本高于客户端。");
>>>>>>> e389b1812084cfa60f9342959f272280d30c8227
        foreach (var script in scripts)
        {
            foreach (var legacy in new[] { true, false })
            {
                var resource = legacy ? script.Replace("Unified.","V1.") : script;
                using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
                var sql = (await reader.ReadToEndAsync(ct)).Replace("\r\n", "\n");
                var existing = await Execute("SELECT checksum FROM schema_migration_history WHERE module_name=@name", ("@name", legacy ? script : "v2."+script));
                var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sql)));
                if (existing != null && !Equals(existing, hash)) throw new InvalidOperationException($"结构版本不兼容 {resource}");
            }
        }
        if (Convert.ToInt32(await Execute("SELECT COUNT(*) FROM schema_migration_history WHERE version<>1")) != 0)
            throw new InvalidOperationException("数据库版本不兼容。");
        // Check the complete version manifest before running any DDL.
        if (Convert.ToInt32(await Execute("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE() AND table_name='schema_info'")) > 0)
        {
            var version = await Execute("SELECT Version FROM schema_info WHERE Id=1");
            if (version != null && Convert.ToInt32(version) != 1) throw new InvalidOperationException("生产模型结构版本不兼容。");
        }
        var legacyCount = Convert.ToInt32(await Execute("SELECT COUNT(*) FROM schema_migration_history WHERE module_name LIKE 'Unified.%'"));
        if (legacyCount > 0 && Convert.ToInt32(await Execute("SELECT COUNT(*) FROM schema_migration_history WHERE module_name='column_upgrade' AND succeeded")) == 0)
        {
            if (!initialize) throw new InvalidOperationException("旧库需要升级为 snake_case 列名。");
            await ColumnUpgrade.RunAsync(server,ct);
            await Execute("INSERT INTO schema_migration_history VALUES ('column_upgrade',1,SHA2('column_upgrade_v1',256),UTC_TIMESTAMP(6),1)");
        }
        var columns = new Dictionary<string,HashSet<string>>(StringComparer.Ordinal);
        await using (var catalog = new MySqlCommand("SELECT table_name,column_name FROM information_schema.columns WHERE table_schema=DATABASE()",server))
        await using (var rows = await catalog.ExecuteReaderAsync(ct))
            while (await rows.ReadAsync(ct))
            {
                var table = rows.GetString(0);
                if (!columns.TryGetValue(table, out var names)) columns[table] = names = new(StringComparer.Ordinal);
                names.Add(rows.GetString(1));
            }
        foreach (var script in scripts)
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(script)!);
            var sql = (await reader.ReadToEndAsync(ct)).Replace("\r\n", "\n");
            foreach (Match definition in Regex.Matches(sql,
                @"(?ims)^CREATE TABLE IF NOT EXISTS `?(?<table>[a-z_]+)`? \((?<body>.*?)^\)"))
            {
                if (!columns.TryGetValue(definition.Groups["table"].Value, out var names)) continue;
                foreach (Match column in Regex.Matches(definition.Groups["body"].Value,
                    @"(?im)^\s*`?(?<name>[a-z_][a-z0-9_]*)`?\s+(?:bigint|int|tinyint|smallint|varchar|char|text|mediumtext|longtext|datetime|timestamp|decimal|double|json|boolean|float)\b"))
                    if (!names.Contains(column.Groups["name"].Value))
                        throw new InvalidOperationException($"表 {definition.Groups["table"]} 缺少列 {column.Groups["name"]}，请核对数据库版本。");
            }
        }
        foreach (var script in scripts)
        {
            if (!seedAdmin && script.EndsWith("_seed.sql")) continue;
            using var reader = new StreamReader(assembly.GetManifestResourceStream(script)!);
            var sql = (await reader.ReadToEndAsync(ct)).Replace("\r\n", "\n");
            var recorded = Convert.ToInt32(await Execute("SELECT COUNT(*) FROM schema_migration_history WHERE module_name=@name AND succeeded", ("@name", "v2."+script))) == 1;
            var missing = false;
            foreach (Match match in Regex.Matches(sql, @"CREATE TABLE IF NOT EXISTS `?(?<table>[a-z][a-z_]+)`? \("))
                missing |= Convert.ToInt32(await Execute("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE() AND table_name=@name", ("@name", match.Groups["table"].Value))) == 0;
            if (recorded && !missing) continue;
            if (!initialize) throw new InvalidOperationException($"缺少数据库结构或版本 {script}");
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sql)));
            await Execute("INSERT INTO schema_migration_history VALUES (@name,1,@hash,UTC_TIMESTAMP(6),0) ON DUPLICATE KEY UPDATE succeeded=0",
                ("@name", "v2."+script), ("@hash", hash));
            await Execute(sql);
            await Execute("UPDATE schema_migration_history SET succeeded=1,executed_at=UTC_TIMESTAMP(6) WHERE module_name=@name", ("@name", "v2."+script));
        }
        await TaskRevisionUpgrade.RunAsync(server, initialize, ct);
        await TaskRevisionUpgrade.RunAsync(server, initialize, ct, TaskRevisionUpgrade.MomModels);
        await TaskRevisionUpgrade.RunAsync(server, initialize, ct, TaskRevisionUpgrade.PendingWallEdit);
    }
}
