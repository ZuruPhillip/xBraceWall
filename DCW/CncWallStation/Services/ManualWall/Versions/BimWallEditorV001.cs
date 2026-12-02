using BimWallData.Public;
using BimWallData.V001;
using CncWallStation.Models.Enums;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CncWallStation.Services.ManualWall.Versions
{
    /// <summary>
    /// V001（v0.0.1）编辑器。
    ///
    /// 结构差异（相对 V000）：
    ///   • 钢柱：columnAssemblies（pn / height / origin-xyz），无起止点；
    ///   • 底部剪力钉：shearKeys.points；
    ///   • 无 topPlate[].bracingCutouts，转换器按固定位置生成斜撑 → 斜撑页签禁用；
    ///   • 其余特征（topPlate.studs / rebars / positioningHoles / mepDevices / mepCables）与 V000 同义。
    ///
    /// 写回采用补丁方式，仅替换上述节点，faceFinishes / xps / openingHoles /
    /// waffleSlabLinks / proppingConnectors 等字段原样保留。
    /// </summary>
    public class BimWallEditorV001 : IBimWallEditor
    {
        public virtual string Version => "0.0.1";

        public virtual BimWallEditorCapabilities Capabilities => BimWallEditorCapabilities.V001;

        // ══════════════════════════════════════════════════════════
        //  读取
        // ══════════════════════════════════════════════════════════

        public virtual ManualWallConfig Read(string json)
        {
            var dto = Deserialize<BimWallDtoV001>(json);
            var config = CreateConfig(dto.Id, dto.CoreThickness, dto.WallType, dto.IsOutsideWall);

            ManualWallFeatureReaders.ReadSize(config, dto.CoreHeight, dto.AacWallElevation?.Contour);

            var columns = new List<(PointXyzDto? Origin, float Height)>();
            foreach (var column in dto.ColumnAssemblies ?? Enumerable.Empty<BimColumnAssemblyDtoV001>())
                columns.Add((column?.Origin, column?.Height ?? 0f));
            ManualWallFeatureReaders.ReadColumns(config, columns);

            ManualWallFeatureReaders.ReadShearKeys(config, dto.ShearKeys?.Points);
            ManualWallFeatureReaders.ReadStuds(config, CollectStudPoints(dto.TopPlate));
            ManualWallFeatureReaders.ReadPositioningHoles(config, dto.PositioningHoles?.Points);
            ManualWallFeatureReaders.ReadRebarGroups(config, CollectRods(dto.Rebars?.Rods));

            ReadMep(dto, config);

            return config;
        }

        /// <summary>V001 MEP：设备与电缆结构同 V000（frontFace + position-xy + type）</summary>
        protected virtual void ReadMep(BimWallDtoV001 dto, ManualWallConfig config)
        {
            var devices = new List<(bool FrontFace, float X, float Y)>();
            foreach (var device in dto.MepDevices ?? Enumerable.Empty<BimMepDeviceDtoV001>())
            {
                if (device?.Position == null) continue;
                devices.Add((device.FrontFace, device.Position.X, device.Position.Y));
            }
            ManualWallFeatureReaders.ReadMepDevices(config, devices);

            var cables = new List<IReadOnlyList<(bool FrontFace, float X, float Y, string? Type)>>();
            foreach (var cable in dto.MepCables ?? Enumerable.Empty<BimMepCableDtoV001>())
            {
                if (cable?.Points == null) continue;

                var points = new List<(bool FrontFace, float X, float Y, string? Type)>();
                foreach (var point in cable.Points)
                {
                    if (point?.Position == null) continue;
                    points.Add((point.FrontFace, point.Position.X, point.Position.Y, point.Type));
                }

                if (points.Count > 0)
                    cables.Add(points);
            }
            ManualWallFeatureReaders.ReadMepCables(config, cables);
        }

        // ══════════════════════════════════════════════════════════
        //  写回
        // ══════════════════════════════════════════════════════════

        public virtual string Write(string sourceJson, ManualWallConfig config)
        {
            var root = BimWallJsonPatchWriter.Parse(sourceJson);

            BimWallJsonPatchWriter.WriteCommon(root, config);
            BimWallJsonPatchWriter.WriteColumns(root, config);
            BimWallJsonPatchWriter.WriteShearKeys(root, config);
            BimWallJsonPatchWriter.WriteStuds(root, config);
            BimWallJsonPatchWriter.WriteRebars(root, config);
            BimWallJsonPatchWriter.WritePositioningHoles(root, config);
            WriteMep(root, config);

            var json = root.ToString(Formatting.Indented);
            ValidateOutput(json);

            return json;
        }

        /// <summary>V001 MEP 写回：mepDevices + mepCables</summary>
        protected virtual void WriteMep(JObject root, ManualWallConfig config)
        {
            BimWallJsonPatchWriter.WriteMepDevicesV001(root, config);
            BimWallJsonPatchWriter.WriteMepCablesV001(root, config);
        }

        /// <summary>写回后按版本 DTO 做强校验（id / schema / 轮廓 / 板厚）</summary>
        protected virtual void ValidateOutput(string json)
        {
            try
            {
                Deserialize<BimWallDtoV001>(json).Validate();
            }
            catch (ArgumentException ex)
            {
                throw new InvalidOperationException($"生成 v{Version} BimJson 校验失败：{ex.Message}", ex);
            }
        }

        // ══════════════════════════════════════════════════════════
        //  校验
        // ══════════════════════════════════════════════════════════

        public List<string> Validate(ManualWallConfig config) =>
            ManualWallValidator.Validate(config, Capabilities);

        // ══════════════════════════════════════════════════════════
        //  辅助
        // ══════════════════════════════════════════════════════════

        /// <summary>反序列化，并把 JSON 异常统一转成可读的业务异常</summary>
        protected static T Deserialize<T>(string json) where T : class
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new InvalidOperationException("BimJson 内容为空");

            try
            {
                return JsonConvert.DeserializeObject<T>(json)
                       ?? throw new InvalidOperationException("BimJson 解析结果为空");
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException($"BimJson 解析失败：{ex.Message}", ex);
            }
        }

        protected static ManualWallConfig CreateConfig(
            string? wallId, float coreThickness, string? wallType, bool isOutsideWall) => new()
        {
            WallId = wallId ?? string.Empty,
            Thickness = coreThickness,
            WallType = WallTypeExtensions.FromJsonValue(wallType),
            IsOutsideWall = isOutsideWall
        };

        protected static IEnumerable<PointXyzDto?> CollectStudPoints(List<BimTopPlateDtoV001>? topPlates)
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

        protected static IEnumerable<(PointXyzDto? Start, PointXyzDto? End)> CollectRods(
            List<BimRodDtoV001>? rods)
        {
            if (rods == null)
                yield break;

            foreach (var rod in rods)
                yield return (rod?.StartPoint, rod?.EndPoint);
        }
    }
}
