using CncWallStation.Security;
using CncWallStation.Services.OpcUa;
using Microsoft.Extensions.Logging;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CncWallStation.Services.Application;

public sealed class OpcSettingsAppService(WorkstationAuthorization authorization, IOpcUaService opc,
    ILogger<OpcSettingsAppService> logger)
{
    public async Task SaveAsync(string address, int port, bool autoConnect)
    {
        await authorization.RequireAsync(Permission.Configure);
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        var settings = JsonNode.Parse(await File.ReadAllTextAsync(path)) as JsonObject
            ?? throw new InvalidDataException("Invalid workstation settings.");
        var opcSettings = settings["OpcUa"] as JsonObject ?? new JsonObject();
        opcSettings["IpAddress"] = address;
        opcSettings["Port"] = port;
        opcSettings["AutoConnect"] = autoConnect;
        if (opcSettings.Parent == null) settings["OpcUa"] = opcSettings;

        var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporaryPath, settings.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }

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
