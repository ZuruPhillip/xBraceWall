namespace ProductionManager.ManualWall
{
    /// <summary>
    /// 墙体类型枚举（对应 BimJson 的 wallType 字段）
    /// </summary>
    public enum WallType
    {
        /// <summary>X-Brace 墙体（BimJson 中写为 CrossBraceWall，触发 X 形斜撑槽）</summary>
        XBraceWall = 0,

        /// <summary>AAC 墙体（无斜撑槽）</summary>
        AacWall = 1,

        /// <summary>Pony 墙体（无斜撑槽）</summary>
        PonyWall = 2
    }

    /// <summary>
    /// WallType 扩展方法
    /// </summary>
    public static class WallTypeExtensions
    {
        /// <summary>转换为 BimJson 的 wallType 字段值</summary>
        public static string ToJsonValue(this WallType wallType) => wallType switch
        {
            WallType.XBraceWall => "CrossBraceWall",
            WallType.AacWall => "AACWall",
            WallType.PonyWall => "PonyWall",
            _ => "CrossBraceWall"
        };

        /// <summary>获取墙体类型的中文显示文本</summary>
        public static string ToDisplayText(this WallType wallType) => wallType switch
        {
            WallType.XBraceWall => "X-Brace Wall",
            WallType.AacWall => "AAC Wall",
            WallType.PonyWall => "Pony Wall",
            _ => "未知"
        };

        /// <summary>获取墙体类型的英文显示文本</summary>
        public static string ToDisplayTextEn(this WallType wallType) => wallType switch
        {
            WallType.XBraceWall => "X-Brace Wall",
            WallType.AacWall => "AAC Wall",
            WallType.PonyWall => "Pony Wall",
            _ => "Unknown"
        };

        /// <summary>从 BimJson 的 wallType 字段值解析（无法识别时回落 XBraceWall）</summary>
        public static WallType FromJsonValue(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return WallType.XBraceWall;

            var normalized = value.Trim();
            if (normalized.Equals("AACWall", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("AAC Wall", StringComparison.OrdinalIgnoreCase))
                return WallType.AacWall;

            if (normalized.Equals("PonyWall", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("Pony Wall", StringComparison.OrdinalIgnoreCase))
                return WallType.PonyWall;

            return WallType.XBraceWall;
        }
    }
}
