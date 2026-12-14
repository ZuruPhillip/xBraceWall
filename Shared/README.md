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

在新工程的 `appsettings.json` 中把 `ConnectionStrings:Default` 改为该工站的独立 MySQL 8 数据库连接串，也可以通过环境变量 `ConnectionStrings__Default` 配置。首次启动时，`Database:AutoInitialize` 为 `true` 会建表并初始化账号锁记录，数据库用户需要相应权限。按现场配置填写 `OpcUa` 的地址、端口、安全策略和证书信任选项。

```powershell
dotnet run --project ./AssemblyStation -- --bootstrap-admin
dotnet run --project ./AssemblyStation
```

先在管理员创建窗口输入账号和密码，再启动工站登录。按首次登录提示修改密码后，管理员可看到首页、节点配置、设置和用户管理。工站名决定本地语言偏好、登录名记录、旧节点文件和 OPC 证书的存放目录，部署后应沿用该名称。

## 添加页面

在工站的 `Views` 命名空间创建继承 `Page` 的 WPF 页面。在 `StationRuntime.Create` 的注册回调中按菜单顺序登记，例如：

```csharp
services.AddStationPage<InspectionPage>("Inspection", Permission.Preview);
```

在两份工站语言文件中添加 `Menu_Inspection` 和 `TabHeader_Inspection`。框架按会话权限生成菜单，并在打开页签时再次检查权限。涉及写入的服务应注入 `WorkstationAuthorization` 并在操作前调用 `RequireAsync`。

## 添加资源键

中文写入 `Resources/Strings.resx`，英文写入 `Resources/Strings.en.resx`。页面使用模板首页的 `xmlns:l` 声明，通过 `Text="{l:Loc Home_Welcome}"` 绑定。工站同名键优先，其次使用共用资源；缺少的键显示为 `#键名#`。`AppTitle` 控制窗口标题，`Auth_LoginProduct` 控制登录窗口的产品名。

## 扩展数据库

在工站的 `AppDbContext : StationDbContext` 添加业务实体、`DbSet` 和 EF 配置。覆盖 `OnModelCreating` 时先调用 `base.OnModelCreating(modelBuilder)`，以保留账号和节点的共用映射。

为已有部署升级业务表时实现 `IStationSchema`，在注册回调中调用 `services.AddSingleton<IStationSchema, InspectionSchema>()`。`CreateOrUpgradeAsync` 在自动初始化开启时运行，使用幂等 DDL，并在需要时调用自身的兼容检查。`EnsureCompatibilityAsync` 在自动初始化关闭时运行，只处理应用必需的兼容步骤。初始化器负责连接错误重试。手工维护共用表时可使用 `XBrace.Station/Database/Sql/` 中的脚本。
