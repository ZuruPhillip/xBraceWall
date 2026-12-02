using CncWallStation.Services.ManualWall;
using CncWallStation.Services.ManualWall.Versions;
using CncWallStation.VersionMappers;
using Newtonsoft.Json.Linq;

var failures = new List<string>();

void Check(bool ok, string name)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
    if (!ok) failures.Add(name);
}

float F(JToken? token) => token == null ? float.NaN : token.Value<float>();

var v000Editor = new BimWallEditorV000();
var v001Editor = new BimWallEditorV001();
var v002Editor = new BimWallEditorV002();

// ══════════════ V000 ══════════════
var v000Json = V000Json();
var cfg0 = v000Editor.Read(v000Json);
Check(MathF.Abs(cfg0.Length - 4000f) < 0.01f, "V000 read length");
Check(MathF.Abs(cfg0.Height - 2800f) < 0.01f, "V000 read height");
Check(cfg0.Columns.Count == 2, "V000 read columns");
Check(cfg0.BottomKeyXs.Count == 2, "V000 read bending keys");
Check(cfg0.TopKeyXs.Count == 2, "V000 read top studs");
Check(cfg0.BracingXs.Count == 1, "V000 read bracing");
Check(cfg0.PositioningHoles.Count == 1, "V000 read holes");
Check(cfg0.MepCables.Count == 1, "V000 read mep cables");
Check(v000Editor.Validate(cfg0).Count == 0, "V000 validate clean");

cfg0.Length = 4200f;
cfg0.TopKeyXs.Add(1500f);
cfg0.PositioningHoles.Add(new ManualPositioningHoleConfig { X = 999f, Y = 150f });

var out0 = v000Editor.Write(v000Json, cfg0);
var jo0 = JObject.Parse(out0);

Check((string?)jo0["schema"] == "https://example/schemas/v0.0.0/wall_aac.json", "V000 schema preserved");
Check(jo0["openingHoles"] != null, "V000 openingHoles preserved");
var contour0 = (JArray)jo0["aacWallElevation"]!["contour"]!;
Check(contour0.Count == 4, "V000 contour is rectangle");
Check(MathF.Abs(F(contour0[2]!["x"]) - 4200f) < 0.01f, "V000 contour width updated");
Check(((JArray)jo0["positioningHoles"]!["points"]!).Count == 2, "V000 holes updated");
Check(((JArray)jo0["topPlate"]![0]!["studs"]!["points"]!).Count == 3, "V000 studs updated");
Check(jo0["topPlate"]![0]!["bracingCutouts"] != null, "V000 bracing preserved");
Check(((JArray)jo0["bendingKeys"]!["points"]!).Count == 2, "V000 bending keys preserved");

var round0 = v000Editor.Read(out0);
Check(MathF.Abs(round0.Length - 4200f) < 0.01f, "V000 round-trip length");
Check(round0.TopKeyXs.Count == 3, "V000 round-trip studs");
new BimWallMapperV000().Map(out0);
Check(true, "V000 map after patch");

// ══════════════ V001 ══════════════
var v001Json = V001Json();
var cfg1 = v001Editor.Read(v001Json);
Check(MathF.Abs(cfg1.Length - 4000f) < 0.01f, "V001 read length");
Check(cfg1.Columns.Count == 2, "V001 read columns");
Check(cfg1.BottomKeyXs.Count == 2, "V001 read shear keys");
Check(cfg1.TopKeyXs.Count == 2, "V001 read top studs");
Check(cfg1.BracingXs.Count == 0, "V001 read bracing empty");
Check(cfg1.MepDevices.Count == 1, "V001 read devices");
Check(cfg1.MepCables.Count == 1, "V001 read cables");
Check(!v001Editor.Capabilities.EditBracing, "V001 capability: bracing off");
Check(v001Editor.Validate(cfg1).Count == 0, "V001 validate clean");

cfg1.Thickness = 200f;
cfg1.BottomKeyXs.Add(1800f);
cfg1.TopKeyXs.Add(2000f);
cfg1.MepCables[0].Points.Add(new ManualMepCablePointConfig
{
    FrontFace = true,
    X = 500f,
    Y = 200f,
    Type = ManualWallDefaults.MepPointTypeNormal
});

var out1 = v001Editor.Write(v001Json, cfg1);
var jo1 = JObject.Parse(out1);

Check((string?)jo1["schema"] == "https://example/schemas/v0.0.1/wall_aac.json", "V001 schema preserved");
Check(jo1["faceFinishes"] != null, "V001 faceFinishes preserved");
Check(jo1["openingHoles"] != null, "V001 openingHoles preserved");
Check(((JArray)jo1["shearKeys"]!["points"]!).Count == 3, "V001 shear keys updated");
Check(((JArray)jo1["topPlate"]![0]!["studs"]!["points"]!).Count == 3, "V001 studs updated");
Check(((JArray)jo1["mepCables"]![0]!["points"]!).Count == 3, "V001 cables updated");
Check(jo1["columnAssemblies"]![0]!["height"]!.Value<float>() > 0f, "V001 column height written");

var round1 = v001Editor.Read(out1);
Check(round1.BottomKeyXs.Count == 3, "V001 round-trip shear keys");
Check(round1.MepCables.Count == 1 && round1.MepCables[0].Points.Count == 3, "V001 round-trip cables");
new BimWallMapperV001().Map(out1);
Check(true, "V001 map after patch");

// ══════════════ V002 ══════════════
var v002Json = V002Json();
var cfg2 = v002Editor.Read(v002Json);
Check(MathF.Abs(cfg2.Length - 4000f) < 0.01f, "V002 read length");
Check(cfg2.MepCables.Count == 1, "V002 read cutout as cable");
Check(cfg2.MepDevices.Count == 1, "V002 read devices");
Check(v002Editor.Validate(cfg2).Count == 0, "V002 validate clean");

cfg2.TopKeyXs.Add(2200f);
cfg2.MepCables[0].Points.Add(new ManualMepCablePointConfig
{
    FrontFace = true,
    X = 700f,
    Y = 500f,
    Type = ManualWallDefaults.MepPointTypeNormal
});

var out2 = v002Editor.Write(v002Json, cfg2);
var jo2 = JObject.Parse(out2);

Check((string?)jo2["schema"] == "https://example/schemas/v0.0.2/wall_aac.json", "V002 schema preserved");
Check(jo2["faceFinishes"] != null, "V002 faceFinishes preserved");
Check(jo2["mepCables"] != null, "V002 mepCables untouched");
Check(((JArray)jo2["mepCableCutouts"]!).Count == 1, "V002 cutouts count");
Check(((JArray)jo2["mepCableCutouts"]![0]!["points"]!).Count == 3, "V002 cutout points updated");
Check(jo2["mepCableCutouts"]![0]!["width"]!.Value<float>() > 0f, "V002 cutout width preserved");
Check(((JArray)jo2["topPlate"]![0]!["studs"]!["points"]!).Count == 3, "V002 studs updated");

var round2 = v002Editor.Read(out2);
Check(round2.MepCables.Count == 1 && round2.MepCables[0].Points.Count == 3, "V002 round-trip cutouts");
new BimWallMapperV002().Map(out2);
Check(true, "V002 map after patch");

// ══════════════ 新建墙体（无原始 JSON）══════════════
var newConfig = new ManualWallConfig
{
    WallId = "T-NEW",
    Length = 3000f,
    Height = 2800f,
    Thickness = 200f,
    Floor = 1,
    WallType = CncWallStation.Models.Enums.WallType.AacWall
};
var newJson = v000Editor.Write(null!, newConfig);
var jo3 = JObject.Parse(newJson);
Check((string?)jo3["schema"] == ManualWallDefaults.SchemaUrl, "V000 new wall schema");
new BimWallMapperV000().Map(newJson);
Check(true, "V000 new wall map");

Console.WriteLine();
Console.WriteLine(failures.Count == 0 ? "ALL CHECKS PASSED" : $"FAILED: {string.Join(", ", failures)}");
return failures.Count == 0 ? 0 : 1;

static string V000Json() => """
{
  "schema": "https://example/schemas/v0.0.0/wall_aac.json",
  "id": "T-V000",
  "pn": "10000",
  "wallType": "CrossBraceWall",
  "aacDensity": 500.0,
  "coreHeight": 2800.0,
  "coreThickness": 200.0,
  "isOutsideWall": true,
  "aacWallElevation": { "contour": [ {"x":0,"y":0}, {"x":0,"y":2800}, {"x":4000,"y":2800}, {"x":4000,"y":0} ] },
  "aacSlices": [ { "id": "T-V000_s0", "pn": "10001", "sliceColumn": 0,
      "contour": [ {"x":0,"y":0}, {"x":0,"y":2800}, {"x":4000,"y":2800}, {"x":4000,"y":0} ] } ],
  "steelFrameColumns": [
    { "pn":"10010", "startPoint":{"x":0,"y":150,"z":0}, "endPoint":{"x":0,"y":150,"z":2800},
      "height":2800, "profileSize":100, "profileThickness":3, "rotation":0,
      "leftRightSide":1, "frontBackSide":1, "baseBracket":{"pn":"10011"}, "topBracket":{"pn":"10012"}, "xpsPn":"" },
    { "pn":"10010", "startPoint":{"x":4000,"y":150,"z":0}, "endPoint":{"x":4000,"y":150,"z":2800},
      "height":2800, "profileSize":100, "profileThickness":3, "rotation":0,
      "leftRightSide":3, "frontBackSide":1, "baseBracket":{"pn":"10011"}, "topBracket":{"pn":"10012"}, "xpsPn":"" }
  ],
  "bendingKeys": { "pn":"10020", "points":[ {"x":200,"y":150}, {"x":1000,"y":150} ] },
  "topPlate": [ { "pn":"10013", "startPoint":{"x":0,"y":60,"z":2800}, "endPoint":{"x":4000,"y":60,"z":2800},
      "position":{"x":0,"y":200,"z":2800}, "width":140, "profileThickness":5,
      "studs": { "pn":"10014", "holeDiameter":12, "points":[ {"x":200,"y":150,"z":2800}, {"x":1000,"y":150,"z":2800} ] },
      "bracingCutouts": [ { "pn":"10030", "points":[ {"x":500,"y":60,"z":2800} ] } ] } ],
  "openingHoles": [ { "uuid":"win-1" } ],
  "mepDevices": [ { "pn":"10016", "frontFace":true, "position":{"x":500,"y":1200} } ],
  "mepCables": [ { "pn":"10017", "hash":0, "points":[
      {"frontFace":true,"position":{"x":100,"y":200},"type":"normal"},
      {"frontFace":true,"position":{"x":300,"y":200},"type":"normal"} ] } ],
  "rebars": { "pn":"10015", "diameter":6, "horizontalDepth":20, "verticalDepth":20, "rods":[
      {"startPoint":{"x":100,"y":190,"z":0},"endPoint":{"x":100,"y":190,"z":2800},"startThreading":false,"endThreading":false} ] },
  "positioningHoles": { "pn":"10020", "holeDiameter":25, "points":[ {"x":300,"y":150,"z":0} ] },
  "xps": [ { "pn":"10040" } ],
  "tensionTie": { "pn":"10041" }
}
""";

static string V001Json() => """
{
  "schema": "https://example/schemas/v0.0.1/wall_aac.json",
  "id": "T-V001",
  "pn": "10000",
  "wallType": "CrossBraceWall",
  "aacDensity": 500.0,
  "coreHeight": 2800.0,
  "coreThickness": 200.0,
  "isOutsideWall": true,
  "aacWallElevation": { "contour": [ {"x":0,"y":0}, {"x":0,"y":2800}, {"x":4000,"y":2800}, {"x":4000,"y":0} ] },
  "columnAssemblies": [
    { "pn":"10010", "height":2800, "origin":{"x":0,"y":150,"z":0} },
    { "pn":"10010", "height":2800, "origin":{"x":4000,"y":150,"z":0} }
  ],
  "shearKeys": { "pn":"10020", "points":[ {"x":200,"y":150,"z":0}, {"x":1000,"y":150,"z":0} ] },
  "topPlate": [ { "pn":"10013", "profileThickness":5,
      "studs": { "pn":"10014", "holeDiameter":12, "points":[ {"x":200,"y":150,"z":2800}, {"x":1000,"y":150,"z":2800} ] } } ],
  "faceFinishes": [ { "pn":"10050" } ],
  "waffleSlabLinks": [ { "pn":"10051" } ],
  "openingHoles": [ { "uuid":"win-1" } ],
  "mepDevices": [ { "pn":"10016", "frontFace":true, "position":{"x":500,"y":1200} } ],
  "mepCables": [ { "pn":"10017", "hash":0, "points":[
      {"frontFace":true,"position":{"x":100,"y":200},"type":"normal"},
      {"frontFace":true,"position":{"x":300,"y":200},"type":"normal"} ] } ],
  "rebars": { "pn":"10015", "diameter":6, "horizontalDepth":20, "verticalDepth":20, "rods":[
      {"startPoint":{"x":100,"y":190,"z":0},"endPoint":{"x":100,"y":190,"z":2800},"startThreading":false,"endThreading":false} ] },
  "positioningHoles": { "pn":"10020", "holeDiameter":25, "points":[ {"x":300,"y":150,"z":0} ] }
}
""";

static string V002Json() => """
{
  "schema": "https://example/schemas/v0.0.2/wall_aac.json",
  "id": "T-V002",
  "pn": "10000",
  "wallType": "CrossBraceWall",
  "aacDensity": 500.0,
  "coreHeight": 2800.0,
  "coreThickness": 200.0,
  "isOutsideWall": true,
  "aacWallElevation": { "contour": [ {"x":0,"y":0}, {"x":0,"y":2800}, {"x":4000,"y":2800}, {"x":4000,"y":0} ] },
  "columnAssemblies": [
    { "pn":"10010", "height":2800, "origin":{"x":0,"y":150,"z":0} },
    { "pn":"10010", "height":2800, "origin":{"x":4000,"y":150,"z":0} }
  ],
  "shearKeys": { "pn":"10020", "points":[ {"x":200,"y":150,"z":0}, {"x":1000,"y":150,"z":0} ] },
  "topPlate": [ { "pn":"10013", "profileThickness":5,
      "studs": { "pn":"10014", "holeDiameter":12, "points":[ {"x":200,"y":150,"z":2800}, {"x":1000,"y":150,"z":2800} ] } } ],
  "faceFinishes": [ { "pn":"10050" } ],
  "mepDevices": [ { "pn":"10016", "position":{"x":500,"y":0,"z":1200} } ],
  "mepCables": [ { "pn":"10017", "points":[
      {"sn":0,"position":{"x":100,"y":0,"z":200}},
      {"sn":1,"position":{"x":300,"y":0,"z":200}} ] } ],
  "mepCableCutouts": [ { "sn":0, "depth":18, "width":30, "points":[
      {"frontFace":true,"position":{"x":100,"y":200},"sn":0,"type":"normal"},
      {"frontFace":true,"position":{"x":300,"y":200},"sn":1,"type":"normal"} ] } ],
  "rebars": { "pn":"10015", "diameter":6, "horizontalDepth":20, "verticalDepth":20, "rods":[
      {"startPoint":{"x":100,"y":190,"z":0},"endPoint":{"x":100,"y":190,"z":2800},"startThreading":false,"endThreading":false} ] },
  "positioningHoles": { "pn":"10020", "holeDiameter":25, "points":[ {"x":300,"y":150,"z":0} ] }
}
""";
