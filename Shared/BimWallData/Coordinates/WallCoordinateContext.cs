namespace BimWallData.Coordinates;

public enum CoordinateSystem { Original, Drawing }

/// <summary>Elevation bounds in mm. BIM Z is MOM elevation Y, never the thickness axis.</summary>
public readonly record struct WallCoordinateContext(float MinX, float MinZ, float MaxX, float MaxZ)
{
    // Keep the PLC's single-precision operation order for existing non-zero outlines.
    private static float Reflect(float min, float max, float value) => 2 * min - value + (max - min);
    public float ReflectX(float x) => Reflect(MinX, MaxX, x);
    public float ReflectZ(float z) => Reflect(MinZ, MaxZ, z);
    public bool Contains(float x, float z) => x >= MinX && x <= MaxX && z >= MinZ && z <= MaxZ;
}
