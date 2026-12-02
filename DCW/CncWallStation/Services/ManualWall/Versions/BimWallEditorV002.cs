using BimWallData.Public;
using BimWallData.V002;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CncWallStation.Services.ManualWall.Versions
{
    /// <summary>
    /// V002（v0.0.2）编辑器。
    ///
    /// 相对 V001 的差异：
    ///   • MEP 设备无 frontFace，position 为 xyz（转换器以 Z 判定加工面）；
    ///   • MEP 管线加工数据来自 mepCableCutouts（depth/width/sn/points），
    ///     mepCables 不参与加工，补丁时保持原样。
    /// </summary>
    public sealed class BimWallEditorV002 : BimWallEditorV001
    {
        public override string Version => "0.0.2";

        public override BimWallEditorCapabilities Capabilities => BimWallEditorCapabilities.V002;

        // ══════════════════════════════════════════════════════════
        //  读取
        // ══════════════════════════════════════════════════════════

        public override ManualWallConfig Read(string json)
        {
            var dto = Deserialize<BimWallDtoV002>(json);
            var config = CreateConfig(dto.Id, dto.CoreThickness, dto.WallType, dto.IsOutsideWall);

            ManualWallFeatureReaders.ReadSize(config, dto.CoreHeight, dto.AacWallElevation?.Contour);

            var columns = new List<(PointXyzDto? Origin, float Height)>();
            foreach (var column in dto.ColumnAssemblies ?? Enumerable.Empty<BimColumnAssemblyDtoV002>())
                columns.Add((column?.Origin, column?.Height ?? 0f));
            ManualWallFeatureReaders.ReadColumns(config, columns);

            ManualWallFeatureReaders.ReadShearKeys(config, dto.ShearKeys?.Points);
            ManualWallFeatureReaders.ReadStuds(config, CollectStudPointsV002(dto.TopPlate));
            ManualWallFeatureReaders.ReadPositioningHoles(config, dto.PositioningHoles?.Points);
            ManualWallFeatureReaders.ReadRebarGroups(config, CollectRodsV002(dto.Rebars?.Rods));

            ReadMepV002(dto, config);

            return config;
        }

        private static void ReadMepV002(BimWallDtoV002 dto, ManualWallConfig config)
        {
            // ── 设备：无 frontFace，position.Z 即立面高度且用于判定加工面 ──
            var faceThreshold = config.Thickness / 2f;
            var devices = new List<(bool FrontFace, float X, float Y)>();

            foreach (var device in dto.MepDevices ?? Enumerable.Empty<BimMepDeviceDtoV002>())
            {
                if (device?.Position == null) continue;
                var z = device.Position.Z;
                devices.Add((z >= faceThreshold, device.Position.X, z));
            }

            ManualWallFeatureReaders.ReadMepDevices(config, devices);

            // ── 管线：加工数据来自 mepCableCutouts；缺失时用 mepCables 兜底展示 ──
            var cables = new List<IReadOnlyList<(bool FrontFace, float X, float Y, string? Type)>>();

            if (dto.MepCableCutouts is { Count: > 0 })
            {
                foreach (var cutout in dto.MepCableCutouts)
                {
                    if (cutout?.Points == null) continue;

                    var points = new List<(bool FrontFace, float X, float Y, string? Type)>();
                    foreach (var point in cutout.Points)
                    {
                        if (point?.Position == null) continue;
                        points.Add((point.FrontFace, point.Position.X, point.Position.Y, point.Type));
                    }

                    if (points.Count > 0)
                        cables.Add(points);
                }
            }
            else if (dto.MepCables != null)
            {
                foreach (var cable in dto.MepCables)
                {
                    if (cable?.Points == null) continue;

                    var points = new List<(bool FrontFace, float X, float Y, string? Type)>();
                    foreach (var point in cable.Points)
                    {
                        if (point?.Position == null) continue;
                        // mepCables 的 position 为 xyz：Y 为墙厚方向，Z 为墙高方向
                        points.Add((true, point.Position.X, point.Position.Z, null));
                    }

                    if (points.Count > 0)
                        cables.Add(points);
                }
            }

            ManualWallFeatureReaders.ReadMepCables(config, cables);
        }

        // ══════════════════════════════════════════════════════════
        //  写回
        // ══════════════════════════════════════════════════════════

        protected override void WriteMep(JObject root, ManualWallConfig config)
        {
            BimWallJsonPatchWriter.WriteMepDevicesV002(root, config);
            BimWallJsonPatchWriter.WriteMepCableCutoutsV002(root, config);
        }

        protected override void ValidateOutput(string json)
        {
            try
            {
                Deserialize<BimWallDtoV002>(json).Validate();
            }
            catch (ArgumentException ex)
            {
                throw new InvalidOperationException($"生成 v{Version} BimJson 校验失败：{ex.Message}", ex);
            }
        }

        // ══════════════════════════════════════════════════════════
        //  辅助
        // ══════════════════════════════════════════════════════════

        private static IEnumerable<PointXyzDto?> CollectStudPointsV002(List<BimTopPlateDtoV002>? topPlates)
        {
            if (topPlates == null)
                yield break;

            foreach (var plate in topPlates)
            {
                if (plate?.Studs?.Points == null)
                    continue;

                foreach (var point in plate.Studs.Points)
                    yield return point;
            }
        }

        private static IEnumerable<(PointXyzDto? Start, PointXyzDto? End)> CollectRodsV002(
            List<BimRodDtoV002>? rods)
        {
            if (rods == null)
                yield break;

            foreach (var rod in rods)
                yield return (rod?.StartPoint, rod?.EndPoint);
        }
    }
}
