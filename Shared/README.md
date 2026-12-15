# 搭建 XBrace 工站

在 Windows 上安装 .NET 8 桌面运行时，使用支持 `.slnx` 的 .NET SDK（9.0.200 或更新）。以下命令从仓库根目录执行。

## 生成工站

```powershell
dotnet new install ./templates/XBraceStation
dotnet new xbrace-station -n AssemblyStation -o AssemblyStation
dotnet sln xBraceWall.slnx add ./AssemblyStation/AssemblyStation.csproj
dotnet build ./AssemblyStation/AssemblyStation.slnx
```

生成目录应与 `DCW`、`Shared` 同级。模板通过相对路径引用共用工程。BIM 模型及版本识别位于 `BimWallData`。各工站的 UI 引用 `XBrace.Station.Wpf`，通过它取得核心服务和 BIM 类型。

## 首次登录

在新工程的 `appsettings.json` 中把 `ConnectionStrings:Default` 改为该工站的独立 MySQL 8 数据库连接串，也可以通过环境变量 `ConnectionStrings__Default` 配置。按现场配置填写 `OpcUa` 的地址、端口、安全策略和证书信任选项。

首次正常启动时，`Database:AutoInitialize=true` 会在建表后为空用户表创建管理员 `admin`。使用部署时约定的初始密码登录，末位为全角感叹号 `！`，按提示设置个人密码。已有用户的工站继续使用现有账号。

手工建库时，在工站数据库依次执行 [账号表脚本](XBrace.Station/Database/Sql/09_upgrade_workstation_users.sql) 和 [管理员种子脚本](XBrace.Station/Database/Sql/10_seed_workstation_admin.sql)。

```powershell
dotnet run --project ./AssemblyStation
```

空库首次启动时也可显式传入 `--bootstrap-admin`，通过窗口自行指定首个管理员。工站名决定本地语言偏好、登录名记录、旧节点文件和 OPC 证书的存放目录，部署后应沿用该名称。

## 添加页面

在工站的 `Views` 命名空间创建继承 `Page` 的 WPF 页面。在 `StationRuntime.Create` 的注册回调中按菜单顺序登记，例如：

```csharp
services.AddStationPage<InspectionPage>("Inspection", Permission.Preview);
```

在两份工站语言文件中添加 `Menu_Inspection` 和 `TabHeader_Inspection`。框架按会话权限生成菜单，并在打开页签时再次检查权限。涉及写入的服务应注入 `WorkstationAuthorization` 并在操作前调用 `RequireAsync`。

## 添加资源键

中文写入 `Resources/Strings.resx`，英文写入 `Resources/Strings.en.resx`。页面使用模板首页的 `xmlns:l` 声明，通过 `Text="{l:Loc Home_Welcome}"` 绑定。工站同名键优先，其次使用共用资源。缺少的键显示为 `#键名#`。`AppTitle` 控制窗口标题，`Auth_LoginProduct` 控制登录窗口的产品名。

## 扩展数据库

在工站的 `AppDbContext : StationDbContext` 添加业务实体、`DbSet` 和 EF 配置。覆盖 `OnModelCreating` 时先调用 `base.OnModelCreating(modelBuilder)`，以保留账号和节点的共用映射。

为已有部署升级业务表时实现 `IStationSchema`，在注册回调中调用 `services.AddSingleton<IStationSchema, InspectionSchema>()`。`CreateOrUpgradeAsync` 在自动初始化开启时运行，使用幂等 DDL，并在需要时调用自身的兼容检查。`EnsureCompatibilityAsync` 在自动初始化关闭时运行，只处理应用必需的兼容步骤。初始化器负责连接错误重试。手工维护共用表时可使用 `XBrace.Station/Database/Sql/` 中的脚本。

## 中央生产库 AACWallProduction

在同一台 MySQL 8.0 服务器上按顺序执行 [建库脚本](XBrace.Production/Database/Sql/01_create_production_database.sql) 和 [建表脚本](XBrace.Production/Database/Sql/02_production_schema.sql)。建表脚本包含八道工序和结构版本 1。部署账号需要中央库的读写权限。工站启动时读取 `SchemaInfo`，核对通过后开放生产服务。

CNC 和 Splice 已配置 `ConnectionStrings:Production` 为 `Database=AACWallProduction`，服务器地址和登录信息取自各自的 `ConnectionStrings:Default`。独立配置中央库账号时，使用完整连接串或环境变量 `ConnectionStrings__Production`。新工站引用 `XBrace.Production.csproj`，在带配置的工站注册回调中声明所属工序。

```csharp
services.AddXBraceProduction(configuration, ProcessCode.Splice);
```

导入根目录中的 `<数字楼层>/Walls/*.mjson`。目录导入和单文件导入都会识别相同的项目和墙体。单文件位于此结构以外时，以父目录名作为项目，楼层为 1。原文采用 UTF-8，哈希包含 BOM、空白和换行。工站通过 `IMjsonImportService` 导入，通过 `IWallDataReader` 读取原文和砖块。审核使用 `IWallReleaseService`。配料工站通过 `IMouldBatchService` 排模，各工站通过 `IProcessTaskService` 查询、领取和完成任务。

CNC 的 PLC、预检和 JSON 编辑页可输入 `项目名/墙体编码` 来定位跨项目同名的墙。

CNC 墙体清单保留正在生产的已发布版本，有新稿时显示“新版本待审核”。发布前如已有砖块排模或墙体任务开工，原发布版本继续生产。零砖墙发布后直接进入墙体产线首道工序。

### 迁移已有 CNC 作业

确认本地 Wall 表具有 `CentralWallId`、`CentralVersionId` 及唯一索引。工站启动时会补齐。手工升级可在 CNC 库中运行 [10_upgrade_central_wall_links.sql](../DCW/documents/sql/10_upgrade_central_wall_links.sql)。首次部署应先迁移已有记录，再开放新数据导入。

启动已部署的 CNC 程序时加上 `--migrate-to-production` 参数。

用具备编辑、审核和控制权限的工站账号登录。迁移逐面处理未删除且尚未关联中央库的作业，可在中断后重跑。已审核的历史墙使用标有 `LEGACY` 的占位模具批次记录四道 AAC 工序完成，砖块均记为已切割，Splice 和 Flip 记为完成。CNC 待校验、待加工映射为待生产，加工中、暂停、中止、异常映射为生产中，待质检及以后的状态映射为 CNC 已完成并解锁 Glue。未审核的墙保留为待审核版本。
