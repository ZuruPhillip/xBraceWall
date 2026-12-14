using BimWallData.VersionMappers;
using System.Reflection;
using CncWallStation.VersionMappers;
using Microsoft.Extensions.Logging;

namespace CncWallStation.Services.DataCheck
{
    /// <summary>
    /// 校验器工厂 — 自动反射扫描所有 IDataCheckValidator 实现
    /// </summary>
    public class DataCheckValidatorFactory
    {
        private readonly Dictionary<string, IDataCheckValidator> _validators = new();
        private readonly ILogger<DataCheckValidatorFactory> _logger;
        private readonly string? _maxVersion;

        public DataCheckValidatorFactory(ILogger<DataCheckValidatorFactory> logger)
        {
            _logger = logger;

            var validatorTypes = Assembly.GetExecutingAssembly()
                .GetTypes()
                .Where(t => typeof(IDataCheckValidator).IsAssignableFrom(t)
                            && !t.IsInterface
                            && !t.IsAbstract);

            foreach (var type in validatorTypes)
            {
                var instance = (IDataCheckValidator)Activator.CreateInstance(type)!;
                _validators[instance.SupportedVersion] = instance;
            }

            // 注册表构造后只读，预计算最高版本，回退时 O(1) 命中
            _maxVersion = BimVersionComparer.Max(_validators.Keys);
        }

        /// <summary>
        /// 解析版本：命中则用对应版本；未注册则回退到已注册的最高版本并记录告警。
        /// </summary>
        public VersionResolution<IDataCheckValidator> Resolve(string? version)
        {
            if (!string.IsNullOrWhiteSpace(version))
            {
                // 1. 原始字符串精确匹配（兼容注册键带 V 前缀的写法）
                if (_validators.TryGetValue(version, out var exact))
                    return new VersionResolution<IDataCheckValidator>(exact, version, exact.SupportedVersion, false);

                // 2. 规范化后（去 V/v 前缀）再匹配一次
                var normalized = BimVersionComparer.Normalize(version);
                if (!string.IsNullOrEmpty(normalized) && _validators.TryGetValue(normalized, out var normalizedValidator))
                    return new VersionResolution<IDataCheckValidator>(normalizedValidator, version, normalizedValidator.SupportedVersion, false);
            }

            // 3. 回退到最高版本
            if (_maxVersion == null || !_validators.TryGetValue(_maxVersion, out var fallback))
                throw new NotSupportedException($"不支持的 BimData 版本：{version}，未注册任何校验器");

            _logger.LogWarning(
                "BimData 版本 v{RequestedVersion} 未注册校验器，已回退到最高版本 v{ActualVersion} 执行（已注册版本：{RegisteredVersions}）",
                version, _maxVersion, string.Join(", ", _validators.Keys));

            return new VersionResolution<IDataCheckValidator>(fallback, version, _maxVersion, true);
        }

        /// <summary>
        /// 根据版本号获取校验器（版本不存在时回退到最高版本）
        /// </summary>
        public IDataCheckValidator GetValidator(string version) => Resolve(version).Instance;

        /// <summary>
        /// 列出所有已注册版本
        /// </summary>
        public IEnumerable<string> GetRegisteredVersions() => _validators.Keys;

        /// <summary>已注册的最高版本</summary>
        public string? MaxRegisteredVersion => _maxVersion;
    }
}
