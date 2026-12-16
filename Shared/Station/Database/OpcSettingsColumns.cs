using MySqlConnector;
using Station.Services.OpcUa;

namespace Station.Database;

public static class OpcSettingsColumns
{
    private const string Columns = "ip_address,port,reconnect_interval_ms,max_reconnect_interval_ms,session_timeout_ms,keep_alive_interval_ms,security_policy,auto_connect,publishing_interval_ms,sampling_interval_ms,notify_throttle_ms,accept_untrusted_certificates";
    internal static readonly string[] LegacyAssignments = [
        "ip_address=COALESCE(NULLIF(JSON_UNQUOTE(JSON_EXTRACT(config_json,'$.IpAddress')),'null'), DEFAULT(ip_address))",
        "port=COALESCE(NULLIF(JSON_UNQUOTE(JSON_EXTRACT(config_json,'$.Port')),'null'), DEFAULT(port))",
        "reconnect_interval_ms=COALESCE(NULLIF(JSON_UNQUOTE(JSON_EXTRACT(config_json,'$.ReconnectIntervalMs')),'null'), DEFAULT(reconnect_interval_ms))",
        "max_reconnect_interval_ms=COALESCE(NULLIF(JSON_UNQUOTE(JSON_EXTRACT(config_json,'$.MaxReconnectIntervalMs')),'null'), DEFAULT(max_reconnect_interval_ms))",
        "session_timeout_ms=COALESCE(NULLIF(JSON_UNQUOTE(JSON_EXTRACT(config_json,'$.SessionTimeoutMs')),'null'), DEFAULT(session_timeout_ms))",
        "keep_alive_interval_ms=COALESCE(NULLIF(JSON_UNQUOTE(JSON_EXTRACT(config_json,'$.KeepAliveIntervalMs')),'null'), DEFAULT(keep_alive_interval_ms))",
        "security_policy=COALESCE(NULLIF(JSON_UNQUOTE(JSON_EXTRACT(config_json,'$.SecurityPolicy')),'null'), DEFAULT(security_policy))",
        "auto_connect=COALESCE(CASE JSON_UNQUOTE(JSON_EXTRACT(config_json,'$.AutoConnect')) WHEN 'true' THEN 1 WHEN 'false' THEN 0 WHEN '1' THEN 1 WHEN '0' THEN 0 END, DEFAULT(auto_connect))",
        "publishing_interval_ms=COALESCE(NULLIF(JSON_UNQUOTE(JSON_EXTRACT(config_json,'$.PublishingIntervalMs')),'null'), DEFAULT(publishing_interval_ms))",
        "sampling_interval_ms=COALESCE(NULLIF(JSON_UNQUOTE(JSON_EXTRACT(config_json,'$.SamplingIntervalMs')),'null'), DEFAULT(sampling_interval_ms))",
        "notify_throttle_ms=COALESCE(NULLIF(JSON_UNQUOTE(JSON_EXTRACT(config_json,'$.NotifyThrottleMs')),'null'), DEFAULT(notify_throttle_ms))",
        "accept_untrusted_certificates=COALESCE(CASE JSON_UNQUOTE(JSON_EXTRACT(config_json,'$.AcceptUntrustedCertificates')) WHEN 'true' THEN 1 WHEN 'false' THEN 0 WHEN '1' THEN 1 WHEN '0' THEN 0 END, DEFAULT(accept_untrusted_certificates))",
    ];

    public static OpcUaConfig Read(MySqlConnection connection,long station)
    {
        using var cmd = new MySqlCommand($"SELECT {Columns} FROM opc_server WHERE station_id=@station", connection);
        cmd.Parameters.AddWithValue("@station",station);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return new();
        return new() {
            IpAddress = reader.GetString("ip_address"),
            Port = reader.GetInt32("port"),
            ReconnectIntervalMs = reader.GetInt32("reconnect_interval_ms"),
            MaxReconnectIntervalMs = reader.GetInt32("max_reconnect_interval_ms"),
            SessionTimeoutMs = reader.GetInt32("session_timeout_ms"),
            KeepAliveIntervalMs = reader.GetInt32("keep_alive_interval_ms"),
            SecurityPolicy = reader.GetString("security_policy"),
            AutoConnect = reader.GetBoolean("auto_connect"),
            PublishingIntervalMs = reader.GetInt32("publishing_interval_ms"),
            SamplingIntervalMs = reader.GetInt32("sampling_interval_ms"),
            NotifyThrottleMs = reader.GetInt32("notify_throttle_ms"),
            AcceptUntrustedCertificates = reader.GetBoolean("accept_untrusted_certificates"),
        };
    }

    public static async Task SaveAsync(MySqlConnection connection,long station,OpcUaConfig settings,MySqlTransaction? transaction=null)
    {
        var names = Columns.Split(',');
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = $"INSERT INTO opc_server(station_id,{Columns}) VALUES (@station,{string.Join(",", names.Select(n=>"@"+n))}) " +
            "ON DUPLICATE KEY UPDATE " + string.Join(",",names.Select(n=>$"{n}=@{n}"));
        cmd.Parameters.AddWithValue("@station",station);
        cmd.Parameters.AddWithValue("@ip_address",settings.IpAddress);
        cmd.Parameters.AddWithValue("@port",settings.Port);
        cmd.Parameters.AddWithValue("@reconnect_interval_ms",settings.ReconnectIntervalMs);
        cmd.Parameters.AddWithValue("@max_reconnect_interval_ms",settings.MaxReconnectIntervalMs);
        cmd.Parameters.AddWithValue("@session_timeout_ms",settings.SessionTimeoutMs);
        cmd.Parameters.AddWithValue("@keep_alive_interval_ms",settings.KeepAliveIntervalMs);
        cmd.Parameters.AddWithValue("@security_policy",settings.SecurityPolicy);
        cmd.Parameters.AddWithValue("@auto_connect",settings.AutoConnect);
        cmd.Parameters.AddWithValue("@publishing_interval_ms",settings.PublishingIntervalMs);
        cmd.Parameters.AddWithValue("@sampling_interval_ms",settings.SamplingIntervalMs);
        cmd.Parameters.AddWithValue("@notify_throttle_ms",settings.NotifyThrottleMs);
        cmd.Parameters.AddWithValue("@accept_untrusted_certificates",settings.AcceptUntrustedCertificates);
        await cmd.ExecuteNonQueryAsync();
    }
}
