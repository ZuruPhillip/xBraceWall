using BimWallData.VersionMappers;
using System.Reflection;
using Microsoft.Extensions.Logging;

namespace CncStation.VersionMappers
{
    // ========== Mapper 工厂（自动注册所有版本）==========

    public class BimWallMapperFactory
    {
        private readonly Dictionary<string, IBimWallMapper> _mappers = new();
        private readonly ILogger<BimWallMapperFactory> _logger;
        private readonly string? _maxVersion;

        public BimWallMapperFactory(ILogger<BimWallMapperFactory> logger)
        {
            _logger = logger;

            // 自动扫描注册所有 Mapper（反射方式，新增版本无需修改工厂）
            var mapperTypes = Assembly.GetExecutingAssembly()
                .GetTypes()
                .Where(t => typeof(IBimWallMapper).IsAssignableFrom(t) && !t.IsInterface && !t.IsAbstract);

            foreach (var type in mapperTypes)
            {
                var instance = Activator.CreateInstance(type) as IBimWallMapper
                    ?? throw new InvalidOperationException($"无法创建 BIM 映射器 {type.FullName}");
                _mappers[instance.SupportedVersion] = instance;
            }

            // 注册表构造后只读，预计算最高版本，回退时 O(1) 命中
            _maxVersion = BimVersionComparer.Max(_mappers.Keys);
        }

        /// <summary>
        /// 解析版本：命中则用对应版本；未注册则回退到已注册的最高版本并记录告警。
        /// </summary>
        public VersionResolution<IBimWallMapper> Resolve(string? version)
        {
            if (!string.IsNullOrWhiteSpace(version))
            {
                // 1. 原始字符串精确匹配（兼容注册键带 V 前缀的写法）
                if (_mappers.TryGetValue(version, out var exact))
                    return new VersionResolution<IBimWallMapper>(exact, version, exact.SupportedVersion, false);

                // 2. 规范化后（去 V/v 前缀）再匹配一次
                var normalized = BimVersionComparer.Normalize(version);
                if (!string.IsNullOrEmpty(normalized) && _mappers.TryGetValue(normalized, out var normalizedMapper))
                    return new VersionResolution<IBimWallMapper>(normalizedMapper, version, normalizedMapper.SupportedVersion, false);
            }

            // 3. 回退到最高版本
            if (_maxVersion == null || !_mappers.TryGetValue(_maxVersion, out var fallback))
                throw new NotSupportedException($"不支持的版本：{version}，未注册任何 Mapper");

            _logger.LogWarning(
                "BimData 版本 v{RequestedVersion} 未注册，已回退到最高版本 v{ActualVersion} 执行（已注册版本：{RegisteredVersions}）",
                version, _maxVersion, string.Join(", ", _mappers.Keys));

            return new VersionResolution<IBimWallMapper>(fallback, version, _maxVersion, true);
        }

        /// <summary>
        /// 根据版本号获取对应 Mapper（版本不存在时回退到最高版本）
        /// </summary>
        public IBimWallMapper GetMapper(string version) => Resolve(version).Instance;

        /// <summary>
        /// 列出所有已注册版本
        /// </summary>
        public IEnumerable<string> GetRegisteredVersions() => _mappers.Keys;

        /// <summary>已注册的最高版本</summary>
        public string? MaxRegisteredVersion => _maxVersion;
    }
}
