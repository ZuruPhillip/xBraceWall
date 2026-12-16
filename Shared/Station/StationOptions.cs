using System.Resources;

namespace Station;

public sealed record StationOptions(string Name, ResourceManager Resources)
{
    public string LocalIdentity { get; init; } = Name;

    public string LocalDataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), LocalIdentity);
}
