using System.Resources;

namespace XBrace.Station;

public sealed record StationOptions(string Name, ResourceManager Resources)
{
    public string LocalDataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Name);
}
