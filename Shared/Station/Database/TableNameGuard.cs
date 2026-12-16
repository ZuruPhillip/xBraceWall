using Microsoft.EntityFrameworkCore;

namespace Station.Database;

public static class TableNameGuard
{
    public static async Task<IReadOnlySet<string>> CheckAsync(DbContext db, CancellationToken cancellationToken)
    {
        if (!db.Database.IsMySql()) return new HashSet<string>();

        var expected = db.Model.GetEntityTypes().Select(e => e.GetTableName()!)
            .Append("workstation_account_guard").Append("ef_migrations_history")
            .ToHashSet(StringComparer.Ordinal);
        var actual = await db.Database.SqlQueryRaw<string>(
            "SELECT TABLE_NAME AS Value FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_TYPE = 'BASE TABLE'")
            .ToListAsync(cancellationToken);

        foreach (var table in actual)
        {
            if (expected.Contains(table)) continue;
            var legacy = table.Equals("__EFMigrationsHistory", StringComparison.OrdinalIgnoreCase)
                || expected.Any(name => name.Replace("_", "").Equals(table, StringComparison.OrdinalIgnoreCase));
            if (legacy)
                throw new InvalidOperationException($"检测到旧表 {table}，请备份后先执行 Shared/rename_tables_snake_case.sql。");
        }
        return actual.ToHashSet(StringComparer.Ordinal);
    }
}
