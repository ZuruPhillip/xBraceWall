using Newtonsoft.Json.Linq;

namespace ProductionManager.ManualWall;

public interface IManualWallCoordinateConverter
{
    ManualWallConfig ToOriginal(ManualWallConfig drawingConfig);
    ManualWallConfig ToDrawing(ManualWallConfig originalConfig);
}

/// <summary>180° elevation rotation is its own inverse. No machining flip is applied here.</summary>
public sealed class ManualWallCoordinateConverter : IManualWallCoordinateConverter
{
    public ManualWallConfig ToDrawing(ManualWallConfig originalConfig) => Rotate(originalConfig);
    public ManualWallConfig ToOriginal(ManualWallConfig drawingConfig) => Rotate(drawingConfig);

    private static ManualWallConfig Rotate(ManualWallConfig source)
    {
        var copy = JObject.FromObject(source).ToObject<ManualWallConfig>()!;
        var bounds = source.Bounds;
        foreach (var column in copy.Columns)
        {
            (column.StartX, column.EndX) = (bounds.ReflectX(column.EndX), bounds.ReflectX(column.StartX));
            (column.StartZ, column.EndZ) = (bounds.ReflectZ(column.EndZ), bounds.ReflectZ(column.StartZ));
        }
        // The second coordinate of an edge hole is measured through the thickness.
        foreach (var hole in copy.PositioningHoles) hole.X = bounds.ReflectX(hole.X);
        copy.BottomKeyXs = copy.BottomKeyXs.ConvertAll(bounds.ReflectX);
        copy.TopKeyXs = copy.TopKeyXs.ConvertAll(bounds.ReflectX);
        copy.BracingXs = copy.BracingXs.ConvertAll(bounds.ReflectX);
        foreach (var d in copy.MepDevices)
            (d.X, d.Y) = (bounds.ReflectX(d.X), bounds.ReflectZ(d.Y));
        foreach (var p in copy.MepCables.SelectMany(c => c.Points))
            (p.X, p.Y) = (bounds.ReflectX(p.X), bounds.ReflectZ(p.Y));
        foreach (var g in copy.RebarGroups)
        {
            if (g.Direction == RebarDirection.Horizontal)
            {
                (g.X1, g.X2) = (bounds.ReflectX(g.X2), bounds.ReflectX(g.X1));
                g.FixedZ = bounds.ReflectZ(g.FixedZ);
            }
            else
            {
                (g.Z1, g.Z2) = (bounds.ReflectZ(g.Z2), bounds.ReflectZ(g.Z1));
                g.FixedX = bounds.ReflectX(g.FixedX);
            }
            // Signed step keeps individual rods in source order.
            if (g.ArrayDirection != RebarArrayDirection.None && g.ArrayCount > 1)
                g.ArraySpacing = -g.ArraySpacing;
        }
        return copy;
    }

    public static JToken RearFeatures(ManualWallConfig config) => JObject.FromObject(new
    {
        Devices = config.MepDevices.Where(d => !d.FrontFace),
        Cables = config.MepCables.Where(c => c.Points.Any(p => !p.FrontFace)),
        Rods = config.RebarGroups.Where(g => g.Face == RebarFace.Bottom),
        config.BottomKeyXs,
        Depth = config.BottomKeyXs.Count == 0 ? 0 : config.BottomKeyY
    });
}
