# MOM 渲染与数据预检

CNC 和项目管理共同引用 WallInspection.Wpf。其他 WPF 客户端接入时，先注册当前环境的工作站账号服务、生产服务和用于读取 CNC 加工数据的 IDbContextFactory<CncDbContext>，再调用 AddWallInspection()。项目不需要引用 CNC 可执行程序。两个菜单分别检查 Permission.Preview 和 Permission.Precheck。注册入口不包含设备控制或 PLC 下发服务。

MOM 页面读取当前墙体已有的 MOM JSON。未生成 MOM 时，页面会提示缺少数据。MomWall3D.html 随模块发布至 Resources/Htmls；WebView2 加载三维库时沿用该 HTML 内的 CDN 地址，因此现场完全离线时不能保证渲染。数据预检沿用 CNC 的单墙和批量校验、加工数据状态更新、历史对比及导出行为。同一环境的数据由两个客户端共享。

公共页面位于 WallInspection.Wpf.Views。原模型、校验器和 EF 迁移保留 CncStation 命名空间，以兼容现有调用和模型标识。

墙体清单中的「执行管道」将所选 BIM 通过对应版本的转换器生成 MOM。设计结果写入 wall_version.mom_json，现场修订结果写入 production_item_revision.mom_json。工具栏优先处理当前页勾选的墙体，右键菜单只处理当前行。转换不领取任务、不修改加工状态，也不生成或下发 PLC 指令。右键打开已有 MOM 时会优先读取该版本的结果，缺失时可读取版本和修订均匹配的 CNC 加工记录。

部署时请一并更新使用该数据库的客户端（包括拼接工站）以及独立迁移工具。统一初始化器通过 wall_mom_models_1 增量升级增加两个可空字段，原有历史迁移校验和不变。关闭 AutoInitialize 的客户端需要在数据库升级完成后再启动。
