using System.Text.Json;
using MySqlConnector;
using Station;
using Station.Database;

try
{
    return await RunAsync(args);
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.GetBaseException().Message);
    return 1;
}

static async Task<int> RunAsync(string[] args)
{
    if (args.Except(new[] { "--apply", "--initialize", "--check" }).Any() || args.Length > 1)
        throw new ArgumentException("使用 --check（默认）、--apply 或 --initialize");
    var settings = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable("DCW_MIGRATION_CONNECTION"));
    var environment = StationEnvironment.Current;
    environment.Validate(settings.ConnectionString);
    settings.AllowUserVariables = true;
    Console.OutputEncoding = System.Text.Encoding.UTF8;
    if (args.Contains("--initialize"))
    {
        await UnifiedDatabase.OpenAsync(settings.ConnectionString, true, true, default);
        Console.WriteLine($"{settings.Database} 结构和基础数据已核对。");
        return 0;
    }
    if (settings.Database != "Dcw_Dev") throw new ArgumentException("历史迁移仅支持 Dcw_Dev。");
    var connection = settings.ConnectionString;
    settings.Database = "";
    await using var db = new MySqlConnection(settings.ConnectionString);
    await db.OpenAsync();
    await using var cmd = db.CreateCommand();
    cmd.CommandTimeout = 600;
    async Task<long> Count(string sql)
    {
        cmd.CommandText = sql;
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }
    async Task Execute(string sql)
    {
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }
    var problems = new List<string>();
    async Task Check(string name, string sql)
    {
        var n = await Count(sql);
        if (n > 0) problems.Add($"{name} ({n})");
    }
    var tables = new Dictionary<string,string[]>
    {
        ["AACWallProduction"] = ["project","import_batch","wall","wall_version","wall_slice","mould_batch","mould_batch_slice","process_task","process_step","schema_info"],
        ["DcwCncStation"] = ["project","wall","plc_instruction","data_check_record","validation_error","machining_record","machining_exception","opc","workstation_user","opc_node_group","opc_node"],
        ["SpliceStation"] = ["workstation_user","opc_node_group","opc_node"]
    };
    var emptySplice = Environment.GetEnvironmentVariable("DCW_SPLICE_NOT_DEPLOYED") == "1";
    if (emptySplice)
    {
        if (await Count("SELECT COUNT(*) FROM information_schema.schemata WHERE schema_name='SpliceStation'") != 0)
            throw new InvalidOperationException("检测到 SpliceStation，不能按未部署处理。");
        tables.Remove("SpliceStation");
    }
    var counts = new Dictionary<string,long>();
    foreach (var (source, names) in tables)
        foreach (var name in names)
        {
            if (await Count($"SELECT COUNT(*) FROM information_schema.tables WHERE table_schema='{source}' AND table_name='{name}'") != 1)
                problems.Add($"缺少源表 {source}.{name}");
            else counts[$"{source}.{name}"] = await Count($"SELECT COUNT(*) FROM {source}.{name}");
        }

    // Mapping requires explicit selection of the authoritative credential for each shared identity.
    var mapPath = Environment.GetEnvironmentVariable("DCW_IDENTITY_MAP");
    var mapping = mapPath == null ? new Dictionary<string,string>() :
        JsonSerializer.Deserialize<Dictionary<string,string>>(await File.ReadAllTextAsync(mapPath))!;
    if (mapping.Values.Any(s => s is not ("DcwCncStation" or "SpliceStation")))
        throw new ArgumentException("账号映射来源无效。");
    cmd.Parameters.AddWithValue("@mapping", JsonSerializer.Serialize(mapping));
    if (problems.Count == 0)
    {
        if (!emptySplice)
        {
            cmd.CommandText = """
                SELECT c.NormalizedUsername FROM DcwCncStation.workstation_user c
                JOIN SpliceStation.workstation_user s ON c.NormalizedUsername=s.NormalizedUsername
                WHERE JSON_EXTRACT(@mapping, CONCAT('$.',JSON_QUOTE(c.NormalizedUsername))) IS NULL
                """;
            await using (var reader = await cmd.ExecuteReaderAsync())
                while (await reader.ReadAsync()) problems.Add($"同名身份待确认 {reader.GetString(0)}");
        }
        await Check("墙体中央关联不一致", """
            SELECT COUNT(*) FROM DcwCncStation.wall c LEFT JOIN AACWallProduction.wall w ON w.Id=c.CentralWallId
            LEFT JOIN AACWallProduction.wall_version v ON v.Id=c.CentralVersionId
            LEFT JOIN AACWallProduction.project p ON p.Id=w.ProjectId
            WHERE (c.CentralWallId IS NOT NULL AND (w.Id IS NULL OR w.WallCode<>c.WallId OR p.Code<>c.ProjectName))
               OR (c.CentralVersionId IS NOT NULL AND (v.Id IS NULL OR NOT(v.WallId <=> c.CentralWallId)))
            """);
        await Check("墙体编码与已有设计冲突且内容无法匹配", """
            SELECT COUNT(*) FROM DcwCncStation.wall c JOIN AACWallProduction.project p ON p.Code=c.ProjectName
            JOIN AACWallProduction.wall w ON w.ProjectId=p.Id AND w.WallCode=c.WallId
            WHERE c.CentralVersionId IS NULL AND NOT EXISTS (SELECT 1 FROM AACWallProduction.wall_version v
                WHERE v.WallId=w.Id AND v.ContentHash=SHA2(c.BimJsonData,256))
            """);
        await Check("历史墙体 JSON 无效", "SELECT COUNT(*) FROM DcwCncStation.wall WHERE NOT JSON_VALID(BimJsonData)");
        await Check("中央工序版本异常", "SELECT NOT EXISTS(SELECT 1 FROM AACWallProduction.schema_info WHERE Id=1 AND Version=1)");
        await Check("墙体版本缺失", """
            SELECT COUNT(*) FROM AACWallProduction.wall w WHERE NOT EXISTS
              (SELECT 1 FROM AACWallProduction.wall_version v WHERE v.Id=w.CurrentVersionId AND v.WallId=w.Id)
              OR (w.ReleasedVersionId IS NOT NULL AND NOT EXISTS
              (SELECT 1 FROM AACWallProduction.wall_version v WHERE v.Id=w.ReleasedVersionId AND v.WallId=w.Id))
            """);
        await Check("同项目同编码 CNC 加工记录需确认", "SELECT COUNT(*) FROM (SELECT 1 FROM DcwCncStation.wall GROUP BY ProjectName,WallId HAVING COUNT(*)>1) x");
    }
    void Report() => Console.WriteLine(JsonSerializer.Serialize(new { target="Dcw_Dev", counts, conflicts=problems }, new JsonSerializerOptions { WriteIndented=true, Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    Report();
    if (problems.Count != 0 || !args.Contains("--apply")) return problems.Count == 0 ? 0 : 2;
    await UnifiedDatabase.OpenAsync(connection, true, false, default);
    await db.ChangeDatabaseAsync("Dcw_Dev");
    await using var tx = await db.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
    cmd.Transaction = tx;
    await Count("SELECT Id FROM workstation_account_guard WHERE Id=1 FOR UPDATE");
    var complete = await Count("SELECT COUNT(*) FROM schema_migration_history WHERE module_name='legacy_data' AND succeeded");
    if (complete == 0)
    {
        if (await Count("SELECT (SELECT COUNT(*) FROM workstation_user)+(SELECT COUNT(*) FROM project)+(SELECT COUNT(*) FROM cnc_wall)+(SELECT COUNT(*) FROM opc_node_group)+(SELECT COUNT(*) FROM opc_node)+(SELECT COUNT(*) FROM mould_batch)") != 0)
            throw new InvalidOperationException("目标开发库已有业务数据，需核对合并映射。迁移事务已中止。");
        using var stream = typeof(Program).Assembly.GetManifestResourceStream("migrate.sql")!;
        using var reader = new StreamReader(stream);
        var sections = (await reader.ReadToEndAsync()).Split("-- CNC extensions");
        var common = sections[0];
        if (emptySplice)
        {
            var from = common.IndexOf("-- Accounts", StringComparison.Ordinal);
            var to = common.IndexOf("-- CNC nodes", StringComparison.Ordinal);
            common = common[..from] + """
                INSERT INTO workstation_user(username,normalized_username,display_name,password_hash,enabled,must_change_password,failed_attempts,locked_until_utc,session_version,revision)
                SELECT Username,NormalizedUsername,DisplayName,PasswordHash,Enabled,MustChangePassword,FailedAttempts,LockedUntilUtc,SessionVersion,Revision
                FROM DcwCncStation.workstation_user;
                """ + "\n" + common[to..];
            from = common.IndexOf("-- Splice nodes",StringComparison.Ordinal);
            to = common.IndexOf("-- Historical orders",StringComparison.Ordinal);
            common = common[..from]+common[to..];
        }
        await Execute(common);
        await LegacyWalls.CreateMissingAsync(db, tx);
        await Execute(sections[1]);
        await Execute("UPDATE process_task SET legacy_review_required=1 WHERE wall_version_id IS NOT NULL AND (status=2 OR (status=1 AND started_at IS NOT NULL))");
        foreach (var (variable,code) in new[] { ("DCW_CNC_SETTINGS","CNC_01"), ("DCW_SPLICE_SETTINGS","SPLICE_01") })
        {
            var path = Environment.GetEnvironmentVariable(variable);
            if (path == null) continue;
            var config = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(path))?["OpcUa"]?.AsObject()
                ?? throw new InvalidDataException($"缺少 {code} 的 OpcUa 配置。");
            var settingsRow = config.Deserialize<Station.Services.OpcUa.OpcUaConfig>()!;
            settingsRow.AutoConnect = false;
            cmd.Parameters.AddWithValue("@code",code);
            var stationId = await Count("SELECT id FROM station WHERE station_code=@code");
            await Station.Database.OpcSettingsColumns.SaveAsync(db,stationId,settingsRow,tx);
            cmd.Parameters.RemoveAt("@code");
        }
        foreach (var (name, count) in counts)
        {
            var parts = name.Split('.');
            var target = parts[1];
            if (parts[0]=="AACWallProduction" ||
                parts[0]=="DcwCncStation" && target is "wall" or "plc_instruction" or "data_check_record" or "validation_error" or "machining_record" or "machining_exception" or "opc")
            {
                if (parts[0]=="DcwCncStation") target = target=="opc" ? "opc_write_record" : "cnc_"+target;
                var migrated = await Count($"SELECT COUNT(*) FROM {target}");
                if (migrated < count || parts[0]=="DcwCncStation" && migrated != count)
                    throw new InvalidOperationException($"迁移核对失败 {name}");
            }
        }
        foreach (var (target, source) in new[] {
            ("user_station_role","workstation_user"), ("opc_node","opc_node"), ("opc_node_group","opc_node_group") })
        {
            var expected = counts.GetValueOrDefault($"SpliceStation.{source}") + counts[$"DcwCncStation.{source}"];
            if (await Count($"SELECT COUNT(*) FROM {target}") != expected)
                throw new InvalidOperationException($"合库记录数不符 {target}");
        }
        if (await Count("SELECT COUNT(*) FROM cnc_wall WHERE production_order_item_id IS NULL") != 0 ||
            await Count("SELECT COUNT(*) FROM process_task WHERE wall_version_id IS NOT NULL AND production_order_item_id IS NULL") != 0)
            throw new InvalidOperationException("迁移后存在未关联任务单的墙体或任务。");
        var firstSpliceAdmin = Environment.GetEnvironmentVariable("DCW_FIRST_SPLICE_ADMIN");
        if (!string.IsNullOrWhiteSpace(firstSpliceAdmin))
        {
            if (!emptySplice) throw new InvalidOperationException("仅未部署的 Splice 可指定首位管理员。");
            cmd.Parameters.AddWithValue("@firstAdmin", firstSpliceAdmin.Trim().ToUpperInvariant());
            await Execute("""
                INSERT INTO user_station_role(user_id,station_id,role_id)
                SELECT u.Id,@splice,1 FROM workstation_user u
                JOIN user_station_role r ON r.user_id=u.Id AND r.station_id=@cnc AND r.role_id=1
                WHERE u.Enabled AND u.normalized_username=@firstAdmin
                """);
            if (await Count("SELECT ROW_COUNT()") != 1)
                throw new InvalidOperationException("指定账号不是启用的 CNC 管理员。");
        }
        if (await Count("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema='DcwCncStation' AND table_name='ef_migrations_history'")==1)
            await Execute("INSERT INTO ef_migrations_history(migration_id,product_version) SELECT legacy.MigrationId,legacy.ProductVersion FROM DcwCncStation.ef_migrations_history legacy ON DUPLICATE KEY UPDATE product_version=legacy.ProductVersion");
        await Execute("INSERT INTO schema_migration_history VALUES ('legacy_data',1,SHA2('legacy_data_v1',256),UTC_TIMESTAMP(6),1)");
    }
    await tx.CommitAsync();
    await UnifiedDatabase.OpenAsync(connection, true, true, default);
    cmd.Transaction = null;
    var mapPathOut = Environment.GetEnvironmentVariable("DCW_MIGRATION_REPORT") ?? "dcw-migration-report.json";
    var mappings = new List<object>();
    async Task Collect(string source, string table, string select)
    {
        cmd.CommandText = select;
        await using var mapped = await cmd.ExecuteReaderAsync();
        while (await mapped.ReadAsync()) mappings.Add(new { source, table, oldId=mapped.GetValue(0).ToString(), newId=mapped.GetValue(1).ToString() });
    }
    foreach (var (source, names) in tables)
    {
        foreach (var table in names)
        {
            if (source=="AACWallProduction")
            {
                var key = table=="process_step" ? "Code" : "Id";
                await Collect(source,table,$"SELECT {key},{key} FROM {source}.{table}");
            }
            else if (table=="project")
                await Collect(source,table,$"SELECT s.Id,p.Id FROM {source}.project s JOIN project p ON p.Code=s.ProjectName");
            else if (table=="workstation_user")
                await Collect(source,table,$"SELECT s.Id,u.Id FROM {source}.{table} s JOIN workstation_user u ON u.normalized_username=s.NormalizedUsername");
            else if (table is "opc_node" or "opc_node_group")
            {
                var code = source=="DcwCncStation" ? "CNC_01" : "SPLICE_01";
                var key = table=="opc_node" ? "NodeId" : "Name";
                await Collect(source,table,$"SELECT s.Id,n.Id FROM {source}.{table} s JOIN {table} n ON s.{key}=n.{ColumnNaming.Snake(key)} JOIN station st ON st.id=n.station_id AND st.station_code='{code}'");
            }
            else await Collect(source,table,$"SELECT Id,Id FROM {source}.{table}");
        }
    }
    await File.WriteAllTextAsync(mapPathOut,JsonSerializer.Serialize(new { counts, mappings, conflicts=problems },new JsonSerializerOptions { WriteIndented=true }));
    Console.WriteLine($"映射及核对报告 {mapPathOut}");
    Console.WriteLine(complete == 0 ? "已提交历史迁移并核对记录数。" : "历史迁移已完成。");
    return 0;
}
