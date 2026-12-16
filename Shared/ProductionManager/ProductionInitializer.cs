using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MySqlConnector;
using Station.Database;

namespace ProductionManager;

internal static class ProductionInitializer
{
    internal static async Task InitializeAsync(ProductionDbContext db, string connectionString,
        ILogger logger, CancellationToken ct)
    {
        var settings = new MySqlConnectionStringBuilder(connectionString);
        var database = settings.Database;
        if (string.IsNullOrWhiteSpace(database))
            throw new InvalidOperationException("ConnectionStrings:Production 必须指定中央库名。");

        // 正常启动只需要已有库的访问权限。仅在服务器明确报告缺库时尝试建库。
        var connection = db.Database.GetDbConnection();
        try
        {
            await connection.OpenAsync(ct);
        }
        catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.UnknownDatabase)
        {
            settings.Database = "";
            await using var server = new MySqlConnection(settings.ConnectionString);
            await server.OpenAsync(ct);
            var create = await ReadAsync("01_create_production_database.sql", ct);
            using var builder = new MySqlCommandBuilder();
            await using var command = server.CreateCommand();
            command.CommandText = create.Replace("`AACWallProduction`", builder.QuoteIdentifier(database));
            await command.ExecuteNonQueryAsync(ct);
            await connection.OpenAsync(ct);
        }

        var tables = await TableNameGuard.CheckAsync(db, ct);
        if (tables.Contains("workstation_user") || tables.Contains("plc_instruction"))
            throw new InvalidOperationException("中央库不能与工站业务库共用，请检查 ConnectionStrings:Production。");

        var version = tables.Contains("schema_info")
            ? await db.SchemaInfos.Where(s => s.Id == 1).Select(s => (int?)s.Version).SingleOrDefaultAsync(ct)
            : null;
        if (version != null && version != ProductionDbContext.SchemaVersion)
            return; // 由启动检查报告版本不兼容，禁止修改该库。

        if (version != null && db.Model.GetEntityTypes().All(e => tables.Contains(e.GetTableName()!)))
        {
            var codes = await db.ProcessSteps.Select(s => s.Code).ToListAsync(ct);
            if (Enum.GetValues<ProcessCode>().All(codes.Contains)) return;
        }

        logger.LogInformation("正在初始化中央生产库 {Database} 的表和工序数据", database);
        var schema = await ReadAsync("02_production_schema.sql", ct);
        // 手工脚本首行选择默认库。程序始终使用当前连接指定的库。
        const string use = "USE `AACWallProduction`;";
        if (!schema.StartsWith(use, StringComparison.Ordinal))
            throw new InvalidOperationException("中央库建表脚本格式异常。");
        await using var ddl = connection.CreateCommand();
        ddl.CommandText = schema[use.Length..];
        await ddl.ExecuteNonQueryAsync(ct);
    }

    private static async Task<string> ReadAsync(string name, CancellationToken ct)
    {
        using var stream = typeof(ProductionInitializer).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"未找到中央库初始化脚本 {name}");
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(ct);
    }
}
