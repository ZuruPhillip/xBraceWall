using BimWallData;
using Newtonsoft.Json.Linq;
using Xunit;

namespace ProductionManager.Tests;

public class BimSceneTests
{
    [Theory]
    [InlineData("0.0.0")]
    [InlineData("0.0.1")]
    [InlineData("0.0.2")]
    public void MapsModelLayersAndPartNumbers(string version)
    {
        var raw = """
            {"schema":"vVERSION","id":"W","pn":"wall-pn","coreThickness":200,"aacWallElevation":{"contour":[{"x":0,"y":0},{"x":500,"y":0},{"x":500,"y":300}]},
            "aacSlices":[{"id":"slice-id","pn":"slice-pn","gluePn":"glue-pn","sliceColumn":3,"contour":[{"x":0,"y":0},{"x":500,"y":0},{"x":500,"y":300}],
            "glueSegments":[{"startPoint":{"x":10,"y":20},"endPoint":{"x":500,"y":20}}]}],
            "rebars":{"horizontalDepth":15,"verticalDepth":30,"rods":[{"startPoint":{"x":0,"y":0,"z":5},"endPoint":{"x":400,"y":0,"z":5}}]}}
            """;
        var scene = JObject.Parse(BimScene.Build(raw.Replace("VERSION", version)));
        Assert.Equal(3, ((JArray)scene["wallContour"]!).Count);
        var slice = scene["slices"]![0]!;
        Assert.Equal(3, (int)slice["col"]!);
        Assert.Equal(version == "0.0.0" ? "slice-id" : "slice-pn", (string?)slice["pn"]);
        Assert.Equal(version == "0.0.0" ? "wall-pn" : "glue-pn", (string?)slice["gluePn"]);
        Assert.Equal(10, (int)slice["glueSegs"]![0]!["s"]!["x"]!);
        Assert.Equal(400, (int)scene["rebarSlots"]![0]!["endX"]!);
    }

    [Fact]
    public void RejectsUnknownVersionAndInvalidGeometry()
    {
        Assert.Throws<NotSupportedException>(() => BimScene.Build("""{"schema":"v0.0.3"}"""));
        Assert.ThrowsAny<ArgumentException>(() => BimScene.Build("""{"schema":"v0.0.0","id":"W"}"""));
        Assert.ThrowsAny<Newtonsoft.Json.JsonException>(() => BimScene.Build("{"));
    }
}
