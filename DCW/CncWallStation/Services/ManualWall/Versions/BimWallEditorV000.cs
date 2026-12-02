using BimWallData.V000;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CncWallStation.Services.ManualWall.Versions
{
    /// <summary>
    /// V000（v0.0.0）编辑器：全字段可编辑。
    ///
    /// 写回策略：
    ///   • 新建墙体（无原始 JSON）→ <see cref="BimWallJsonBuilder"/> 全量构建，保证结构完整；
    ///   • 已有墙体 → 与原 JSON 补丁写回，保留 openingHoles / xps / tensionTie 等
    ///     表单未覆盖的字段（编辑导入墙体时不丢加工数据）。
    /// </summary>
    public sealed class BimWallEditorV000 : IBimWallEditor
    {
        public string Version => ManualWallDefaults.SchemaVersion;

        public BimWallEditorCapabilities Capabilities => BimWallEditorCapabilities.V000;

        public ManualWallConfig Read(string json) => BimWallJsonParser.Parse(json);

        public string Write(string sourceJson, ManualWallConfig config)
        {
            if (string.IsNullOrWhiteSpace(sourceJson))
                return BimWallJsonBuilder.Build(config);

            var root = BimWallJsonPatchWriter.Parse(sourceJson);

            BimWallJsonPatchWriter.WriteCommon(root, config);
            BimWallJsonPatchWriter.WriteColumnsV000(root, config);
            BimWallJsonPatchWriter.WriteBendingKeysV000(root, config);
            BimWallJsonPatchWriter.WriteTopPlateV000(root, config);
            BimWallJsonPatchWriter.WriteRebars(root, config);
            BimWallJsonPatchWriter.WritePositioningHoles(root, config);
            // V000 的 MEP 设备/电缆结构与 V001 完全一致，直接复用
            BimWallJsonPatchWriter.WriteMepDevicesV001(root, config);
            BimWallJsonPatchWriter.WriteMepCablesV001(root, config);

            var json = root.ToString(Formatting.Indented);

            try
            {
                var dto = JsonConvert.DeserializeObject<BimWallDtoV000>(json)
                          ?? throw new InvalidOperationException("生成 V000 BimJson 解析结果为空");
                dto.Validate();
            }
            catch (ArgumentException ex)
            {
                throw new InvalidOperationException($"生成 v{Version} BimJson 校验失败：{ex.Message}", ex);
            }

            return json;
        }

        public List<string> Validate(ManualWallConfig config) => BimWallJsonBuilder.Validate(config);
    }
}
