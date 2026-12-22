using CncStation.Features;
using CncStation.VersionMappers;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;
using Xunit;

namespace CncStation.Test;

public class SidePlateTests
{
    [Theory]
    [InlineData("0.0.0", 2700)]
    [InlineData("0.0.0", 3200)]
    [InlineData("0.0.1", 2700)]
    [InlineData("0.0.1", 3200)]
    [InlineData("0.0.2", 2700)]
    [InlineData("0.0.2", 3200)]
    public void EdgeColumnsHaveOneSmallAndTwoLargePlatesAtFixedHeightsAboveWallBottom(string version, int height)
    {
        var xs = new[] { 20, 1500, 2980 };
        var wall = new JObject
        {
            ["id"] = "side-plates", ["schema"] = $"/schemas/v{version}/wall_aac.json", ["coreThickness"] = 200,
            ["aacWallElevation"] = new JObject { ["contour"] = JArray.FromObject(new[] {
                new { x = 0, y = 0 }, new { x = 0, y = height }, new { x = 3000, y = height }, new { x = 3000, y = 0 } }) }
        };
        if (version == "0.0.0")
            wall["steelFrameColumns"] = JArray.FromObject(xs.Select(x => new { startPoint = new { x, z = 0 }, endPoint = new { x, z = height } }));
        else
            wall["columnAssemblies"] = JArray.FromObject(xs.Select(x => new { origin = new { x, z = 0 }, height }));

        var mapper = new BimWallMapperFactory(NullLogger<BimWallMapperFactory>.Instance).Resolve(version);
        Assert.False(mapper.UsedFallback);
        var features = mapper.Instance.Map(wall.ToString()).Features;
        var small = features.OfType<Pocket>().Where(p => p.Id.StartsWith("SidePlateSmall-")).ToList();
        var large = features.OfType<Pocket>().Where(p => p.Id.StartsWith("SidePlate-")).ToList();
        var bolts = features.OfType<Hole>().Where(h => h.Id.StartsWith("SidePlateScrew-")).ToList();
        Assert.Equal(4, small.Count);
        Assert.Equal(8, large.Count);
        Assert.Equal(32, bolts.Count);

        foreach (var left in new[] { true, false })
        {
            var smallPair = small.Where(p => (p.LocalPos.X < 1500) == left).ToList();
            var main = Assert.Single(smallPair, p => p.Length == 160 && p.LocalPos.Y == 285);
            Assert.Single(smallPair, p => p.Length == 15 && p.LocalPos.Y == 285);
            foreach (var dx in new[] { -30, 30 })
            foreach (var dy in new[] { -30, 30 })
                Assert.Single(bolts, h => h.LocalPos.X == main.LocalPos.X + dx && h.LocalPos.Y == 285 + dy);

            foreach (var y in new[] { 1294, 2194 })
            {
                var pair = large.Where(p => (p.LocalPos.X < 1500) == left && p.LocalPos.Y == y).ToList();
                var outer = Assert.Single(pair, p => p.Width == 200 && p.Depth == 15);
                Assert.Single(pair, p => p.Width == 120 && p.Depth == 40 && p.LocalPos.X == outer.LocalPos.X);
                foreach (var dx in new[] { -60, 0, 60 })
                foreach (var dy in new[] { -80, 80 })
                    Assert.Single(bolts, h => h.LocalPos.X == outer.LocalPos.X + dx && h.LocalPos.Y == y + dy);
            }
        }
    }
}
