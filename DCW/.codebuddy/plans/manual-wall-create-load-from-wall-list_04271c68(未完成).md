---
name: manual-wall-create-load-from-wall-list
overview: 在「手动创建」页面增加「来源」筛选（全部/手动创建/导入），使可从墙体清单任意来源的墙体中选择并载入右侧既有 Tab 表单编辑，编辑后通过现有「保存并转换」按钮保存 BimJson 并执行完整 Bim→Mom 管线生成 MomWall 数据；仅允许 V000 schema 墙体载入，保存已有导入墙体时保留其原 SourceType。
todos:
  - id: wall-query-service
    content: 扩展 IManualWallAppService：QueryWallsAsync 支持来源/项目/关键字并排除软删除，新增 TryLoadConfigAsync 版本校验
    status: pending
  - id: save-preserve-source
    content: 改造 ManualWallAppService.SaveAsync：已有墙体保留原 SourceType，仅新建写入手动创建，保留已审核拦截
    status: pending
    dependencies:
      - wall-query-service
  - id: viewmodel-source-filter
    content: 改造 ManualWallCreateViewModel：来源选项与查询联动、分页重置、刷新后保持选中、切换墙体脏数据确认
    status: pending
    dependencies:
      - wall-query-service
  - id: viewmodel-load-save
    content: 接入 TryLoadConfigAsync 处理非 V000 拒绝提示，保存前对导入来源墙体确认重建，沿用保存并转换反馈
    status: pending
    dependencies:
      - viewmodel-source-filter
      - save-preserve-source
  - id: page-ui-i18n
    content: 在 ManualWallCreatePage 增加来源下拉与来源列、调整列表标题，并补齐中英文本地化键
    status: pending
    dependencies:
      - viewmodel-source-filter
  - id: build-verify
    content: 编译并手工验证：三种来源筛选、V000 载入编辑、非 V000 拒绝、保存并转换生成 MomJson
    status: pending
    dependencies:
      - page-ui-i18n
      - viewmodel-load-save
---

## 功能概述

在现有「手动创建」页面增加「从墙体清单载入墙体并编辑、一键转换 MOMWall」的能力：左侧列表可切换到墙体清单中的任意来源墙体，选中后由右侧既有的按特征拆分的 Tab 表单进行编辑，编辑完成后通过「保存并转换」保存 BimJson 并立即执行完整管线，产出 MomWall 数据。

## 核心功能

- 来源筛选：查询栏新增「来源」下拉，可选「全部 / 手动创建 / 自动导入」，默认「全部」；左侧列表由只查手动墙体改为查询墙体清单（排除已软删除），并支持项目、关键字、来源组合筛选与分页。
- 列表展示：列表标题调整为「墙体清单」，新增「来源」列（手动创建 / 自动导入），保留墙体ID、项目、楼层、管线阶段、更新时间信息。
- 载入编辑：选中列表中的墙体后，右侧维持现有 Tab 结构（基本信息、钢柱、墙体类型、斜撑、底部剪力钉、顶部剪力钉、钢筋、定位孔、边模槽、MEP 设备、MEP 管线、JSON 预览）回填数据，编辑方式与当前完全一致。
- 版本约束：仅 schema 为 v0.0.0 的墙体允许载入编辑；选中 v0.0.1 / v0.0.2 等其他版本时给出明确不支持提示，且不改动当前表单内容，避免有损编辑后保存导致数据丢失。
- 保存并转换：点击「保存并转换」先保存 BimJson，再执行完整管线（校验 Bim → 转换 Mom → 校验 Mom）；成功时状态栏提示并刷新列表状态，失败时弹窗展示各阶段错误信息。
- 数据来源保护：新建墙体标记为「手动创建」；对墙体清单中已存在的自动导入墙体保存后仍保留原来源。
- 安全约束沿用：已审核墙体不允许覆盖保存；切换墙体时若存在未保存修改，需二次确认，取消则停留在当前墙体。

## 技术栈

沿用现有工程栈，不引入新依赖：

- 桌面端：WPF + .NET 8（`CncWallStation.csproj`）
- MVVM：CommunityToolkit.Mvvm（`ObservableObject` / `[ObservableProperty]` / `[RelayCommand]`）
- 数据访问：EF Core（`IDbContextFactory<AppDbContext>`，现有投影查询 + 分页模式）
- JSON：Newtonsoft.Json（手动表单反解/生成）、System.Text.Json（管线内校验与 Mom 序列化）
- 本地化：`LocalizationService` + `Resources/Strings.resx` / `Strings.en.resx`

## 实现方案

### 总体策略

采用「权限最小化 + 复用既有链路」的增量改造：数据访问层放开来源过滤并新增带版本校验的载入入口；保存层去掉“强制改为手动创建”的副作用；ViewModel 负责筛选联动、选择态保护与错误提示；XAML 只做增量控件，不重构现有 Tab 布局。转换链路（`PipelineService.ExecutePipelineAsync` → `BimWallMapperFactory` → `MomJsonData` 落库）完全复用，不做修改。

### 关键决策与取舍

1. 查询接口改为 `QueryWallsAsync(keyword, projectName, sourceType, page, pageSize)`，`sourceType == null` 表示全部。仅 `ManualWallCreateViewModel` 一个调用点，改造影响面小；保留 DTO 投影（不取 `BimJsonData` / `MomJsonData` 大字段），分页 20 条，性能与现状一致。
2. 新增 `TryLoadConfigAsync` 返回统一结果对象，把「墙体不存在 / JSON 损坏 / 版本不支持 / 反解失败」的判定收敛在应用服务层，ViewModel 不做版本解析，便于后续扩展更多可编辑版本。
3. 版本判定复用 `BimDataVersionResolver.ResolveVersion` 与 `ManualWallDefaults.SchemaVersion`（"0.0.0"），避免硬编码；`ResolveVersion` 内部使用 `JObject.Parse`，需 try/catch 包裹以处理损坏 JSON。
4. 保存来源保留：`ManualWallAppService.SaveAsync` 对已存在墙体移除 `MarkAsManualAsync` 调用，仅新建走 `WallSourceType.手动创建`；`SyncBimData` 仍会把 `SchemaVersion` 归一为 0.0.0、清空 `MomJsonData`、重置阶段为 `Imported`，因此「先保存后转换」的现有顺序必须保持。
5. 导入来源墙体的数据安全：`BimWallJsonParser` 注释已说明反解有损、`BimWallJsonBuilder` 会用固定 PN/默认值重建，因此在保存非手动来源墙体前增加一次确认弹窗，明确“BimJson 将按手动规则重建”，取消则不写入数据库。
6. 列表刷新后按 `CurrentEntityId` 重新选中，避免用户保存并转换后丢失上下文（现有实现刷新后选中项丢失）。

### 性能与可靠性

- 列表查询保持单条分页 SQL（`Count` + `Skip/Take`），新增 `!IsDeleted` 与可选 `SourceType` 条件，不引入 N+1；`UpdatedAt/Id` 排序沿用现状。
- 载入单墙为按主键查询 + 一次 JSON 反解，复杂度与现有一致；不预加载全量 BimJson。
- 错误处理分层：服务层返回失败信息，ViewModel 统一写入 `ErrorSummary` / `StatusMessage` 并按需弹窗；日志沿用 `ILogger`，记录 `WallId` 与版本号，不输出完整 JSON 内容。

## 架构设计

数据流：

1. 页面初始化 → `QueryWallsAsync(来源=全部)` → 左侧分页列表。
2. 选中墙体 → `TryLoadConfigAsync` → 版本校验通过 → `BimWallJsonParser.Parse` → `ApplyConfig` 回填各 Tab。
3. 编辑 → `ToConfig` → `BimWallJsonBuilder.Validate/Build` → `SaveAsync`（新建写手动创建；已有保留原来源）。
4. `ConvertAsync` → `PipelineService`（ValidateBim → ConvertToMom → ValidateMom）→ `MomJsonData` 落库 → 列表刷新与状态提示。

模块职责：

- 表现层 `ManualWallCreatePage.xaml`：仅新增来源下拉、来源列与标题文案。
- 视图模型 `ManualWallCreateViewModel`：来源选项、查询联动、选择态与脏数据保护、保存/转换编排。
- 应用服务 `ManualWallAppService`：查询、载入校验、保存与来源保留。
- 转换链路 `PipelineService` / `VersionMappers`：完全复用，不改动。

## 目录结构

```
CncWallStation/
├── Services/Application/
│   ├── IManualWallAppService.cs      # [MODIFY] QueryManualWallsAsync 改为 QueryWallsAsync（新增 WallSourceType? 参数）；
│   │                                 #          新增 TryLoadConfigAsync(long wallId) 与 ManualWallLoadResult（沿用 ManualWallSaveResult 定义位置与风格）
│   └── ManualWallAppService.cs       # [MODIFY] 查询去掉 SourceType 硬过滤并增加 !IsDeleted、项目、关键字条件；
│                                     #          TryLoadConfigAsync 用 BimDataVersionResolver 校验 0.0.0 后调用 BimWallJsonParser；
│                                     #          SaveAsync 移除 MarkAsManualAsync，仅新建写手动创建，保留已审核拦截
├── ViewModels/
│   └── ManualWallCreateViewModel.cs  # [MODIFY] 新增 SourceOptions/SelectedSourceOption（全部=null、手动创建、自动导入）及切换即查询；
│                                     #          LoadWallsAsync 传入项目名与来源并保持分页；刷新后按 CurrentEntityId 重新选中；
│                                     #          LoadSelectedWallAsync 改用 TryLoadConfigAsync，失败时提示并回退选中；
│                                     #          OnSelectedWallChanged 改为 (oldValue,newValue) 处理脏数据确认与回退；
│                                     #          SaveInternalAsync 对非手动来源墙体增加重建确认，转换结果提示沿用现有逻辑
├── Views/
│   └── ManualWallCreatePage.xaml     # [MODIFY] 查询栏新增「来源」ComboBox（绑定 SourceOptions/SelectedSourceOption）；
│                                     #          左侧列表标题改 Manual_List_Title，DataGrid 增加「来源」列绑定 SourceTypeText；
│                                     #          右侧 Tab 结构与「保存并转换」按钮保持不变
└── Resources/
    ├── Strings.resx                  # [MODIFY] 新增 Manual_Label_Source、Manual_Source_All、Manual_Source_Manual、
    │                                 #          Manual_Source_Imported、Manual_List_Title
    └── Strings.en.resx               # [MODIFY] 同步新增对应英文文案
```

## 关键代码结构

```
public interface IManualWallAppService
{
    Task&lt;PagedResultDto&lt;WallDto&gt;&gt; QueryWallsAsync(
        string? keyword, string? projectName, WallSourceType? sourceType, int page, int pageSize);

    Task&lt;ManualWallLoadResult&gt; TryLoadConfigAsync(long wallId);
}

public class ManualWallLoadResult
{
    public bool Success { get; set; }
    public ManualWallConfig? Config { get; set; }
    public string SchemaVersion { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}
```

## 实施注意

- `SyncBimData` 会清空 `MomJsonData` 并重置 `PipelineStage`，因此「保存并转换」必须保持先 `SaveAsync` 再 `ConvertAsync`，不可并行。
- `OnSelectedWallChanged` 回退选中时需用独立抑制标志（如 `_suppressSelectionReload`），不要复用 `_isApplyingConfig`，避免回填期间被误判。
- `ApplyConfig` 中若墙体所属项目不在 `Projects` 列表中，需插入占位 `ProjectDto{ Id = 0, ProjectName = ... }` 并选中，避免保存时 `EnsureProjectAsync` 误建同名重复项目。
- 新增绑定属性名需与 XAML 严格一致（`SourceOptions` / `SelectedSourceOption` / `SourceTypeText`），避免运行时静默绑定失败。
- 不改动 `WallListPage`、`JsonEditPage`、`PipelineService`、`BimWallJsonBuilder/Parser`，控制改动半径。