using ProductionManager.ManualWall;

namespace ProductionManager.ManualWall
{
    /// <summary>
    /// 钢筋方向
    /// </summary>
    public enum RebarDirection
    {
        /// <summary>横向（沿墙长方向，Z 相同）</summary>
        Horizontal = 0,

        /// <summary>纵向（沿墙高方向，X 相同）</summary>
        Vertical = 1
    }

    /// <summary>
    /// 钢筋加工面
    /// </summary>
    public enum RebarFace
    {
        /// <summary>顶面</summary>
        Top = 0,

        /// <summary>底面</summary>
        Bottom = 1
    }

    /// <summary>
    /// 钢筋阵列方向
    /// </summary>
    public enum RebarArrayDirection
    {
        /// <summary>不阵列（单根）</summary>
        None = 0,

        /// <summary>沿墙长方向阵列</summary>
        X = 1,

        /// <summary>沿墙高方向阵列</summary>
        Z = 2
    }

    /// <summary>
    /// 单根钢柱的录入配置（只录入 X/Z，Y 由生成器取默认值）
    /// </summary>
    public class ManualColumnConfig
    {
        /// <summary>中心线起点 X（沿墙长）</summary>
        public float StartX { get; set; }

        /// <summary>中心线起点 Z（沿墙高）</summary>
        public float StartZ { get; set; }

        /// <summary>中心线终点 X（沿墙长）</summary>
        public float EndX { get; set; }

        /// <summary>中心线终点 Z（沿墙高）</summary>
        public float EndZ { get; set; }
    }

    /// <summary>
    /// 一组钢筋的录入配置（支持按 X/Z 方向阵列）
    /// </summary>
    public class ManualRebarGroupConfig
    {
        /// <summary>钢筋方向，默认横向</summary>
        public RebarDirection Direction { get; set; } = RebarDirection.Horizontal;

        /// <summary>加工面，默认顶面</summary>
        public RebarFace Face { get; set; } = RebarFace.Top;

        /// <summary>横向钢筋起点 X</summary>
        public float X1 { get; set; }

        /// <summary>横向钢筋终点 X</summary>
        public float X2 { get; set; }

        /// <summary>横向钢筋所在高度 Z</summary>
        public float FixedZ { get; set; }

        /// <summary>纵向钢筋起点 Z</summary>
        public float Z1 { get; set; }

        /// <summary>纵向钢筋终点 Z</summary>
        public float Z2 { get; set; }

        /// <summary>纵向钢筋所在位置 X</summary>
        public float FixedX { get; set; }

        /// <summary>阵列方向</summary>
        public RebarArrayDirection ArrayDirection { get; set; } = RebarArrayDirection.None;

        /// <summary>阵列间距（mm，可为负）</summary>
        public float ArraySpacing { get; set; }

        /// <summary>阵列数量（含第一根，>=1）</summary>
        public int ArrayCount { get; set; } = 1;
    }

    /// <summary>
    /// 单个定位孔的录入配置（只录入 X/Y，Z 固定写 0）
    /// </summary>
    public class ManualPositioningHoleConfig
    {
        /// <summary>X 坐标（沿墙长）</summary>
        public float X { get; set; }

        /// <summary>定位孔中心距墙表面的高度（mm）</summary>
        public float Y { get; set; }
    }

    /// <summary>
    /// MEP 设备录入配置（PN 由生成器取默认值）
    /// </summary>
    public class ManualMepDeviceConfig
    {
        /// <summary>加工面：true=正面（Top），false=背面（Bottom）</summary>
        public bool FrontFace { get; set; } = true;

        /// <summary>X 坐标（沿墙长）</summary>
        public float X { get; set; }

        /// <summary>Y 坐标（沿墙高）</summary>
        public float Y { get; set; }
    }

    /// <summary>
    /// MEP 电缆路径节点录入配置
    /// </summary>
    public class ManualMepCablePointConfig
    {
        /// <summary>加工面：true=正面（Top），false=背面（Bottom）</summary>
        public bool FrontFace { get; set; } = true;

        /// <summary>X 坐标（沿墙长）</summary>
        public float X { get; set; }

        /// <summary>Y 坐标（沿墙高）</summary>
        public float Y { get; set; }

        /// <summary>节点类型（空=普通，corner/waffleBox/device/piercing）</summary>
        public string Type { get; set; } = string.Empty;
    }

    /// <summary>
    /// 一条 MEP 电缆的录入配置（PN 由生成器取默认值）
    /// </summary>
    public class ManualMepCableConfig
    {
        /// <summary>路径节点（至少 2 个）</summary>
        public List<ManualMepCablePointConfig> Points { get; set; } = new();
    }

    /// <summary>
    /// 「手动创建」页面的墙体特征配置（表单模型）
    /// </summary>
    public class ManualWallConfig
    {
        /// <summary>数据库主键；0 表示新建</summary>
        public long EntityId { get; set; }

        public float MinX { get; set; }
        public float MinZ { get; set; }

        [Newtonsoft.Json.JsonIgnore]
        public BimWallData.Coordinates.WallCoordinateContext Bounds =>
            new(MinX, MinZ, MinX + Length, MinZ + Height);

        /// <summary>墙体唯一标识</summary>
        public string WallId { get; set; } = string.Empty;

        /// <summary>墙体名称</summary>
        public string WallName { get; set; } = string.Empty;

        /// <summary>项目名称（下拉选择的已有项目）</summary>
        public string ProjectName { get; set; } = string.Empty;

        /// <summary>楼层</summary>
        public int Floor { get; set; } = 1;

        /// <summary>墙长（X 方向，mm）</summary>
        public float Length { get; set; }

        /// <summary>墙高（Y 方向，mm）</summary>
        public float Height { get; set; }

        /// <summary>板厚（mm，>=100）</summary>
        public float Thickness { get; set; }

        /// <summary>在距墙表面高度与 BIM 厚度坐标之间换算，两个方向使用同一公式。</summary>
        internal float ReflectThroughThickness(float y) => Thickness - y;

        /// <summary>墙体类型</summary>
        public WallType WallType { get; set; } = WallType.XBraceWall;

        /// <summary>是否为外墙（边模槽判定），默认 false</summary>
        public bool IsOutsideWall { get; set; }

        /// <summary>定位孔列表</summary>
        public List<ManualPositioningHoleConfig> PositioningHoles { get; set; } = new();

        /// <summary>MEP 设备列表</summary>
        public List<ManualMepDeviceConfig> MepDevices { get; set; } = new();

        /// <summary>MEP 电缆列表</summary>
        public List<ManualMepCableConfig> MepCables { get; set; } = new();

        /// <summary>钢柱列表</summary>
        public List<ManualColumnConfig> Columns { get; set; } = new();

        /// <summary>底部剪力钉共用的距墙表面高度（mm）</summary>
        public float BottomKeyY { get; set; } = 125f;

        /// <summary>底部 BendingKey 的 X 坐标列表</summary>
        public List<float> BottomKeyXs { get; set; } = new();

        /// <summary>顶部剪力钉共用的距墙表面高度（mm）</summary>
        public float TopKeyY { get; set; } = 120f;

        /// <summary>顶部 BendingKey（剪力钉）的 X 坐标列表</summary>
        public List<float> TopKeyXs { get; set; } = new();

        /// <summary>斜撑（Propping）X 位置列表</summary>
        public List<float> BracingXs { get; set; } = new();

        /// <summary>钢筋组列表</summary>
        public List<ManualRebarGroupConfig> RebarGroups { get; set; } = new();
    }
}
