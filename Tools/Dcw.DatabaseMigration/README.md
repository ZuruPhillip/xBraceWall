# 统一数据库部署、迁移与回退

## 环境与账号

每次启动只选择一个环境。未设置 `DOTNET_ENVIRONMENT` 时，CNC 和 Splice 均使用 Development。数据库名区分大小写。启动时会拒绝环境名与连接串库名不匹配的配置。

| 环境 | 数据库 | 环境账号 | 部署内容 |
|---|---|---|---|
| Development | `Dcw_Dev` | `dcw_dev` | 历史生产数据、CNC 加工及授权 |
| Test | `Dcw_Test` | `dcw_test` | 表结构、生产线、工站、工序及初始管理员 |
| Production | `Dcw_Pro` | `dcw_pro` | 与测试环境相同的基础数据 |

配置按公共 JSON、环境 JSON、当前用户的受保护本地 JSON、环境变量的顺序覆盖。站编码来自 `Station:Code`。本地文件在 `%LOCALAPPDATA%\CncWallStation\<环境>\appsettings.local.json` 或 `%LOCALAPPDATA%\SpliceStation\<环境>\appsettings.local.json`。也可通过部署系统设置 `ConnectionStrings__Default`。不要将运行账号口令写入仓库、命令历史或日志。为新机器提供对应环境的受保护配置，无需再次创建数据库账号。

初始化完成后，可使用 `Provision-EnvironmentAccounts.ps1 -DeploymentUser <部署账号>` 首次建立三个独立运行账号。将部署密码经安全渠道传入临时进程环境变量 `MYSQL_PWD`，执行结束后清除。脚本要求三个账号及本地配置均未存在；如发生中断，先检查已创建的账号、权限和本地文件，禁止覆盖现有凭据。脚本不会授予全实例权限或 DROP 权限。配置只对当前 Windows 用户、SYSTEM 和本机管理员开放。

开发和测试环境默认不连接 PLC。只有显式提供 `OpcUa:SimulationEndpoint` 并将连接目标设为同一个模拟端点才允许连接。每站一台 PLC，证书和私钥留在本机。CNC 生产环境保留原 OPC UA 身份。工站模板应生成在 `Application/<工站名>`，配置实际站编码和 `Station:Process`，并在目标环境登记站点后启用。

## 模块与数据关系

| 所有者 | 表与约束 |
|---|---|
| Station | `production_line`、`station`、`workstation_user`、`user_station_role`、`workstation_account_guard` 及 OPC 配置。用户名在环境内唯一，角色按工站分配。节点和分组按站隔离。 |
| ProductionManager | 项目、导入批次、墙体、版本、切片、模具批次、工序、任务单及明细。每个墙体版本仅能关联一条任务单明细。 |
| CNC | `cnc_wall`、PLC 指令、校验、异常及加工记录。CNC 加工扩展引用公共墙体版本与任务单明细。OPC 写入历史进入带工站关联的 `opc_write_record`。 |
| 部署 | `schema_info`、`schema_migration_history`、`ef_migrations_history`。两个应用携带相同 SQL 资源，初始化在 MySQL 命名锁内顺序执行。 |

`Database:AutoInitialize=false` 时只校验。已发布的 SQL 资源及校验和须保持不变；未来变更应添加新的版本脚本。结构漂移或不兼容时停机核对，禁止清空版本历史重新执行。

手动导入按项目生成草稿单，审核后才生成工序任务。MES 可使用 `IProductionOrderService` 传入字符串外部单号、外部 ID、版本及明细 ID。相同来源、外部 ID 和版本返回原单；进入生产的记录拒绝覆盖。前段工序仍通过模具和切片追溯。生产结果 DTO 为后续通信保留。此版没有 MES 网络端点、消息重试、Glue 应用或 Splice 生产页面。

## 历史迁移

1. 确认所有旧客户端、后台任务及导入程序停止写旧库。保存旧程序和原配置，确保开发库尚未由客户端启动并写入默认管理员。
2. 使用 `mysqldump --single-transaction --routines --triggers --hex-blob --no-tablespaces --set-gtid-purged=OFF` 备份两个实际部署的旧库。将文件和 SHA-256 保存在权限受限的备份目录。若其他现场已经部署 Splice，应同时备份该库。
3. 构建 Release，将 `DCW_MIGRATION_CONNECTION` 设为带部署账号的目标连接串。迁移账号需能读取实际来源和写入目标库。令 `DOTNET_ENVIRONMENT=Development`，目标必须为 `Dcw_Dev`。下方命令从解决方案根目录运行。
4. 在当前现场设置 `DCW_SPLICE_NOT_DEPLOYED=1` 和 `DCW_FIRST_SPLICE_ADMIN=admin`。前者必须与源库确实不存在相符。后者只在首次迁移时为已有且启用的 CNC 管理员增授拼接工站管理员权限。不会创建新账号或改密码。两站均已部署时不要设置这两项。
5. `DCW_MIGRATION_REPORT` 指向受保护目录下的 JSON 文件。可将 `DCW_CNC_SETTINGS` 和 `DCW_SPLICE_SETTINGS` 指向实际部署过的工站 JSON，以便导入 OPC 设置；迁入开发库的自动连接保持关闭。两站存在同名账号时，核实身份后将 `DCW_IDENTITY_MAP` 指向 JSON 映射，例如 `{"ADMIN":"DcwCncStation"}`。未确认的同名账号会阻止执行。

```powershell
$cli = 'Tools/Dcw.DatabaseMigration/bin/Release/net8.0/Dcw.DatabaseMigration.dll'
dotnet $cli --check
if ($LASTEXITCODE -ne 0) { throw '预检未通过' }
dotnet $cli --apply
if ($LASTEXITCODE -ne 0) { throw '迁移失败，保留旧库并检查错误' }
```

默认模式与 `--check` 相同，只读取数据，列出行数及冲突。首次 `--apply` 先建结构，数据合并、历史单据、工站授权和完成标记在同一事务内提交。故障可在排除原因后重试；已提交的迁移不会二次导入，也不追赶旧库新增数据。映射报告包含源表、旧 ID 和目标 ID，应与备份一起保管。核对目标数据量、主外键、版本内容、用户密码哈希一致性及工站授权后才切换客户端。

测试库及生产库应分别设置匹配的环境和目标连接，仅执行 `dotnet $cli --initialize`。已有用户不会被重置；空环境的 admin 首次登录必须改密。不要对生产库运行自动化测试。

## 回退与验收

切换验收前保持旧库和程序可用。新系统尚无增量时，可停止新客户端、恢复旧配置和旧版本，再恢复旧系统写入。新系统已有业务写入时，同时停止新旧写入，备份新库、按版本、任务及加工记录核对增量，经业务确认后处理。不要把旧备份直接覆盖新库，也不要让两个版本同时写同一条线。

回归和迁移演练使用下列命令。命名管道演练会启动、停止并清理独立的本机 MySQL 8 实例。可增加 `--backup <文件> --sha256 <校验值>` 在临时实例恢复本次两库备份，再执行两次迁移。

```powershell
dotnet build xBraceWall.slnx -c Release
dotnet test xBraceWall.slnx -c Release --no-build -m:1
$env:PYTHONUTF8 = '1'
python Tools/Dcw.DatabaseMigration/rehearse.py
```

现场数据及测试结果见 [本次部署记录](Deployment-20261216.md)。


## OPC 连接字段与数据库 v2 升级

所有工站通过「系统设置 → OPC UA 连接设置」读取和保存本环境当前工站的配置。每个工站在 `opc_server` 中有一行，以 `station_id` 为主键。新工站使用以下默认值。升级时保留旧 JSON 中的已配置值，仅为空或缺失的键使用默认值。

| 字段 | 默认值 |
|---|---|
| `ip_address` | `192.168.95.182` |
| `port` | 4840 |
| `reconnect_interval_ms` | 1000 |
| `max_reconnect_interval_ms` | 30000 |
| `session_timeout_ms` | 30000 |
| `keep_alive_interval_ms` | 5000 |
| `security_policy` | `None` |
| `auto_connect` | false |
| `publishing_interval_ms` | 1000 |
| `sampling_interval_ms` | 500 |
| `notify_throttle_ms` | 200 |
| `accept_untrusted_certificates` | false |

保存后会断开本工站现有连接，下次连接使用新配置。本地证书及私钥位置保持不变。开发和测试环境仍需显式指定 `OpcUa:SimulationEndpoint` 才允许连接匹配的模拟端点。

本版将所有表的物理列名统一为小写 snake_case。`opc_node` 第一列为 `id`，第二列为 `station_id`。`Database/V1` 中的原始脚本仅供旧版校验和升级，不能用于创建新版数据库。

部署前停止所有旧客户端和写入服务，为每个环境分别备份并核验 SHA-256、记录逐表行数。使用对应环境的账号和连接串执行新版工具的 `--initialize`，按开发、测试、生产顺序核对每个库后再继续。核对范围包含业务表行数、配置值、工站覆盖、列名、列顺序及工序约束。旧客户端与新结构不兼容。需要回退时先停写，将该环境升级前的备份恢复到隔离实例并验证，确认无升级后增量或完成增量核对后，再切回旧版本及对应数据库。

2026-12-16 已对 Dcw_Dev、Dcw_Test、Dcw_Pro 完成备份和 v2 升级。三个环境各核对 29 张表和 3 条工站配置，业务表行数符合预期。备份及各库的 SHA-256、行数清单保存在部署机的 `%LOCALAPPDATA%/xBraceWall/database-backups/opc-columns-20261216-142005`。本次未连接现场 PLC。
