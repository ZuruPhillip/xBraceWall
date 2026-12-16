using Station.Security;
using Station.Services.OpcUa;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using MySqlConnector;

namespace Station.Services.Application;

public sealed class OpcSettingsAppService(WorkstationAuthorization authorization, IOpcUaService opc,
    IConfiguration configuration, StationOptions station, ILogger<OpcSettingsAppService> logger)
{
    public async Task SaveAsync(OpcUaConfig settings)
    {
        await authorization.RequireAsync(Permission.Configure);
        if (Uri.CheckHostName(settings.IpAddress) == UriHostNameType.Unknown || settings.Port is < 1 or > 65535 ||
            settings.ReconnectIntervalMs <= 0 || settings.MaxReconnectIntervalMs < settings.ReconnectIntervalMs ||
            settings.SessionTimeoutMs <= 0 || settings.KeepAliveIntervalMs <= 0 || settings.PublishingIntervalMs <= 0 ||
            settings.SamplingIntervalMs <= 0 || settings.NotifyThrottleMs <= 0 || string.IsNullOrWhiteSpace(settings.SecurityPolicy) ||
            string.IsNullOrEmpty(Opc.Ua.SecurityPolicies.GetUri(settings.SecurityPolicy)))
            throw new ArgumentException("请检查 OPC 地址、端口、安全策略及时间间隔。");
        if (settings.AutoConnect && !station.EnvironmentInfo.AllowsEndpoint(settings.GetEndpointUrl(), configuration["OpcUa:SimulationEndpoint"]))
            throw new InvalidOperationException("请先配置此环境的模拟端点。");
        await using var db = new MySqlConnection(station.EnvironmentInfo.Validate(configuration.GetConnectionString("Default")));
        await db.OpenAsync();
        await Station.Database.OpcSettingsColumns.SaveAsync(db,station.Id,settings);
        await opc.DisconnectAsync();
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
