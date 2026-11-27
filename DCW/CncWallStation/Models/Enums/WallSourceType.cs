namespace CncWallStation.Models.Enums
{
    /// <summary>
    /// 墙体数据来源枚举
    /// </summary>
    public enum WallSourceType
    {
        /// <summary>上游 BIM 数据自动导入</summary>
        自动导入 = 0,

        /// <summary>「手动创建」页面手工录入生成</summary>
        手动创建 = 1
    }

    /// <summary>
    /// WallSourceType 扩展方法
    /// </summary>
    public static class WallSourceTypeExtensions
    {
        /// <summary>获取数据来源的中文显示文本</summary>
        public static string ToDisplayText(this WallSourceType source) => source switch
        {
            WallSourceType.手动创建 => "手动创建",
            WallSourceType.自动导入 => "自动导入",
            _ => "未知"
        };

        /// <summary>获取数据来源的英文显示文本</summary>
        public static string ToDisplayTextEn(this WallSourceType source) => source switch
        {
            WallSourceType.手动创建 => "Manual",
            WallSourceType.自动导入 => "Auto Import",
            _ => "Unknown"
        };

        /// <summary>从 int 转换为 WallSourceType</summary>
        public static WallSourceType FromInt(int value) => value == (int)WallSourceType.手动创建
            ? WallSourceType.手动创建
            : WallSourceType.自动导入;
    }
}
