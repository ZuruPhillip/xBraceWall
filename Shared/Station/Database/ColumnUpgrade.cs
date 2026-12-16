using MySqlConnector;
using System.Text.RegularExpressions;

namespace Station.Database;

internal static class ColumnUpgrade
{
    public static async Task RunAsync(MySqlConnection db, CancellationToken ct)
    {
        async Task Run(string sql) {
            await using var cmd = new MySqlCommand(sql, db) { CommandTimeout = 300 };
            try { await cmd.ExecuteNonQueryAsync(ct); } catch (MySqlException ex) { throw new InvalidOperationException($"{sql.Split(' ')[2]}: {ex.Message}"); }
        }
        async Task<bool> HasTaskCheck() {
            await using var cmd = new MySqlCommand("SELECT COUNT(*) FROM information_schema.table_constraints WHERE constraint_schema=DATABASE() AND table_name='process_task' AND constraint_name='CK_ProcessTask_Unit'",db);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct))!=0;
        }
        var columns = new Dictionary<string,List<string>>();
        await using (var cmd = new MySqlCommand("SELECT table_name,column_name FROM information_schema.columns WHERE table_schema=DATABASE() ORDER BY ordinal_position",db))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct)) {
                if (!columns.TryGetValue(r.GetString(0),out var names)) columns[r.GetString(0)] = names = [];
                names.Add(r.GetString(1));
            }
        var assembly = typeof(ColumnUpgrade).Assembly;
        var changes = new List<string>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n=>n.StartsWith("V1."))) {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            foreach (Match table in Regex.Matches(await reader.ReadToEndAsync(ct), @"(?ims)^CREATE TABLE IF NOT EXISTS `?(?<t>[a-z_]+)`? \((?<body>.*?)^\)")) {
                var t = table.Groups["t"].Value;
                if (!columns.TryGetValue(t,out var names)) continue;
                var edits = new List<string>();
                foreach (Match c in Regex.Matches(table.Groups["body"].Value, @"(?im)^\s*`?(?<c>[a-z_][a-z0-9_]*)`?\s+(?:bigint|int|tinyint|smallint|varchar|char|text|mediumtext|longtext|datetime|timestamp|decimal|double|json|boolean|float)\b")) {
                    var old = c.Groups["c"].Value;
                    var dest = ColumnNaming.Snake(old);
                    if (old=="config_json" && t=="opc_server") continue;
                    if (!names.Contains(old) && !names.Contains(dest) || old!=dest && names.Contains(old) && names.Contains(dest))
                        throw new InvalidOperationException($"无法确认列 {t}.{old} 的升级状态。");
                    if (old!=dest && names.Contains(old)) edits.Add($"RENAME COLUMN `{old}` TO `{dest}`");
                }
                if (edits.Count>0) {
                    if (t=="process_task" && await HasTaskCheck())
                        changes.Add("ALTER TABLE process_task DROP CHECK CK_ProcessTask_Unit");
                    changes.Add($"ALTER TABLE `{t}` "+string.Join(", ",edits)+", ALGORITHM=INPLACE");

                }
            }
        }
        foreach (var change in changes) await Run(change);
        if (columns.ContainsKey("process_task") && !await HasTaskCheck())
            await Run("ALTER TABLE process_task ADD CONSTRAINT CK_ProcessTask_Unit CHECK ((mould_batch_id IS NULL) <> (wall_version_id IS NULL))");
        if (columns.ContainsKey("opc_node")) await Run("ALTER TABLE opc_node MODIFY id BIGINT NOT NULL AUTO_INCREMENT FIRST, MODIFY station_id BIGINT NOT NULL AFTER id");
        if (columns.TryGetValue("opc_server",out var fields) && fields.Contains("config_json")) {
            using var reader = new StreamReader(assembly.GetManifestResourceStream("Unified.001_station.sql")!);
            var definition = (await reader.ReadToEndAsync(ct)).Split("CREATE TABLE IF NOT EXISTS opc_server (")[1].Split("FOREIGN KEY")[0];
            var additions = definition.Split('\n').Select(l=>l.Trim().TrimEnd(',')).Where(l=>l.Contains(" DEFAULT ")).ToArray();
            var missing = additions.Where(l=>!fields.Contains(l.Split(' ')[0])).ToArray();
            if (missing.Length!=0) await Run("ALTER TABLE opc_server "+string.Join(", ",missing.Select(l=>"ADD COLUMN "+l)));
            await Run("UPDATE opc_server SET "+string.Join(", ", OpcSettingsColumns.LegacyAssignments));
            await Run("ALTER TABLE opc_server DROP COLUMN config_json");
        }
    }
}
