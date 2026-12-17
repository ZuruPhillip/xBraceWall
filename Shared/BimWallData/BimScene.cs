using BimWallData.Public;
using BimWallData.V000;
using BimWallData.V001;
using BimWallData.V002;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Text.RegularExpressions;

namespace BimWallData;

public static class BimScene
{
    public static string Build(string json)
    {
        var doc = JObject.Parse(json.TrimStart('\uFEFF'));
        var schema = (string?)doc["schema"] ?? "";
        var version = Regex.Match(schema, @"(?:^|/)v(\d+\.\d+\.\d+)(?:/|$)").Groups[1].Value;
        BimWallDtoBase wall = version switch
        {
            "0.0.0" => doc.ToObject<BimWallDtoV000>()!,
            "0.0.1" => doc.ToObject<BimWallDtoV001>()!,
            "0.0.2" => doc.ToObject<BimWallDtoV002>()!,
            _ => throw new NotSupportedException($"Unsupported BIM schema: {schema}")
        };
        wall.Validate();
        var slices = new List<object>();
        var slots = new List<object>();
        static object Point(PointXyDto? p) => p is null
            ? throw new JsonException("Missing BIM contour or glue segment point")
            : new { x = p.X, y = p.Y };
        void Slice(List<PointXyDto> contour, int col, string? pn, string? gluePn, IEnumerable<object>? glueSegs)
        {
            if (contour == null || contour.Count < 3) throw new JsonException("Invalid slice contour");
            slices.Add(new { contour = contour.Select(Point), col, pn, gluePn, glueSegs });
        }
        void Rod(PointXyzDto? a, PointXyzDto? b, float horizontalDepth, float verticalDepth, string? pn)
        {
            if (a is null || b is null) throw new JsonException("Missing rebar endpoint");
            slots.Add(new { startX = a.X, startY = a.Y, startZ = a.Z, endX = b.X, endY = b.Y, endZ = b.Z,
                diameter = 8, horizontalDepth, verticalDepth, pn });
        }

        switch (wall)
        {
            case BimWallDtoV000 w:
                foreach (var sl in w.AacSlices ?? [])
                    Slice(sl.Contour, sl.SliceColumn, sl.Id, w.Pn,
                        sl.GlueSegments?.Select(g => new { s = Point(g.StartPoint), e = Point(g.EndPoint) }));
                foreach (var r in w.Rebars?.Rods ?? [])
                    Rod(r.StartPoint, r.EndPoint, w.Rebars!.HorizontalDepth, w.Rebars.VerticalDepth, w.Rebars.Pn);
                break;
            case BimWallDtoV001 w:
                foreach (var sl in w.AacSlices ?? [])
                    Slice(sl.Contour, sl.SliceColumn, sl.Pn ?? sl.Id, sl.GluePn,
                        sl.GlueSegments?.Select(g => new { s = Point(g.StartPoint), e = Point(g.EndPoint) }));
                foreach (var r in w.Rebars?.Rods ?? [])
                    Rod(r.StartPoint, r.EndPoint, w.Rebars!.HorizontalDepth, w.Rebars.VerticalDepth, w.Rebars.Pn);
                break;
            case BimWallDtoV002 w:
                foreach (var sl in w.AacSlices ?? [])
                    Slice(sl.Contour, sl.SliceColumn, sl.Pn ?? sl.Id, sl.GluePn,
                        sl.GlueSegments?.Select(g => new { s = Point(g.StartPoint), e = Point(g.EndPoint) }));
                foreach (var r in w.Rebars?.Rods ?? [])
                    Rod(r.StartPoint, r.EndPoint, w.Rebars!.HorizontalDepth, w.Rebars.VerticalDepth, w.Rebars.Pn);
                break;
        }
        return JsonConvert.SerializeObject(new { wallContour = wall.AacWallElevation.Contour.Select(Point),
            thickness = wall.CoreThickness, slices, rebarSlots = slots });
    }
}
