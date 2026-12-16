using Station.Security;
using Station.Services.OpcUa;
using Microsoft.Extensions.Logging;
using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using MySqlConnector;

namespace Station.Services.Application;

public sealed class OpcSettingsAppService(WorkstationAuthorization authorization, IOpcUaService opc,
    IConfiguration configuration, StationOptions station, ILogger<OpcSettingsAppService> logger)
{
    public async Task SaveAsync(string address, int port, bool autoConnect)
    {
        await authorization.RequireAsync(Permission.Configure);
        if (Uri.CheckHostName(address) == UriHostNameType.Unknown || port is < 1 or > 65535)
            throw new ArgumentException("OPC 地址或端口无效。");
        var settings = JsonSerializer.Deserialize<OpcUaConfig>(JsonSerializer.Serialize(opc.GetCurrentConfig()))!;
        settings.IpAddress = address;
        settings.Port = port;
        settings.AutoConnect = autoConnect;
        if (!station.EnvironmentInfo.AllowsEndpoint(settings.GetEndpointUrl(), configuration["OpcUa:SimulationEndpoint"]))
            throw new InvalidOperationException("请先配置此环境的模拟端点。");
        await using var db = new MySqlConnection(station.EnvironmentInfo.Validate(configuration.GetConnectionString("Default")));
        await db.OpenAsync();
        await using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO opc_server(station_id,config_json) VALUES (@station,@json)
            ON DUPLICATE KEY UPDATE config_json=@json
            """;
        command.Parameters.AddWithValue("@station",station.Id);
        command.Parameters.AddWithValue("@json",JsonSerializer.Serialize(settings));
        await command.ExecuteNonQueryAsync();
        if (opc.IsConnected) await opc.DisconnectAsync();
        opc.ReloadConfig();
        logger.LogInformation("OPC 连接配置已保存: {Endpoint}", opc.GetCurrentConfig().GetEndpointUrl());
    }

    public async Task ConnectAsync()
    {
        await authorization.RequireAsync(Permission.Configure);
        await opc.ConnectAsync();
    }

    public async Task DisconnectAsync()
    {
        await authorization.RequireAsync(Permission.Configure);
        await opc.DisconnectAsync();
    }
}
