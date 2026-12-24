using System.IO;
using BimWallData.VersionMappers;
using CncStation.VersionMappers;
using CncStation.Models.Dtos;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;
using ProductionManager.ManualWall.Versions;
using WallInspection.Wpf.ViewModels;
using Xunit;

namespace CncStation.Test;

public class StudMappingTests
{
    private static JObject ReadWall() => JObject.Parse(File.ReadAllText(
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "PendingWall.mjson")));

    private static string MapMom(JObject bim)
    {
        var raw = bim.ToString();
        var factory = new BimWallMapperFactory(NullLogger<BimWallMapperFactory>.Instance);
        var mapper = factory.Resolve(BimDataVersionResolver.ResolveVersion(raw));
        Assert.False(mapper.UsedFallback);
        var model = mapper.Instance.Map(raw);
        return System.Text.Json.JsonSerializer.Serialize(model, SharedJsonOptions.Instance);
    }

    private static JToken Hole(JToken features, string id) =>
        Assert.Single(features, f => f.Value<string>("id") == id);

    [Theory]
    [InlineData("0.0.0")]
    [InlineData("0.0.1")]
    [InlineData("0.0.2")]
    public void MissingTopStudYRetainsLegacyMomPosition(string version)
    {
        var bim = ReadWall();
        bim["schema"] = bim.Value<string>("schema")!.Replace("0.0.0", version);
        var point = (JObject)bim["topPlate"]![0]!["studs"]!["points"]![0]!;
        point.Remove("y");

        var top = Hole(JObject.Parse(MapMom(bim))["features"]!, "Studs-10014-00");
        Assert.Equal("front", top.Value<string>("initialSide"));
        Assert.Equal(298f, top["localPos"]!.Value<float>("x"));
        Assert.Equal(107f, top["localPos"]!.Value<float>("y"));
        var editor = new BimWallEditorRegistry(NullLogger<BimWallEditorRegistry>.Instance).Resolve(version)!;
        Assert.Equal(191f, editor.Read(bim.ToString()).TopKeyY);
        point["y"] = 0;
        Assert.Equal(298f, editor.Read(bim.ToString()).TopKeyY);
    }

    [Theory]
    [InlineData("0.0.0")]
    [InlineData("0.0.1")]
    [InlineData("0.0.2")]
    public void StudCentersKeepEachBimThicknessCoordinate(string version)
    {
        var bim = ReadWall();
        bim["schema"] = bim.Value<string>("schema")!.Replace("0.0.0", version);
        string bottomKey = version == "0.0.0" ? "bendingKeys" : "shearKeys";
        if (version != "0.0.0")
        {
            bim[bottomKey] = bim["bendingKeys"];
            bim.Remove("bendingKeys");
        }
        var topPoints = bim["topPlate"]![0]!["studs"]!["points"]!;
        var bottomPoints = bim[bottomKey]!["points"]!;
        topPoints[1]!["y"] = 0;
        topPoints[2]!["y"] = 298;
        bottomPoints[1]!["y"] = 0;
        var features = JObject.Parse(MapMom(bim))["features"]!;
        void Check(JToken points, string prefix, string side)
        {
            foreach (var (p, i) in points.Select((p, i) => (p, i)))
            {
                var hole = Hole(features, $"{prefix}-{i:D2}");
                Assert.Equal(side, hole.Value<string>("initialSide"));
                Assert.Equal(p.Value<float>("x"), hole["localPos"]!.Value<float>("x"));
                Assert.Equal(p.Value<float>("y"), hole["localPos"]!.Value<float>("y"));
            }
        }
        Check(topPoints, "Studs-10014", "front");
        Check(bottomPoints, "BendingKey-10016", "back");
    }

    [Fact]
    public async Task Tb006RendererKeepsOriginalAndFlippedThicknessDistinct()
    {
        var mom = MapMom(ReadWall());
        var view = new MomDataRenderViewModel(null!, NullLogger<MomDataRenderViewModel>.Instance, null!, null!);
        JToken? features = null;
        view.ExecuteScriptAsync = script =>
        {
            features = JObject.Parse(script["loadWallData('".Length..^2])["features"];
            return Task.CompletedTask;
        };
        await view.ShowModelAsync(new WallDetailDto { MomJsonData = mom });
        view.OnPageLoaded();
        void Check(bool flipped)
        {
            var bottom = Hole(features!, "BendingKey-10016-00");
            var top = Hole(features!, "Studs-10014-00");
            Assert.Equal(flipped ? 118f : 180f, bottom["localPos"]!.Value<float>("y"));
            Assert.Equal(flipped ? 123f : 175f, top["localPos"]!.Value<float>("y"));
            Assert.Equal(flipped ? 180f : (float?)null, bottom.Value<float?>("originalStudY"));
            Assert.Equal(flipped ? 175f : (float?)null, top.Value<float?>("originalStudY"));
        }
        Check(false);
        view.IsOriginTransformed = true;
        Check(false);
        view.IsFlipped = true;
        Check(true);
        view.IsOriginTransformed = false;
        Check(true);
        view.IsFlipped = false;
        Check(false);
    }
}
