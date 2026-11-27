namespace CncWallStation.Services.ManualWall
{
    /// <summary>
    /// 「手动创建」页面生成 BimWallJson 时使用的默认值集合。
    /// 取值与仓库样例（Resources/TestMjsons/Wall3.mjson）保持一致，
    /// 调整此处即可统一修改所有手动墙体的默认参数。
    /// </summary>
    public static class ManualWallDefaults
    {
        // ── Schema ────────────────────────────────────────────────
        /// <summary>schema 地址（v0.0.0 才会命中 BimWallMapperV000）</summary>
        public const string SchemaUrl =
            "https://proxy.zurutech.online/mjson-schema-public/schemas/v0.0.0/wall_aac.json";

        /// <summary>写入 Wall.SchemaVersion 的版本号</summary>
        public const string SchemaVersion = "0.0.0";

        // ── 产品号 PN（界面不展示，固定默认值）────────────────────
        public const string WallPn = "10001";
        public const string ColumnPn = "10003";
        public const string BaseBracketPn = "10006";
        public const string TopBracketPn = "10005";
        public const string BendingKeyPn = "10016";
        public const string TopPlatePn = "10023";
        public const string StudsPn = "10014";
        public const string RebarPn = "10015";
        public const string BracingCutoutPn = "10030";

        /// <summary>定位孔产品号（与 BendingKey 一致）</summary>
        public const string PositioningHolePn = "10016";

        /// <summary>MEP 电缆产品号（界面不展示，固定默认值）</summary>
        public const string MepCablePn = "MEP_CABLE_5";

        /// <summary>MEP 设备产品号（界面不展示，固定默认值）</summary>
        public const string MepDevicePn = "MEP_DEVICE_8";

        // ── 几何/材料默认值 ──────────────────────────────────────
        /// <summary>AAC 密度</summary>
        public const float AacDensity = 500f;

        /// <summary>钢柱中心 Y 相对墙厚正面的内缩量（Y = 壁厚 - 该值，转换器不使用 Y）</summary>
        public const float ColumnYOffset = 50f;

        /// <summary>钢柱截面尺寸</summary>
        public const float ColumnProfileSize = 100f;

        /// <summary>钢柱截面厚度</summary>
        public const float ColumnProfileThickness = 5f;

        /// <summary>顶板厚度</summary>
        public const float TopPlateProfileThickness = 9f;

        /// <summary>剪力钉孔径</summary>
        public const float StudHoleDiameter = 12f;

        /// <summary>定位孔孔径（与 PLC 定位孔钻 Φ25 对齐）</summary>
        public const float PositioningHoleDiameter = 25f;

        // ── MEP 电缆节点类型（与 BimMepCablePointXyDto.Type 对齐）──
        /// <summary>普通节点（直线段）</summary>
        public const string MepPointTypeNormal = "";
        /// <summary>拐角节点（R60 圆角）</summary>
        public const string MepPointTypeCorner = "corner";
        /// <summary>华夫盒节点（仅端点）</summary>
        public const string MepPointTypeWaffleBox = "waffleBox";
        /// <summary>设备节点（仅端点）</summary>
        public const string MepPointTypeDevice = "device";
        /// <summary>穿出节点（普通直线段处理）</summary>
        public const string MepPointTypePiercing = "piercing";

        /// <summary>钢筋直径（转换器不参与加工，仅记录）</summary>
        public const float RebarDiameter = 6f;

        /// <summary>横向钢筋槽深</summary>
        public const float RebarHorizontalDepth = 29f;

        /// <summary>纵向钢筋槽深</summary>
        public const float RebarVerticalDepth = 35f;

        /// <summary>钢筋距加工面的边距（顶面 Y = 厚 - 该值，底面 Y = 该值）</summary>
        public const float RebarSurfaceOffset = 35f;

        /// <summary>钢柱左右侧判定阈值（与 PropertyConverter.DetermineColumnSide 一致）</summary>
        public const float ColumnEdgeThreshold = 100f;

        /// <summary>坐标比较容差（mm）</summary>
        public const float CoordinateTolerance = 1e-3f;

        /// <summary>按墙厚计算顶板宽度：&lt;200 → 140，否则 240</summary>
        public static float GetTopPlateWidth(float thickness) => thickness < 200f ? 140f : 240f;

        /// <summary>按加工面计算钢筋 Y 坐标</summary>
        public static float GetRebarY(float thickness, bool topFace) =>
            topFace ? thickness - RebarSurfaceOffset : RebarSurfaceOffset;
    }
}
