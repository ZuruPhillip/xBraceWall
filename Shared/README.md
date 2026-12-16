# XBrace 工站

数据库环境、模块边界、迁移工具、历史数据核对和回退步骤见 [统一数据库部署手册](../Tools/Dcw.DatabaseMigration/README.md)。独立库版本的维护说明已归档到 [历史文档](Legacy-Database.md)。

## 生成工站

从解决方案根目录运行以下命令。

~~~powershell
dotnet new install ./templates/XBraceStation
dotnet new xbrace-station -n AssemblyStation -o Application/AssemblyStation
dotnet sln xBraceWall.slnx add Application/AssemblyStation/AssemblyStation.csproj --solution-folder Application
dotnet build Application/AssemblyStation/AssemblyStation.slnx
~~~

在目标环境登记工站并设置 Station:Code 和 Station:Process。模板已引用公共 UI 和生产管理模块。工站上线前，管理员应为用户分配相应工站角色。

## 页面与生产服务

通过 AddStationPage 注册页面和权限，在两份语言资源中加入 Menu_ 和 TabHeader_ 对应键。修改数据前调用 WorkstationAuthorization.RequireAsync 校验当前会话。工站账号共用密码，各自拥有独立角色。

IMjsonImportService 处理手工导入，IProductionOrderService 统一创建、下发或取消生产任务单。IWallDataReader 读取设计版本，IProcessTaskService 负责工序任务流转。后续接入 MES 时可复用任务单服务。

新表需要同步维护 DbContext 映射和所有工站共用的版本化 SQL，覆盖空库初始化、旧版本升级和重复执行测试。已发布脚本不可原地修改。
