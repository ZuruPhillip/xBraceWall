namespace CncWallStation.Services.ManualWall.Versions
{
    /// <summary>
    /// 「手动创建」页面载入一面墙体后的编辑草稿。
    ///
    /// 与 <see cref="ManualWallConfig"/> 的区别：Config 只承载表单可编辑的统一模型，
    /// Draft 额外保留 <see cref="SourceJson"/> 与 <see cref="SchemaVersion"/>，
    /// 使保存时能在原始 JSON 上做版本化补丁写回，从而不丢失表单未覆盖的字段。
    /// </summary>
    public sealed class ManualWallDraft
    {
        /// <summary>统一编辑模型</summary>
        public ManualWallConfig Config { get; init; } = new();

        /// <summary>
        /// 原始 BimJson 的 schema 版本号（如 "0.0.0"/"0.0.1"/"0.0.2"）。
        /// 保存时写回 Wall.SchemaVersion，保证版本不被归一为 V000。
        /// </summary>
        public string SchemaVersion { get; init; } = ManualWallDefaults.SchemaVersion;

        /// <summary>
        /// 载入时的原始 BimJson（补丁写回基线）。新建墙体时为 null。
        /// </summary>
        public string? SourceJson { get; init; }

        /// <summary>该版本的编辑能力</summary>
        public BimWallEditorCapabilities Capabilities { get; init; } = BimWallEditorCapabilities.None;

        /// <summary>是否为新建草稿（无原始 JSON）</summary>
        public bool IsNew => string.IsNullOrWhiteSpace(SourceJson);
    }
}
