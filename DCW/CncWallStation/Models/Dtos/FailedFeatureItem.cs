using CncWallStation.Models.Enums;

namespace CncWallStation.Models.Dtos
{
    /// <summary>
    /// 预检概览页“不通过特征”展示项
    /// </summary>
    public sealed class FailedFeatureItem
    {
        /// <summary>来源：BIM / MOM</summary>
        public string Source { get; init; } = "BIM";

        /// <summary>特征类别标识（如 steelFrameColumns）</summary>
        public string FeatureCategory { get; init; } = string.Empty;

        /// <summary>原始特征类别结果（供本地化名称转换器使用）</summary>
        public FeatureCategoryResult Category { get; init; } = new();

        /// <summary>致命异常数</summary>
        public int CriticalCount => Category.CriticalCount;

        /// <summary>错误异常数</summary>
        public int ErrorCount => Category.ErrorCount;

        /// <summary>阻断级异常数（致命 + 错误）</summary>
        public int BlockingCount => Category.BlockingCount;

        /// <summary>首条阻断级异常描述（无则 “-”）</summary>
        public string FirstErrorMessage { get; init; } = "-";

        /// <summary>
        /// 由特征类别结果构建展示项，取首条 Critical/Error 作为摘要
        /// </summary>
        public static FailedFeatureItem From(string source, FeatureCategoryResult category)
        {
            var first = category.Errors.FirstOrDefault(e =>
                e.Severity == ErrorSeverity.Critical || e.Severity == ErrorSeverity.Error);

            return new FailedFeatureItem
            {
                Source = source,
                FeatureCategory = category.CategoryName,
                Category = category,
                FirstErrorMessage = first?.ErrorMessage ?? "-"
            };
        }
    }
}
