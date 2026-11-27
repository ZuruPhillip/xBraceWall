---
name: pipeline-version-fallback
overview: 执行管线（及预检）时，若从 BimJSON 解析出的 schema 版本号未在工厂中注册，则回退使用已注册的最高版本执行；同时写 LogWarning 告警并把墙体 SchemaVersion 更新为实际使用版本。
todos:
  - id: factory-fallback
    content: 新增 BimVersionComparer，两个工厂实现最高版本回退与 LogWarning
    status: completed
  - id: pipeline-fallback
    content: 管线转换接入回退解析，并写回实际 SchemaVersion
    status: completed
    dependencies:
      - factory-fallback
  - id: datacheck-fallback
    content: 预检链路接入回退解析并修复 V0.0.0 兜底缺陷
    status: completed
    dependencies:
      - factory-fallback
  - id: verify-build
    content: 构建项目，用未注册版本 9.9.9 验证转换与预检按最高版本执行
    status: completed
    dependencies:
      - pipeline-fallback
      - datacheck-fallback
---

## 需求概述

执行管线时，若从 BimJSON 解析出的版本号在系统中不存在，则不再报“不支持的版本”，而是自动按已注册的最大版本继续执行，保证墙体仍能完成转换与校验流程。

## 功能要求

- **版本回退**：转换（Mapper）与校验（Validator）两处，当请求版本未注册时，回退到各自已注册的最高版本执行。
- **告警记录**：回退发生时输出警告日志，记录请求版本、实际使用版本及可用版本列表，不中断执行。
- **版本落库**：回退执行后，将墙体记录的 SchemaVersion 更新为实际使用的最高版本，便于后续追溯。
- **兼容保留**：版本存在时行为完全不变；无任何已注册版本时仍按原有不支持错误处理。
- **覆盖范围**：单墙执行、批量执行、预检/批量预检及预检内的二次转换均按统一规则生效。

## 边界与异常

- 版本号为空、格式非法或带 V 前缀时，视为版本未匹配，走最高版本回退。
- 回退只影响实现选择，不改动 BimJSON/MomJSON 内容与管线阶段流转规则。

## 技术栈

沿用现有技术栈，无新增依赖：WPF + Microsoft.Extensions.DependencyInjection/Hosting + EF Core(MySQL) + Microsoft.Extensions.Logging。版本号为 `major.minor.patch` 三段式字符串，使用 `System.Version.TryParse` 比较，无需数据库迁移。

## 实现方案

1. **新增版本比较工具** `BimVersionComparer`：提供 `Normalize`（去空白与 V/v 前缀）、`TryParse`、`Compare`（解析失败视为最低，数值相同按字符串序稳定比较）、`Max`。
2. **工厂层统一回退**：`BimWallMapperFactory` 与 `DataCheckValidatorFactory` 在构造完成反射注册后预计算 `_maxVersion`（字典构造后只读，天然线程安全），新增 `Resolve(version)` 返回「实例 + 请求版本 + 实际版本 + 是否回退」；未命中时 LogWarning 并返回最高版本实例；字典为空时仍抛 `NotSupportedException`。保留原 `GetMapper`/`GetValidator` 签名并内部转调 `Resolve`，既有调用点零改动。
3. **管线接入**：`PipelineService.ConvertToMom` 改为通过 `Resolve` 获取 Mapper 并返回实际版本与回退标志；转换成功后，若发生回退则在同一次 `SaveChangesAsync` 前调用 `wall.SetSchemaVersion(actualVersion)` 落库，并输出带 WallId 的回退告警。
4. **预检接入**：`DataCheckService` 两处 `GetValidator` 与 `Converted` 阶段的 `GetMapper` 改用 `Resolve`；顺手修复兜底默认值 `"V0.0.0"` 与注册键 `"0.0.0"` 不匹配的缺陷（改为统一常量）；回退时对已跟踪的 `wallToUpdate` 调用 `SetSchemaVersion`，与既有 `SaveChangesAsync` 合并，不增加数据库往返。
5. **验证**：构造 schema 为 `v9.9.9` 的 BimJSON，分别经管线、批量管线、单墙预检验证均按最高版本执行且 SchemaVersion 被更新。

## 关键决策与权衡

- **回退放在工厂层**：一处实现覆盖单墙、批量、预检、预检内二次转换与未来调用方，避免在四处重复判断（DRY），新调用方自动继承该行为。
- **最高版本预计算**：已注册版本数量固定且极少，构造时算一次即可，回退路径 O(1)，无每次排序或遍历开销；避免引入缓存失效问题。
- **保留原方法签名**：`GetMapper`/`GetValidator` 对外语义变为「不存在则回退」，调用方无需改动，风险与改动面最小；需精确版本时可显式使用 `Resolve`。
- **规范化后二次匹配**：先以原始字符串查字典（保证既能命中 `"0.0.2"` 也能命中 `"V0.0.2"`），未命中再 Normalize 重试，最后才回退，减少误回退。
- **版本落库格式**：写入无 V 前缀形式（如 `0.0.2`），与导入时 `BimDataVersionResolver` 的输出保持一致，避免显示层 `v{SchemaVersion}` 出现双前缀；`SetSchemaVersion` 会同步刷新 `UpdatedAt`。
- **预检记录保留原版本**：`DataCheckRecordEntity.Version` 与返回 DTO 仍记录检测到的版本以保留溯源能力，仅墙体 `SchemaVersion` 改写为实际执行版本。
- **不引入结构变更**：`SchemaVersion` 列长度 64 足够，无需迁移。

## 实现注意

- 日志复用现有 `ILogger<T>`，一次回退仅一条 LogWarning，包含 Requested/Actual/可用版本，禁止输出 BimJSON 内容，避免日志膨胀与敏感信息泄漏。
- `Resolve` 的请求版本可能为 null/空白，需在工具层统一处理，避免 `Dictionary` 抛 `ArgumentNullException`。
- 工厂由 DI 以 Singleton 注册，新增 `ILogger<T>` 构造参数可被 Host 自动解析；不要在工厂内 `new` 日志器。
- 避免误改：`BimWallMapperV002` 已存在但无对应 `DataCheckValidatorV002`，校验侧最高版本仍为 `0.0.1`，两侧各自独立取最大值，不要共用同一份版本列表。
- 批量执行逐墙独立 DbContext，逐墙判定回退，互不影响。

## 架构与数据流

```mermaid
flowchart LR
    A[BimJson.schema] --> B[BimDataVersionResolver.ResolveVersion]
    B --> C{工厂 Resolve}
    C -->|命中| D[对应版本实现]
    C -->|未命中| E[最高版本实现 + LogWarning]
    D --> F[PipelineService 转换/校验]
    E --> F
    F --> G[回退时 SetSchemaVersion 实际版本]
    G --> H[SaveChanges]
```

## 目录结构

```
CncWallStation/
├── VersionMappers/
│   ├── BimVersionComparer.cs        # [NEW] 版本号规范化/比较/取最大值工具。去 V 前缀与空白，TryParse 失败视为最低版本，提供 Max(IEnumerable<string>)
│   ├── BimWallMapperFactory.cs      # [MODIFY] 注入 ILogger；构造后预计算 _maxVersion；新增 Resolve 返回实例与请求/实际版本及回退标志；未命中时 LogWarning 回退；GetMapper 转调 Resolve；无注册版本仍抛异常
│   └── BimDataVersionResolver.cs    # [MODIFY] 新增 DefaultVersion 常量 "0.0.0"（供调用方替代硬编码 "V0.0.0"），ResolveVersion 行为保持不变
├── Services/
│   ├── PipelineService.cs           # [MODIFY] ConvertToMom 经 Resolve 获取 Mapper 并返回实际版本与回退标志；转换成功后回退则 wall.SetSchemaVersion(actualVersion) 后再 SaveChangesAsync；记录带 WallId 的 LogWarning；保留无注册版本时 NotSupportedException 错误路径
│   └── DataCheck/
│       ├── DataCheckValidatorFactory.cs  # [MODIFY] 注入 ILogger；预计算 _maxVersion；新增 Resolve；未命中回退并 LogWarning；GetValidator 转调 Resolve
│       └── DataCheckService.cs           # [MODIFY] 单墙预检与批量预检改用 Resolve 取校验器；Converted 阶段二次转换改用 Resolve；两处 "V0.0.0" 兜底改为 BimDataVersionResolver.DefaultVersion；回退时对 wallToUpdate 调用 SetSchemaVersion，复用既有 SaveChangesAsync
```

## 关键接口

```
public readonly record struct VersionResolution<T>(
    T Instance, string? RequestedVersion, string ActualVersion, bool UsedFallback);

public VersionResolution<IBimWallMapper> Resolve(string? version);
public static string? Max(IEnumerable<string> versions);
```