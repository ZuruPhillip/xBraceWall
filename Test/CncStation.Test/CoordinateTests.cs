using BimWallData.Coordinates;
using CncStation.Features;
using CncStation.Plcs;
using CncStation.VersionMappers;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;
using ProductionManager.ManualWall;
using ProductionManager.ManualWall.Versions;
using Station.Wpf.ManualWall;
using WallInspection.Wpf;
using Xunit;

namespace CncStation.Test;

public class CoordinateTests
{
    private static TaskWallForm CreateForm() => new()
    {
        Length = 3000, Height = 2800, WallId = "asymmetric", Project = "T",
        MepDevices = [new MepDeviceRow { FrontFace = true, X = 500, Y = 2400 }]
    };

    [Fact]
    public void NewWallUsesRequestedDepthsAndColumnEndFollowsStart()
    {
        var form = CreateForm();
        form.Thickness = 294;
        form.AddColumnCommand.Execute(null);
        var column = Assert.Single(form.Columns);
        var changed = new List<string?>();
        column.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        column.StartX = 125.5;
        Assert.Contains(nameof(column.EndX), changed);
        Assert.Equal(125.5, column.EndX);
        form.AddBottomKeyCommand.Execute(null);
        form.AddTopKeyCommand.Execute(null);
        form.AddPositioningHoleCommand.Execute(null);
        Assert.Equal(50, Assert.Single(form.PositioningHoles).Y);
        var json = JObject.Parse(form.Build());
        var steel = json["steelFrameColumns"]![0]!;
        Assert.Equal(2874.5, (double)steel["startPoint"]!["x"]!);
        Assert.Equal(2874.5, (double)steel["endPoint"]!["x"]!);
        Assert.Equal(244, (int)json["positioningHoles"]!["points"]![0]!["y"]!);
        Assert.Equal(169, (int)json["bendingKeys"]!["points"]![0]!["y"]!);
        Assert.Equal(174, (int)json["topPlate"]![0]!["studs"]!["points"]![0]!["y"]!);

        form.PositioningHoles[0].Y = 0;
        form.BottomKeyY = 35;
        form.TopKeyY = 145;
        var edit = new TaskWallForm(new BimWallEditorV000(), form.Build());
        edit.AddPositioningHoleCommand.Execute(null);
        Assert.Equal(new double[] { 0, 50 }, edit.PositioningHoles.Select(p => p.Y));
        Assert.Equal((35d, 145d), (edit.BottomKeyY, edit.TopKeyY));
    }

    [Fact]
    public void FrontDrawingStudsMirrorXAndConvertSurfaceDistanceToBimY()
    {
        var form = CreateForm();
        form.BottomKeyY = 35;
        form.AddBottomKeyCommand.Execute(null);
        form.BottomKeyXs[0].X = 120;
        form.AddBottomKeyCommand.Execute(null);
        form.BottomKeyXs[1].X = 950;
        form.TopKeyY = 145;
        form.AddTopKeyCommand.Execute(null);
        form.TopKeyXs[0].X = 410;

        var raw = form.Build();
        var json = JObject.Parse(raw);
        var bottom = json["bendingKeys"]!["points"]!;
        Assert.Equal(new[] { 2880, 2050 }, bottom.Select(p => (int)p["x"]!));
        Assert.All(bottom, p => Assert.Equal(165, (int)p["y"]!));
        var top = json["topPlate"]![0]!["studs"]!["points"]![0]!;
        Assert.Equal(2590, (int)top["x"]!);
        Assert.Equal(55, (int)top["y"]!);
        Assert.Equal(2800, (int)top["z"]!);

        var edit = new TaskWallForm(new BimWallEditorV000(), raw);
        Assert.Equal(120, edit.BottomKeyXs[0].X);
        Assert.Equal(35, edit.BottomKeyY);
        Assert.Equal(410, edit.TopKeyXs[0].X);
        Assert.Equal(145, edit.TopKeyY);
        edit.SwitchMode(CoordinateSystem.Original);
        Assert.True(JToken.DeepEquals(json, JObject.Parse(edit.Build())));
        edit.SwitchMode(CoordinateSystem.Drawing);
        Assert.True(JToken.DeepEquals(json, JObject.Parse(edit.Build())));
    }

    [Fact]
    public void DrawingToBimToOfflineToolStart()
    {
        var form = CreateForm();
        Assert.True(form.IsDrawing);
        var raw = form.Build();
        var position = JObject.Parse(raw)["mepDevices"]![0]!["position"]!;
        Assert.Equal(2500, (int)position["x"]!);
        Assert.Equal(400, (int)position["y"]!);
        var preview = new WallCoordinatePreview(new BimWallMapperFactory(NullLogger<BimWallMapperFactory>.Instance));
        var views = preview.Map(raw);
        var box = Assert.Single(views.Drawing.Features.OfType<Pocket>(), p => p.PocketType == PocketType.SwitchBox);
        Assert.Equal(500, box.LocalPos.X);
        Assert.Equal(2400, box.LocalPos.Y);
        var groups = WallPlcConverter.ConvertGrouped(views.Drawing,
            views.Drawing.Features.Where(f => FeatureSideClassifier.IsFront(f, views.Drawing.Thickness)).ToList(), 1);
        var instruction = Assert.Single(groups.Single(g => g.HandlerName == "BoxHandler").Instructions);
        Assert.Equal(500 - box.Length/2, instruction.X0);
        Assert.Equal(2400 - box.Width/2, instruction.Y0);
        Assert.Equal(2500, views.Original.Features.OfType<Pocket>().Single().LocalPos.X);
        form.Length = 3200;
        Assert.Equal(2700, (int)JObject.Parse(form.Build())["mepDevices"]![0]!["position"]!["x"]!);
        form.Height = 500;
        Assert.Throws<InvalidOperationException>(() => form.Build());
    }

    [Theory]
    [InlineData("0.0.0", "bendingKeys")]
    [InlineData("0.0.1", "shearKeys")]
    [InlineData("0.0.2", "shearKeys")]
    public void BothFormModesEditSurfaceDistancesAndUseCurrentThickness(string version, string bottomKey)
    {
        var form = CreateForm();
        form.MepDevices.Clear();
        form.Thickness = 294;
        form.AddBottomKeyCommand.Execute(null);
        form.AddTopKeyCommand.Execute(null);
        form.AddPositioningHoleCommand.Execute(null);
        form.AddPositioningHoleCommand.Execute(null);
        form.PositioningHoles[1].X = 100;
        form.PositioningHoles[1].Y = 12.5;
        var source = JObject.Parse(form.Build());
        source["schema"] = source.Value<string>("schema")!.Replace("0.0.0", version);
        if (bottomKey != "bendingKeys")
        {
            source[bottomKey] = source["bendingKeys"];
            source.Remove("bendingKeys");
        }
        var editor = new BimWallEditorRegistry(NullLogger<BimWallEditorRegistry>.Instance).Resolve(version)!;
        var edit = new TaskWallForm(editor, source.ToString());
        edit.SwitchMode(CoordinateSystem.Original);
        Assert.Equal((125d, 120d), (edit.BottomKeyY, edit.TopKeyY));
        Assert.Equal(new[] { 50d, 12.5d }, edit.PositioningHoles.Select(h => h.Y));
        Assert.True(JToken.DeepEquals(source, JObject.Parse(edit.Build())));

        edit.BottomKeyY = 0;
        edit.TopKeyY = 294;
        edit.PositioningHoles[0].Y = 294;
        var json = JObject.Parse(edit.Build());
        Assert.Equal(294, (int)json[bottomKey]!["points"]![0]!["y"]!);
        Assert.Equal(0, (int)json["topPlate"]![0]!["studs"]!["points"]![0]!["y"]!);
        Assert.Equal(new[] { 0d, 281.5d }, json["positioningHoles"]!["points"]!.Select(h => (double)h["y"]!));
        edit.SwitchMode(CoordinateSystem.Drawing);
        Assert.True(JToken.DeepEquals(json, JObject.Parse(edit.Build())));

        form.Thickness = 300;
        json = JObject.Parse(form.Build());
        Assert.Equal(175, (int)json["bendingKeys"]!["points"]![0]!["y"]!);
        Assert.Equal(180, (int)json["topPlate"]![0]!["studs"]!["points"]![0]!["y"]!);
        Assert.Equal(new[] { 250d, 287.5d }, json["positioningHoles"]!["points"]!.Select(h => (double)h["y"]!));
    }

    [Fact]
    public void ExistingFixtureRetainsBothInstructionSequences()
    {
        var raw = System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "Wall1.mjson"));
        var preview = new WallCoordinatePreview(new BimWallMapperFactory(NullLogger<BimWallMapperFactory>.Instance));
        var mapped = preview.Map(raw);
        CncStation.MomWallData.MomWall Copy()
        {
            var wall = System.Text.Json.JsonSerializer.Deserialize<CncStation.MomWallData.MomWall>(
                mapped.MomJson, SharedJsonOptions.Instance)!;
            foreach (var f in wall.Features) f.RestoreFaceFromInitialSide();
            return wall;
        }
        var front = Copy();
        front.ApplyOriginTransform();
        var ids = front.Features.Where(f => !FeatureSideClassifier.IsFront(f, front.Thickness)).Select(f => f.Id).ToHashSet();
        var back = Copy();
        back.ApplyFlipAroundY();
        back.ApplyOriginTransform();
        var expectedFront = WallPlcConverter.ConvertGrouped(front,
            front.Features.Where(f => FeatureSideClassifier.IsFront(f, front.Thickness)).ToList(), 1);
        var expectedBack = WallPlcConverter.ConvertGrouped(back, back.Features.Where(f => ids.Contains(f.Id)).ToList(), 5);
        var actual = mapped.Machining.Generate();
        Assert.Equal(expectedFront.SelectMany(g => g.Instructions), actual.FrontGroups.SelectMany(g => g.Instructions));
        Assert.Equal(expectedBack.SelectMany(g => g.Instructions), actual.BackGroups.SelectMany(g => g.Instructions));
    }

    [Fact]
    public void EditingPreservesOriginalAndLocksUncalibratedRear()
    {
        var form = CreateForm();
        form.MepDevices[0].FrontFace = false;
        Assert.Throws<InvalidOperationException>(() => form.Build());
        Assert.Throws<InvalidOperationException>(() => form.SwitchMode(CoordinateSystem.Original));
        form.MepDevices[0].FrontFace = true;
        form.SwitchMode(CoordinateSystem.Original);
        form.MepDevices[0].X = 0.123456;
        form.MepDevices[0].FrontFace = false;
        var raw = form.Build();
        var edit = new TaskWallForm(new BimWallEditorV000(), raw);
        for (int i=0; i<20; i++)
        {
            edit.SwitchMode(CoordinateSystem.Original);
            edit.SwitchMode(CoordinateSystem.Drawing);
        }
        Assert.False(edit.IsDirty);
        Assert.True(JToken.DeepEquals(JObject.Parse(raw), JObject.Parse(edit.Build())));
        edit.MepDevices[0].Y += 10;
        Assert.Throws<InvalidOperationException>(() => edit.Build());
    }

    [Theory]
    [InlineData("0.0.0")]
    [InlineData("0.0.1")]
    [InlineData("0.0.2")]
    public void OnlyChangedCoordinatesArePatched(string version)
    {
        var source = JObject.Parse(CreateForm().Build());
        source["schema"] = source["schema"]!.ToString().Replace("0.0.0", version);
        var position = source["mepDevices"]![0]!["position"]!;
        position["metadata"] = "keep";
        if (version == "0.0.2") { position["z"] = 400; position["y"] = 150; }
        IBimWallEditor adapter = version switch
        {
            "0.0.0" => new BimWallEditorV000(), "0.0.1" => new BimWallEditorV001(), _ => new BimWallEditorV002()
        };
        var edit = new TaskWallForm(adapter, source.ToString());
        Assert.Equal(500, edit.MepDevices[0].X);
        Assert.Equal(2400, edit.MepDevices[0].Y);
        edit.MepDevices[0].X = 620;
        position["x"] = 2380f;
        Assert.True(JToken.DeepEquals(source, JObject.Parse(edit.Build())));
        if (version == "0.0.2")
        {
            edit.MepDevices[0].Y = 2790;
            Assert.Throws<InvalidOperationException>(() => edit.Build());
        }
    }

    [Fact]
    public void OffsetElevationDoesNotRotateThicknessOrReorderCables()
    {
        var input = new ManualWallConfig
        {
            MinX = -100, MinZ = 50, Length = 3000, Height = 2800, Thickness = 200,
            Columns = [new() { StartX = 200, EndX = 200, StartZ = 60, EndZ = 2600 }],
            MepCables = [new() { Points = [new() { X = 100, Y = 120 }, new() { X = 140, Y = 210 }] }],
            PositioningHoles = [new() { X = 120, Y = 36 }], BottomKeyXs = [80], TopKeyXs = [160], BracingXs = [200],
            RebarGroups = [new() { X1=0, X2=200, FixedZ=300, ArrayDirection=RebarArrayDirection.Z, ArrayCount=3, ArraySpacing=120 }]
        };
        var converter = new ManualWallCoordinateConverter();
        var result = converter.ToOriginal(input);
        Assert.Equal(2680, result.PositioningHoles[0].X);
        Assert.Equal(36, result.PositioningHoles[0].Y);
        Assert.Equal(300, result.Columns[0].StartZ);
        Assert.Equal(2780, result.MepCables[0].Points[0].Y);
        Assert.Equal(2660, result.MepCables[0].Points[1].X);
        Assert.Equal(-120, result.RebarGroups[0].ArraySpacing);
        Assert.Equal(2600, result.RebarGroups[0].FixedZ);
        Assert.True(JToken.DeepEquals(JObject.FromObject(input), JObject.FromObject(converter.ToDrawing(result))));
    }
}
