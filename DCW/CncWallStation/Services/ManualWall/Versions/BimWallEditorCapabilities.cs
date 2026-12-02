namespace CncWallStation.Services.ManualWall.Versions
{
    /// <summary>
    /// 某一 BimWallJson 版本在「手动创建」表单中允许编辑的能力集合。
    ///
    /// 设计目的：不同版本的特征结构差异较大（例如 V001/V002 无钢柱起止点、
    /// 无斜撑位置数据），表单需要据此裁剪可编辑页签，避免把版本规则之外的数据
    /// 写回 JSON 造成加工结果偏差。
    /// </summary>
    public sealed class BimWallEditorCapabilities
    {
        /// <summary>是否允许编辑钢柱</summary>
        public bool EditColumns { get; init; }

        /// <summary>钢柱是否允许编辑起止 Z（仅 V000 有起止点结构）</summary>
        public bool EditColumnStartEndZ { get; init; }

        /// <summary>是否允许编辑斜撑位置</summary>
        public bool EditBracing { get; init; }

        /// <summary>是否允许编辑底部剪力钉</summary>
        public bool EditBottomKeys { get; init; }

        /// <summary>是否允许编辑顶部剪力钉</summary>
        public bool EditTopKeys { get; init; }

        /// <summary>是否允许编辑钢筋</summary>
        public bool EditRebars { get; init; }

        /// <summary>是否允许编辑定位孔</summary>
        public bool EditPositioningHoles { get; init; }

        /// <summary>是否允许编辑 MEP 设备</summary>
        public bool EditMepDevices { get; init; }

        /// <summary>是否允许编辑 MEP 管线</summary>
        public bool EditMepCables { get; init; }

        /// <summary>
        /// 能力受限说明的本地化键集合（由 ViewModel 翻译后展示给用户）。
        /// </summary>
        public IReadOnlyList<string> DisabledFeatureKeys { get; init; } = Array.Empty<string>();

        /// <summary>所有特征均可编辑（V000 手动墙体）</summary>
        public static BimWallEditorCapabilities V000 { get; } = new()
        {
            EditColumns = true,
            EditColumnStartEndZ = true,
            EditBracing = true,
            EditBottomKeys = true,
            EditTopKeys = true,
            EditRebars = true,
            EditPositioningHoles = true,
            EditMepDevices = true,
            EditMepCables = true
        };

        /// <summary>V001：钢柱仅有原点与高度，无斜撑位置数据</summary>
        public static BimWallEditorCapabilities V001 { get; } = new()
        {
            EditColumns = true,
            EditColumnStartEndZ = false,
            EditBracing = false,
            EditBottomKeys = true,
            EditTopKeys = true,
            EditRebars = true,
            EditPositioningHoles = true,
            EditMepDevices = true,
            EditMepCables = true,
            DisabledFeatureKeys = new[] { "Manual_Cap_ColumnsPartial", "Manual_Cap_Bracing" }
        };

        /// <summary>V002：同 V001，MEP 管线写入 mepCableCutouts</summary>
        public static BimWallEditorCapabilities V002 { get; } = new()
        {
            EditColumns = true,
            EditColumnStartEndZ = false,
            EditBracing = false,
            EditBottomKeys = true,
            EditTopKeys = true,
            EditRebars = true,
            EditPositioningHoles = true,
            EditMepDevices = true,
            EditMepCables = true,
            DisabledFeatureKeys = new[] { "Manual_Cap_ColumnsPartial", "Manual_Cap_Bracing" }
        };

        /// <summary>不支持任何特征编辑（未命中版本时的占位）</summary>
        public static BimWallEditorCapabilities None { get; } = new();
    }
}
