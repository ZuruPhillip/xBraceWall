using BimWallData.VersionMappers;
using Microsoft.Extensions.Logging;
using System.Reflection;

namespace CncWallStation.Services.ManualWall.Versions
{
    /// <summary>
    /// 版本编辑器注册表：反射扫描所有 <see cref="IBimWallEditor"/> 实现并按版本号索引。
    ///
    /// 与 <see cref="VersionMappers.BimWallMapperFactory"/> 的差异：
    /// 这里**不做最高版本回退**——用错版本的规则写回 JSON 会静默破坏数据，
    /// 因此未注册版本直接返回 null，由调用方提示不支持表单编辑。
    /// </summary>
    public sealed class BimWallEditorRegistry
    {
        private readonly Dictionary<string, IBimWallEditor> _editors = new(StringComparer.OrdinalIgnoreCase);
        private readonly ILogger<BimWallEditorRegistry> _logger;

        public BimWallEditorRegistry(ILogger<BimWallEditorRegistry> logger)
        {
            _logger = logger;

            var editorTypes = Assembly.GetExecutingAssembly()
                .GetTypes()
                .Where(t => typeof(IBimWallEditor).IsAssignableFrom(t) && !t.IsInterface && !t.IsAbstract);

            foreach (var type in editorTypes)
            {
                if (Activator.CreateInstance(type) is not IBimWallEditor editor)
                    continue;

                _editors[Normalize(editor.Version)] = editor;
            }

            _logger.LogInformation("已注册 BimJson 版本编辑器: {Versions}", string.Join(", ", _editors.Keys));
        }

        /// <summary>已注册的版本号（规范化后）</summary>
        public IReadOnlyCollection<string> RegisteredVersions => _editors.Keys.ToList();

        /// <summary>
        /// 按版本号解析编辑器；未注册时返回 null（不回退到其他版本）。
        /// </summary>
        public IBimWallEditor? Resolve(string? version)
        {
            if (string.IsNullOrWhiteSpace(version))
            {
                // 缺省 schema 视为 V000，与 BimDataVersionResolver 保持一致
                _editors.TryGetValue(ManualWallDefaults.SchemaVersion, out var fallback);
                return fallback;
            }

            if (_editors.TryGetValue(Normalize(version), out var editor))
                return editor;

            _logger.LogWarning(
                "BimJson 版本 v{Version} 未注册编辑器，已注册版本：{Registered}",
                version, string.Join(", ", _editors.Keys));

            return null;
        }

        /// <summary>规范化版本号：去空格、去 v/V 前缀</summary>
        private static string Normalize(string version)
        {
            var normalized = version.Trim();
            if (normalized.StartsWith("v", StringComparison.OrdinalIgnoreCase))
                normalized = normalized[1..];

            return normalized;
        }
    }
}
