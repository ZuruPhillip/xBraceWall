namespace ProductionManager;

public static class CncStationIdentity
{
    public const string Name = "CncStation";
    public const string LegacyName = "CncWallStation";

    public static bool Matches(string? name) => name is Name or LegacyName;
}
