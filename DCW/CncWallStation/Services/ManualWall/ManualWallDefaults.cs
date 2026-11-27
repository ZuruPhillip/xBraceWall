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
