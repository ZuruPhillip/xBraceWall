using System.Resources;

namespace Station;

public sealed record StationOptions(string Name, ResourceManager Resources)
{
    public string LocalIdentity { get; init; } = Name;

    public StationEnvironment EnvironmentInfo { get; init; } = StationEnvironment.Current;
    public string Code { get; init; } = "";
    public long Id { get; internal set; }
    public string LineCode { get; internal set; } = "";
    public long LineId { get; internal set; }
    public int ProcessCode { get; internal set; }

    public string LocalConfigurationPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        LocalIdentity, EnvironmentInfo.Name, "appsettings.local.json");

    public string LocalDataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), LocalIdentity,
        EnvironmentInfo.Name == "Production" ? "" : EnvironmentInfo.Name);
}
