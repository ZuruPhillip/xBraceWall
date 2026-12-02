namespace CncWallStation.Services.ManualWall.Versions
{
    /// <summary>
    /// 某一 BimWallJson 版本的编辑器适配器：
    /// 负责「JSON → 统一编辑模型」的反解，以及「统一编辑模型 → 同版本 JSON」的写回。
    ///
    /// 约定：
    ///   • <see cref="Read"/> 失败时抛出 <see cref="InvalidOperationException"/>；
    ///   • <see cref="Write"/> 只修改表单可映射的节点，未映射字段必须原样保留；
    ///   • <see cref="Write"/> 内部应完成一次版本 DTO 合法性自检。
    /// </summary>
    public interface IBimWallEditor
    {
        /// <summary>版本号（不含 v 前缀，如 "0.0.1"）</summary>
        string Version { get; }

        /// <summary>该版本在表单中允许编辑的能力</summary>
        BimWallEditorCapabilities Capabilities { get; }

        /// <summary>把该版本的 BimJson 反解为统一编辑模型</summary>
        ManualWallConfig Read(string json);

        /// <summary>把编辑模型按该版本规则补丁写回原始 JSON</summary>
        string Write(string sourceJson, ManualWallConfig config);

        /// <summary>按该版本能力校验编辑模型，返回错误信息列表（为空表示通过）</summary>
        List<string> Validate(ManualWallConfig config);
    }
}
