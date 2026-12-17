using Microsoft.Extensions.Configuration;
using MySqlConnector;

namespace Station;

public sealed record StationEnvironment(string Name, string Database)
{
    public static StationEnvironment Resolve(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        null or "" or "development" => new("Development", "Dcw_Dev"),
        "test" => new("Test", "Dcw_Test"),
        "production" => new("Production", "Dcw_Pro"),
        _ => throw new InvalidOperationException($"未知环境 {name}")
    };

    public static StationEnvironment Current => Resolve(Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT"));

    public string Validate(string? connection)
    {
        var settings = new MySqlConnectionStringBuilder(connection ?? string.Empty);
        if (settings.Database != Database)
            throw new InvalidOperationException($"{Name} 环境要求 ConnectionStrings:Default 使用 {Database}。");
        return settings.ConnectionString;
    }

    public bool AllowsEndpoint(string endpoint, string? simulator) =>
        Name == "Production" || (Uri.TryCreate(simulator, UriKind.Absolute, out var simulation)
            && simulation.Scheme == "opc.tcp" && simulation == new Uri(endpoint));
}
