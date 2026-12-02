---
name: manual-wall-multi-version-editing
overview: 把手动创建页的编辑能力从「仅 V000」扩展为「多版本可编辑」：引入按版本注册的编辑器适配器（读：JSON→统一编辑模型；写：在原 JSON 上按版本补丁回写），V000 沿用现有 Builder 全量重建，V001/V002 采用补丁式回写以保留未映射字段，未注册版本降级为原文 JSON 编辑；保存时保留原 schema 版本并直接走已有多版本转换器生成 MOMWall。
todos:
  - id: editor-core
    content: 新增版本编辑器契约、能力矩阵、注册表、ManualWallDraft 与共用特征解析器，并在 App.xaml.cs 注册单例
    status: completed
  - id: editors-three-versions
    content: 使用 [subagent:code-explorer] 核对三版本 JSON 路径后，实现 V000/V001/V002 编辑器与 JSON 补丁写入器
    status: completed
    dependencies:
      - editor-core
  - id: app-service
    content: 使用 [skill:lsp-code-analysis] 确认调用点后改造应用服务：来源查询、TryLoadDraftAsync、按 Draft 保存并保留版本与来源
    status: completed
    dependencies:
      - editors-three-versions
  - id: viewmodel
    content: 改造 ViewModel：来源筛选联动、版本徽标与页签能力、脏数据确认、版本化预览、未注册版本跳转 JSON 编辑器
    status: completed
    dependencies:
      - app-service
  - id: page-ui
    content: 在页面增加来源下拉、来源列、版本徽标、页签禁用与能力提示条，并补齐中英文资源键
    status: completed
    dependencies:
      - viewmodel
  - id: verify
    content: 编译并回归验证：V000 无损、V001/V002 未编辑字段保留、保存并转换产出 MomJson、未注册版本兜底
    status: completed
    dependencies:
      - page-ui
---

## 需求概述

「手动创建」页面当前仅支持把 V000 墙体反解到表单编辑，v0.0.1 / v0.0.2 等其他版本无法手动修改。本次将手动编辑能力扩展到全部已注册版本，并保证保存后仍是原版本、不丢失表单未覆盖的字段。

## 核心功能

- 来源筛选：左侧列表新增「来源」下拉（全部 / 手动创建 / 自动导入），默认「全部」，查询墙体清单并排除软删除；支持项目、关键字、来源组合查询与分页；列表新增「来源」列。
- 版本感知载入：选中任意版本墙体后按该版本规则反解并回填右侧现有 Tab 表单；页面显示版本徽标（如 v0.0.1）。
- 按版本裁剪能力：V000 全功能可编辑；V001 / V002 钢柱仅 X 与高度、无斜撑位置数据、底部剪力钉写 shearKeys、MEP 管线写 mepCableCutouts；不可编辑页签置灰并给出说明文字。
- 补丁式保存：仅回写表单覆盖的 JSON 节点，其余字段（faceFinishes、xps、openingHoles、waffleSlabLinks、proppingConnectors、ferruleHoles 等）原样保留，schema 版本保持不变。
- 保存并转换：一键保存后执行完整管线（校验 Bim → 转换 Mom → 校验 Mom），成功刷新列表状态，失败按阶段展示错误。
- 兜底处理：未注册版本提示不支持表单编辑，并可直接跳转现有 JSON 编辑器修改原文。
- 数据保护：已审核墙体不允许覆盖；自动导入墙体保存后保留原来源；切换墙体时若存在未保存修改需二次确认。

## 视觉呈现

沿用现有页面布局、配色与控件样式，仅新增来源下拉、来源列、版本徽标、页签置灰与一条能力提示条，不改变既有视觉体系。

## 技术栈

沿用现有工程栈，不引入新依赖：WPF + .NET 8、CommunityToolkit.Mvvm、EF Core（`IDbContextFactory<AppDbContext>`）、Newtonsoft.Json（反解/补丁/序列化）、System.Text.Json（管线校验）、`LocalizationService` + `Strings.resx`。

## 实现方案

### 总体策略

采用「版本编辑器适配器 + 补丁式写回」的分层方案：把「JSON ↔ 统一编辑模型」的版本差异收敛到 `Services/ManualWall/Versions/` 下的适配器，页面与 ViewModel 只依赖统一模型与能力矩阵；保存时在原 JSON 上做定向替换，避免全量重建导致导入墙体字段丢失；转换链路完全复用 `PipelineService` + 已有 `BimWallMapperV000/V001/V002`。

### 关键决策与取舍

1. **按版本注册编辑器，不降级/升版转换**：新增 `IBimWallEditor`，`Read(json) → ManualWallConfig`、`Write(sourceJson, config) → json`、`Validate(config)`、`Capabilities`。`BimWallEditorRegistry` 仿 `BimWallMapperFactory` 反射注册，按 `BimDataVersionResolver.ResolveVersion` 精确匹配，**未注册直接返回 null，不做版本回退**（回退会静默按错误规则写数据）。
2. **V000 保持全量重建**：`BimWallEditorV000.Write` 直接复用 `BimWallJsonBuilder.Build`，`Read` 复用 `BimWallJsonParser.Parse`，确保现有手动墙体行为零回归。
3. **V001/V002 采用补丁写回**：用 `JObject` 原地修改，仅替换表单可映射节点，未映射节点保持不变。这是保留 `faceFinishes`/`xps`/`openingHoles`/`waffleSlabLinks`/`proppingConnectors` 的唯一可靠方式；全量按 DTO 重建会丢字段。
4. **保存版本与来源**：`SaveAsync` 接受 `ManualWallDraft`（含 `SchemaVersion`、`SourceJson`、`Capabilities`），`SyncBimDataAsync(..., draft.SchemaVersion, ...)` 传入原版本（不再硬编码 `ManualWallDefaults.SchemaVersion`），并移除 `MarkAsManualAsync` 调用；仅新建走 V000 + `WallSourceType.手动创建`。
5. **统一校验**：抽出 `ManualWallValidator.ValidateCommon`（WallId、Length、Height、Thickness≥100、坐标有限性），V000 额外追加钢柱起终点高度差与 X-Brace 约束；再叠加版本 DTO 反序列化 + `BimWallDtoBase.Validate()`（id/schema/contour/coreThickness）。
6. **DRY 解析**：把 `BimWallJsonParser` 中钢筋「方向 + 加工面 + 等差阵列」推断抽到 `ManualWallFeatureReaders`，供 V000/V001/V002 三个反解器共用，避免三份实现漂移。

### 版本能力矩阵

| 表单页签 | V000 | V001 | V002 |
| --- | --- | --- | --- |
| 基本信息 / 墙体类型 / 边模槽 | 可编辑 | 可编辑 | 可编辑 |
| 钢柱 | 可编辑（起终点） | 部分（origin.x + height） | 部分（origin.x + height） |
| 斜撑 | 可编辑（topPlate[].bracingCutouts） | 置灰（映射固定 2000mm） | 置灰（映射固定 2000mm） |
| 底部剪力钉 | bendingKeys.points | shearKeys.points | shearKeys.points |
| 顶部剪力钉 | topPlate[].studs.points | 同左 | 同左 |
| 钢筋 / 定位孔 / MEP 设备 | 可编辑 | 可编辑 | 可编辑 |
| MEP 管线 | mepCables | mepCables | mepCableCutouts |


### 数据流

```mermaid
flowchart LR
  A[左侧列表 来源筛选] --> B[TryLoadDraftAsync]
  B --> C{Registry.Resolve 版本}
  C -->|命中| D[editor.Read 回填 Tab]
  C -->|未注册| E[提示并跳转 JsonEditPage]
  D --> F[保存并转换]
  F --> G[editor.Write 补丁写回原 JSON]
  G --> H[SyncBimData 保留原版本与来源]
  H --> I[PipelineService 校验Bim→转换Mom→校验Mom]
  I --> J[刷新列表与状态提示]
```

### 性能与可靠性

- 列表查询沿用单条分页 SQL（Count + Skip/Take），新增 `!IsDeleted` 与可选 `SourceType` 条件，不产生 N+1。
- 载入为按主键单查 + 一次 `JObject`/DTO 反序列化；保存为单次 JSON 遍历 O(节点数)，不加载全量墙体大字段。
- 编辑器与注册表为单例缓存；`Write` 前统一 `JObject.Parse` 做格式兜底，`float` 值做 NaN/Infinity 过滤，失败即中止并回显原因。
- 日志沿用 `ILogger`：记录 `WallId`、版本、实体 Id 与被替换的节点组名；不打印完整 JSON 与业务坐标明细。

## 实现注意

- `SyncBimData` 会清空 `MomJsonData` 并把管线阶段重置为 `Imported`，因此「保存并转换」必须先 `SaveAsync` 再 `ConvertAsync`，严禁并行。
- 补丁写入时仅在墙长/墙高实际变化时才重建 `aacWallElevation.contour`，并保留原轮廓最小 X/Y 基点，避免整体平移导致加工坐标漂移。
- 重新写入 `columnAssemblies`、`shearKeys`、`topPlate[].studs`、`rebars`、`positioningHoles`、`mepCableCutouts` 时，需沿用原 `pn`/`holeDiameter`/`diameter`/`depth`/`width`/`hash` 等非表单字段（`mepCableCutouts` 按 `sn` 匹配原值，缺省用 `WallConstants.MepCableSlotDepth`=18、`MepCableSlotWidth`=30）。
- V002 的 `mepCables` 不参与加工，补丁只改 `mepCableCutouts`，`mepCables` 原样保留。
- `OnSelectedWallChanged` 的“脏数据确认 + 回退选中”需使用独立的抑制标志（如 `_suppressSelectionReload`），不复用 `_isApplyingConfig`。
- 新增绑定属性需与 XAML 严格一致（`SourceOptions`/`SelectedSourceOption`/`SchemaVersionText`/`IsColumnsEditable`/`IsBracingEditable`/`IsMepCableEditable`/`CapabilityHint`）。
- `BimWallEditorRegistry` 命名不以 `AppService` 结尾，不会被 `AddConventionalServices` 自动注册，须在 `App.xaml.cs` 手工 `AddSingleton`（与 `BimWallMapperFactory` 同处）。
- 不改动 `BimWallMapperV000/V001/V002`、`PipelineService`、`WallListPage`、`JsonEditPage`，控制改动半径。

## 架构设计

- 表现层 `ManualWallCreatePage.xaml`：来源下拉、来源列、版本徽标、页签 `IsEnabled`、能力提示条。
- 视图模型 `ManualWallCreateViewModel`：来源/项目/关键字查询编排、选择态与脏数据保护、版本能力暴露、保存并转换反馈、未注册版本跳转。
- 应用服务 `ManualWallAppService`：查询、`TryLoadDraftAsync`、按 Draft 保存（保留版本与来源）、预览。
- 版本层 `Services/ManualWall/Versions/`：编辑器适配器、注册表、补丁写入器、共用特征解析器。
- 转换层 `PipelineService` + `VersionMappers`：零改动复用。

## 目录结构

```
CncWallStation/
├── Services/ManualWall/Versions/
│   ├── IBimWallEditor.cs              # [NEW] 版本编辑器契约：Version/Capabilities/Read/Write/Validate
│   ├── BimWallEditorCapabilities.cs   # [NEW] 能力矩阵（Flags：Columns/Bracing/BottomKeys/TopKeys/Rebars/Holes/MepDevices/MepCables）+ 提示文案
│   ├── BimWallEditorRegistry.cs       # [NEW] 反射注册三个版本编辑器，Resolve(version) 精确命中，未注册返回 null
│   ├── ManualWallDraft.cs             # [NEW] 载入草稿：Config + SchemaVersion + SourceJson + Capabilities
│   ├── ManualWallFeatureReaders.cs    # [NEW] 共用反解：钢筋阵列推断、定位孔/剪力钉/顶板/MEP 映射
│   ├── BimWallJsonPatchWriter.cs      # [NEW] JObject 补丁工具：标量覆盖、节点组替换、轮廓重建、pn/孔径沿用
│   ├── BimWallEditorV000.cs           # [NEW] 复用 BimWallJsonParser/BimWallJsonBuilder，能力全开
│   ├── BimWallEditorV001.cs           # [NEW] columnAssemblies/shearKeys/topPlate[].studs/rebars/positioningHoles/mepDevices/mepCables 补丁
│   └── BimWallEditorV002.cs           # [NEW] 同 V001，MEP 写 mepCableCutouts（按 sn 沿用 depth/width）
├── Services/ManualWall/
│   ├── BimWallJsonParser.cs           # [MODIFY] 抽出钢筋阵列推断到 ManualWallFeatureReaders，其余行为不变
│   ├── BimWallJsonBuilder.cs          # [MODIFY] Validate 拆出通用校验到 ManualWallValidator，输出与错误文案保持不变
│   └── ManualWallValidator.cs         # [NEW] 版本无关校验（WallId/长/高/厚/坐标有限性）
├── Services/Application/
│   ├── IManualWallAppService.cs       # [MODIFY] QueryWallsAsync(来源)、TryLoadDraftAsync、SaveAsync(ManualWallDraft)、BuildPreview(draft)
│   └── ManualWallAppService.cs        # [MODIFY] 查询放开来源并排除软删除；载入改为 Draft；保存保留原版本与来源；保留旧 SaveAsync 重载
├── ViewModels/ManualWallCreateViewModel.cs  # [MODIFY] 来源筛选、版本徽标与能力、脏数据确认、版本化预览、未注册版本跳转 JsonEditPage
├── Views/ManualWallCreatePage.xaml    # [MODIFY] 来源下拉、来源列、版本徽标、页签 IsEnabled、能力提示条
├── Resources/Strings.resx             # [MODIFY] 新增来源/版本/能力提示等中文键
├── Resources/Strings.en.resx          # [MODIFY] 同步英文键
└── App.xaml.cs                        # [MODIFY] AddSingleton<BimWallEditorRegistry>()
```

## 关键代码结构

```
public interface IBimWallEditor
{
    string Version { get; }
    BimWallEditorCapabilities Capabilities { get; }
    ManualWallConfig Read(string json);
    string Write(string sourceJson, ManualWallConfig config);
    List<string> Validate(ManualWallConfig config);
}

public sealed class ManualWallDraft
{
    public ManualWallConfig Config { get; init; } = new();
    public string SchemaVersion { get; init; } = ManualWallDefaults.SchemaVersion;
    public string? SourceJson { get; init; }
    public BimWallEditorCapabilities Capabilities { get; init; } = BimWallEditorCapabilities.None;
}
```

## Agent Extensions

### SubAgent

- **code-explorer**
- Purpose: 实现三个版本编辑器前，系统性核对 V000/V001/V002 的 JSON 路径（columnAssemblies、shearKeys、topPlate、rebars、positioningHoles、mepCables、mepCableCutouts）与 `BimWallMapperV000/V001/V002` 实际取值位置，输出字段映射清单。
- Expected outcome: 形成可直接落地的三版本字段映射表，确保补丁写入字段名、层级与非表单字段沿用规则准确，避免写错路径导致转换失败或数据丢失。

### Skill

- **lsp-code-analysis**
- Purpose: 在改造 `IManualWallAppService` 与 `ManualWallConfig` 调用签名前，检索符号引用与调用层级，确认全部调用点及影响范围。
- Expected outcome: 输出被改动成员的引用清单，确保仅更新必要调用点、保留兼容重载，避免遗漏编译错误或运行时绑定失效。
</skill>