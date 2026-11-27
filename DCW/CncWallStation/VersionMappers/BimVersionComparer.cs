using System;
using System.Collections.Generic;

namespace CncWallStation.VersionMappers
{
    /// <summary>
    /// 版本解析结果：实现实例 + 请求版本 + 实际使用版本 + 是否发生回退
    /// </summary>
    public readonly record struct VersionResolution<T>(
        T Instance,
        string? RequestedVersion,
        string ActualVersion,
        bool UsedFallback);

    /// <summary>
    /// BimData 版本号工具：规范化（去空白与 V/v 前缀）、比较、取最大值。
    /// 版本号格式为 major.minor.patch，解析失败视为最低版本。
    /// </summary>
    public static class BimVersionComparer
    {
        /// <summary>去掉首尾空白与可选的 V/v 前缀</summary>
        public static string Normalize(string? version)
        {
            if (string.IsNullOrWhiteSpace(version))
                return string.Empty;

            var trimmed = version.Trim();
            if (trimmed.Length > 0 && (trimmed[0] == 'v' || trimmed[0] == 'V'))
                trimmed = trimmed.Substring(1).Trim();

            return trimmed;
        }

        public static bool TryParse(string? version, out Version parsed)
        {
            var normalized = Normalize(version);
            return Version.TryParse(normalized, out parsed!);
        }

        /// <summary>
        /// 比较两个版本号：可解析的按数值比较（大者优先），不可解析的视为最低；
        /// 数值相同时按规范化后的字符串序比较，保证结果稳定。
        /// </summary>
        public static int Compare(string? x, string? y)
        {
            bool xParsed = TryParse(x, out var vx);
            bool yParsed = TryParse(y, out var vy);

            if (xParsed && yParsed)
            {
                int result = vx.CompareTo(vy);
                if (result != 0)
                    return result;
            }
            else if (xParsed)
            {
                return 1;
            }
            else if (yParsed)
            {
                return -1;
            }

            return string.CompareOrdinal(Normalize(x), Normalize(y));
        }

        /// <summary>取版本集合中的最大值；集合为空或全部无效时返回 null</summary>
        public static string? Max(IEnumerable<string>? versions)
        {
            if (versions == null)
                return null;

            string? max = null;
            foreach (var version in versions)
            {
                if (string.IsNullOrWhiteSpace(version))
                    continue;

                if (max == null || Compare(version, max) > 0)
                    max = version;
            }

            return max;
        }
    }
}
