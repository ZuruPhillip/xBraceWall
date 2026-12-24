using MySqlConnector;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Station.Database;

internal static class TaskRevisionUpgrade
{
    internal const string Name = "production_task_revisions_1";
    internal const string MomModels = "wall_mom_models_1";
    internal const string PendingWallEdit = "pending_wall_edit_1";
    internal static async Task RunAsync(MySqlConnection connection, bool initialize, CancellationToken ct, string module = Name)
    {
        var resource = module switch
        {
            Name => "TaskRevisions.sql",
            MomModels => "WallMomModels.sql",
            PendingWallEdit => "PendingWallEdit.sql",
            _ => throw new ArgumentOutOfRangeException(nameof(module))
        };
        using var reader = new StreamReader(typeof(TaskRevisionUpgrade).Assembly.GetManifestResourceStream(resource)!);
        var sql = (await reader.ReadToEndAsync(ct)).Replace("\r\n","\n");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sql)));
        async Task<object?> Query(string command, params (string Name, object Value)[] args)
        {
            using var q = new MySqlCommand(command, connection) { CommandTimeout = 120 };
            foreach (var arg in args) q.Parameters.AddWithValue(arg.Name,arg.Value);
            return await q.ExecuteScalarAsync(ct);
        }
        var prior = await Query("SELECT checksum FROM schema_migration_history WHERE module_name=@n",("@n",module));
        if (prior != null && !Equals(prior,hash)) throw new InvalidOperationException($"结构升级 {module} 校验和不一致。");
        bool done = Convert.ToInt32(await Query("SELECT succeeded FROM schema_migration_history WHERE module_name=@n",("@n",module))) == 1;
        if (!done && !initialize) throw new InvalidOperationException($"请先执行结构升级 {module}。");
        var steps = Regex.Matches(sql,@"(?ms)^-- (table|column|index) (\w+)(?: (\w+))?\n(.*?;)(?=\s*(?:^-- |\z))");
        foreach (Match step in steps)
        {
            string check = step.Groups[1].Value switch {
                "table" => "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE() AND table_name=@t",
                "column" => "SELECT COUNT(*) FROM information_schema.columns WHERE table_schema=DATABASE() AND table_name=@t AND column_name=@k",
                _ => "SELECT COUNT(*) FROM information_schema.statistics WHERE table_schema=DATABASE() AND table_name=@t AND index_name=@k" };
            if (Convert.ToInt64(await Query(check,("@t",step.Groups[2].Value),("@k",step.Groups[3].Value))) > 0) continue;
            if (done || !initialize) throw new InvalidOperationException($"缺少已登记结构 {step.Groups[2]} {step.Groups[3]}");
            await Query(step.Groups[4].Value);
        }
        if (done) return;
        if (module == Name) await Query("""
            UPDATE process_task t SET legacy_review_required=1 WHERE t.wall_version_id IS NOT NULL AND t.status IN (1,2)
            AND (t.started_at IS NOT NULL OR t.status=2 OR EXISTS (SELECT 1 FROM opc_write_record o JOIN cnc_wall c ON c.id=o.wall_id
            WHERE o.process_task_id=t.id OR (o.process_task_id IS NULL AND c.central_version_id=t.wall_version_id AND t.process_code=7)));
            """);
        await Query("INSERT INTO schema_migration_history VALUES(@n,1,@hash,UTC_TIMESTAMP(6),1)",("@n",module),("@hash",hash));
    }
}
