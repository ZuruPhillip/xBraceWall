using CncStation.EntityFrameworkCore;
using CncStation.Services.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ProductionManager;
using ProductionManager.Services;
using ProductionManager.Entities;
using Station.Extensions;
using Station.Security;
using Station.Services.Application;
using Station.Services.OpcUa;
using Station.Wpf.ProjectManagement;
using WallInspection.Wpf;
using Xunit;

namespace CncStation.Test;

public sealed class MySqlWorkflowTests
{
    private sealed class MySqlRehearsalAttribute : FactAttribute
    {
        public MySqlRehearsalAttribute()
        {
            if (Environment.GetEnvironmentVariable("DCW_REHEARSAL_PIPE") == null) Skip = "Run Tools/Dcw.DatabaseMigration/rehearse.py";
        }
    }

    [MySqlRehearsal]
    public async Task IsolatedMySqlImportAndRelease()
    {
        var connection = Environment.GetEnvironmentVariable("DCW_REHEARSAL_PIPE");
        Assert.NotNull(connection);
        var target = new MySqlConnector.MySqlConnectionStringBuilder(connection);
        Assert.Equal("Dcw_Test", target.Database);
        Assert.Equal(MySqlConnector.MySqlConnectionProtocol.NamedPipe, target.ConnectionProtocol);
        Assert.StartsWith("dcw_",target.PipeName);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["ConnectionStrings:Default"]=connection, ["Station:Code"]="CNC_01", ["Database:AutoInitialize"]="false"
        }).Build();
        var options = App.CreateStationOptions() with { Code="CNC_01", EnvironmentInfo=Station.StationEnvironment.Resolve("Test") };
        var services = new ServiceCollection();
        services.AddLogging().AddSingleton<IConfiguration>(config);
        services.AddXBraceStation<CncDbContext>(config,options);
        StationRegistration.Configure(services,config);
        await using var provider = services.BuildServiceProvider();
        foreach (var hosted in provider.GetServices<IHostedService>()) await hosted.StartAsync(default);
        await using var scope = provider.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var accounts = sp.GetRequiredService<WorkstationAccounts>();
        var identity = await accounts.AuthenticateAsync("admin","Zuru123!");
        Assert.NotNull(identity);
        var user = await accounts.ChangePasswordAsync(identity,"integration-test-only");
        sp.GetRequiredService<WorkstationSession>().Start(user);
        await CheckPagesAsync(sp, projectClient: false);
        var opc = sp.GetRequiredService<IOpcUaService>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => opc.ConnectAsync());
        var initial = opc.GetCurrentConfig();
        Assert.Equal(4840,initial.Port);
        Assert.False(initial.AutoConnect);
        var changed = initial.Copy();
        changed.Port = 4848;
        changed.KeepAliveIntervalMs = 6123;
        await sp.GetRequiredService<OpcSettingsAppService>().SaveAsync(changed);
        Assert.Equal(4848,opc.GetCurrentConfig().Port);
        Assert.Equal(6123,opc.GetCurrentConfig().KeepAliveIntervalMs);
        var nodes = sp.GetRequiredService<IOpcNodeAppService>();
        var cncGroup = await nodes.CreateGroupAsync("shared", null);
        await nodes.CreateNodeAsync(new() { NodeId="ns=2;s=test", GroupId=cncGroup.Id });
        var spliceConfig = new ServiceCollection();
        spliceConfig.AddLogging().AddSingleton<IConfiguration>(config);
        spliceConfig.AddXBraceStation<CncDbContext>(config, options with { Code="SPLICE_01" });
        await using var splice = spliceConfig.BuildServiceProvider();
        foreach (var hosted in splice.GetServices<IHostedService>()) await hosted.StartAsync(default);
        await using var second = splice.CreateAsyncScope();
        var otherAccounts = second.ServiceProvider.GetRequiredService<WorkstationAccounts>();
        var spliceIdentity = await otherAccounts.AuthenticateAsync("admin","integration-test-only");
        Assert.NotNull(spliceIdentity);
        second.ServiceProvider.GetRequiredService<WorkstationSession>().Start(spliceIdentity);
        Assert.Equal(4840,second.ServiceProvider.GetRequiredService<IOpcUaService>().GetCurrentConfig().Port);
        var otherNodes = second.ServiceProvider.GetRequiredService<IOpcNodeAppService>();
        Assert.Empty(await otherNodes.GetNodesAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => otherNodes.CreateNodeAsync(new() { NodeId="bad",GroupId=cncGroup.Id }));
        var otherGroup = await otherNodes.CreateGroupAsync("shared",null);
        await otherNodes.CreateNodeAsync(new() { NodeId="ns=2;s=test",GroupId=otherGroup.Id });
        Assert.Single(await nodes.GetNodesAsync());
        var importer = sp.GetRequiredService<IMjsonImportService>();
        var result = await importer.ImportWallAsync("integration", "w1",1,"{}");
        Assert.Empty(result.Errors);
        var data = sp.GetRequiredService<IDbContextFactory<ProductionDbContext>>();
        await using var db = await data.CreateDbContextAsync();
        Assert.Equal(3,(await db.Database.GetAppliedMigrationsAsync()).Count());
        var order = await db.Orders.SingleAsync(o => o.OrderNo==result.OrderNo);
        await sp.GetRequiredService<IProductionOrderService>().ReleaseAsync(order.Id, default);
        var cnc = sp.GetRequiredService<IDbContextFactory<CncDbContext>>();
        await using var jobs = await cnc.CreateDbContextAsync();
        var job = await jobs.Walls.SingleAsync(w => w.ProjectName=="integration");
        Assert.Equal(1,job.AuditStatus);
        var tasks = db.ProcessTasks.Where(t => t.WallVersionId==job.CentralVersionId);
        Assert.Equal(4, await tasks.CountAsync());
        await tasks.Where(t => t.ProcessCode==ProcessCode.Cnc).ExecuteUpdateAsync(u => u.SetProperty(t => t.Status,ProcessTaskStatus.Ready));
        job.UpdateStatus(1,"admin");
        await jobs.SaveChangesAsync();
        var machining = sp.GetRequiredService<IMachiningAppService>();
        await machining.StartMachiningAsync(job.Id,"admin");
        await machining.CompleteMachiningAsync(job.Id,"admin");
        Assert.Equal(ProcessTaskStatus.Completed,(await tasks.SingleAsync(t => t.ProcessCode==ProcessCode.Cnc)).Status);
        Assert.Equal(1,await jobs.MachiningRecords.CountAsync());

        var fixture = Newtonsoft.Json.Linq.JObject.Parse(await System.IO.File.ReadAllTextAsync(
            System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "Wall1.mjson")));
        fixture["id"] = "W2";
        var design = fixture.ToString();
        var secondImport = await importer.ImportWallAsync("integration","W2",1,design);
        Assert.Empty(secondImport.Errors);
        var secondOrder = await db.Orders.SingleAsync(o=>o.OrderNo==secondImport.OrderNo);
        await sp.GetRequiredService<IProductionOrderService>().ReleaseAsync(secondOrder.Id,default);
        var version = await db.WallVersions.SingleAsync(v=>v.Wall.WallCode=="W2");
        var queue = db.ProcessTasks.Where(t=>t.WallVersionId==version.Id && t.ProcessCode==ProcessCode.Cnc);
        await queue.ExecuteUpdateAsync(u=>u.SetProperty(t=>t.Status,ProcessTaskStatus.Ready));
        var taskId = await queue.Select(t=>t.Id).SingleAsync();
        Assert.True(await sp.GetRequiredService<IProcessTaskService>().ClaimAsync(taskId));
        var revisions = sp.GetRequiredService<TaskRevisionService>();
        var source = await revisions.OpenAsync(taskId);
        long dispatch;
        await using (var lease = await revisions.AcquireDispatchLeaseAsync(taskId))
        {
            dispatch = await revisions.BeginDispatchAsync(taskId,version.Id,null,Guid.NewGuid().ToString(),null);
            await Assert.ThrowsAsync<InvalidOperationException>(()=>revisions.VerifyStoppedAsync(taskId,dispatch,"核对孤立请求"));
        }
        await revisions.VerifyStoppedAsync(taskId,dispatch,"独立测试，确认发送中断，尚未执行");
        var json = Newtonsoft.Json.Linq.JObject.Parse(design);
        json["correctionNote"]="fixture";
        var revision = await revisions.ApplyAsync(source,json.ToString(),"测试修正");
        var projection = await jobs.Walls.AsNoTracking().SingleAsync(w=>w.CentralVersionId==version.Id);
        Assert.Equal(revision,projection.EffectiveRevisionId);
        Assert.Equal(json.ToString(),projection.BimJsonData);
        Assert.Equal(design,version.BimJson);
        Assert.Equal(DispatchStatus.Unknown,(await db.Dispatches.SingleAsync(d=>d.Id==dispatch)).Status);
        // Read and inspect the same effective wall from the project client's service graph.
        var project = new ServiceCollection();
        project.AddLogging().AddSingleton<IConfiguration>(config);
        project.AddXBraceStation<CncDbContext>(config, options with { Name = "ProjectManagement" });
        project.AddXBraceProduction(config, ProcessCode.Cnc);
        project.AddProjectManagement(s => s.AddWallInspection());
        await using var projectProvider = project.BuildServiceProvider();
        foreach (var hosted in projectProvider.GetServices<IHostedService>()) await hosted.StartAsync(default);
        await using var projectScope = projectProvider.CreateAsyncScope();
        var servicesForProject = projectScope.ServiceProvider;
        servicesForProject.GetRequiredService<WorkstationSession>().Start(user);
        await CheckPagesAsync(servicesForProject, projectClient: true);
        var projectAccounts = servicesForProject.GetRequiredService<WorkstationAccounts>();
        await projectAccounts.CreateAsync(user,"operator","Operator",WorkstationRole.Operator,"temporary-account");
        Assert.Null(await otherAccounts.AuthenticateAsync("operator","temporary-account"));
        var operatorId = (await projectAccounts.ListAsync(user)).Single(u => u.Username=="operator").Id;
        await projectAccounts.SetStationRoleAsync(user,operatorId,"SPLICE_01",WorkstationRole.ReadOnly);
        Assert.Equal(WorkstationRole.ReadOnly,(await otherAccounts.AuthenticateAsync("operator","temporary-account"))!.Role);
        await projectAccounts.SetStationRoleAsync(user,operatorId,"SPLICE_01",null);
        Assert.Null(await otherAccounts.AuthenticateAsync("operator","temporary-account"));
        var wall = await servicesForProject.GetRequiredService<IWallAppService>().GetDetailAsync(projection.Id);
        Assert.NotNull(wall);
        var reader = sp.GetRequiredService<BimWallReader>();
        var designRow = (await reader.ListAsync(false, "integration", "W2")).Single();
        var taskRow = (await reader.ListAsync(true, "integration", "W2")).Single();
        var projectModels = servicesForProject.GetRequiredService<WallModelActions>();
        var cncModels = sp.GetRequiredService<WallModelActions>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => projectModels.ReadMomAsync(designRow));
        await projectModels.ConvertAsync(designRow);
        Assert.Contains("W2", (await cncModels.ReadMomAsync(designRow)).MomJsonData);
        Assert.Null(await db.Revisions.Where(r => r.Id == revision).Select(r => r.MomJson).SingleAsync());
        await cncModels.ConvertAsync(taskRow);
        Assert.Contains("W2", (await projectModels.ReadMomAsync(taskRow)).MomJsonData);
        await Assert.ThrowsAsync<InvalidOperationException>(() => cncModels.ConvertAsync(taskRow with { RevisionId = null }));
        Assert.Null(await jobs.Walls.Where(w => w.Id == projection.Id).Select(w => w.MomJsonData).SingleAsync());
        Assert.Equal(ProcessTaskStatus.InProgress, await queue.Select(t => t.Status).SingleAsync());
        var checker = servicesForProject.GetRequiredService<CncStation.Services.DataCheck.IDataCheckService>();
        await checker.CheckSingleWallAsync(projection.Id, user.Username);
        Assert.NotEmpty(await sp.GetRequiredService<CncStation.Services.DataCheck.IDataCheckService>().GetHistoryAsync(projection.Id));

        var manual = servicesForProject.GetRequiredService<ManualWallCreationService>();
        var input = new ProductionManager.ManualWall.ManualWallConfig
        {
            ProjectName = "manual", WallId = "M1", WallName = "First", Floor = 2,
            WallType = ProductionManager.ManualWall.WallType.AacWall, Length = 3000, Height = 2400, Thickness = 200
        };
        input.Floor = 0;
        await Assert.ThrowsAsync<ArgumentException>(() => manual.CreateAsync(input));
        Assert.DoesNotContain("manual", await manual.ListProjectsAsync());
        input.Floor = 2;
        var created = await manual.CreateAsync(input);
        Assert.Contains("manual", await manual.ListProjectsAsync());
        var draft = await db.Orders.SingleAsync(o => o.OrderNo == created.OrderNo);
        Assert.Equal(OrderStatus.Draft, draft.Status);
        var row = (await reader.ListAsync(false, "manual", "M1")).Single();
        Assert.Equal(ManualWallCreationService.Preview(input), await reader.ReadAsync(row));
        Assert.Equal(row.VersionId, (await db.OrderItems.SingleAsync(i => i.ProductionOrderId == draft.Id)).WallVersionId);
        Assert.Equal(1, (await db.Walls.SingleAsync(w => w.Id == created.Id)).SourceType);
        var batches = await db.ImportBatches.CountAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => manual.CreateAsync(input));
        input.Length = 3200;
        await Assert.ThrowsAsync<InvalidOperationException>(() => manual.CreateAsync(input));
        Assert.Equal(batches, await db.ImportBatches.CountAsync());
        Assert.Equal(1, await db.WallVersions.CountAsync(v => v.WallId == created.Id));
        await projectModels.ConvertAsync(row);
        Assert.Contains("M1", (await projectModels.ReadMomAsync(row)).MomJsonData);
        var local = await jobs.Walls.SingleAsync(w => w.CentralWallId == created.Id);
        var editService = servicesForProject.GetRequiredService<PendingWallEditService>();
        var pending = await editService.OpenAsync(row.VersionId);
        await jobs.Walls.Where(w => w.Id == local.Id).ExecuteUpdateAsync(u => u.SetProperty(w => w.MomJsonData, "old"));
        jobs.PlcInstructions.Add(new() { WallId = local.Id, UpdatedBy = user.Username, UpdatedAt = DateTime.UtcNow });
        await jobs.SaveChangesAsync();
        await editService.SaveAsync(pending, pending.Json, "Updated manual wall", 3);
        var refreshed = await jobs.Walls.AsNoTracking().SingleAsync(w => w.Id == local.Id);
        Assert.Equal(("Updated manual wall", 3, local.DesignEditNumber + 1), (refreshed.WallName, refreshed.Floor, refreshed.DesignEditNumber));
        Assert.Null(refreshed.MomJsonData);
        Assert.False(await jobs.PlcInstructions.AnyAsync(i => i.WallId == local.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => projectModels.ReadMomAsync(row));
        await projectModels.ConvertAsync(row);
        Assert.Contains("M1", (await projectModels.ReadMomAsync(row)).MomJsonData);
        await checker.CheckSingleWallAsync(local.Id, user.Username);
        Assert.NotEmpty(await checker.GetHistoryAsync(local.Id));
        await servicesForProject.GetRequiredService<IProductionOrderService>().ReleaseAsync(draft.Id, default);
        Assert.Equal(4, await db.ProcessTasks.CountAsync(t => t.WallVersionId == row.VersionId));
        var manualQueue = db.ProcessTasks.Where(t => t.WallVersionId == row.VersionId && t.ProcessCode == ProcessCode.Cnc);
        await manualQueue.ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, ProcessTaskStatus.Ready));
        var manualTask = await manualQueue.Select(t => t.Id).SingleAsync();
        Assert.True(await sp.GetRequiredService<IProcessTaskService>().ClaimAsync(manualTask));
        var document = await revisions.OpenAsync(manualTask);
        var edit = new Station.Wpf.ManualWall.TaskWallForm(
            new ProductionManager.ManualWall.Versions.BimWallEditorV000(), document.Json, document.Project);
        edit.AddMepDeviceCommand.Execute(null);
        edit.MepDevices[0].X = 500;
        edit.MepDevices[0].Y = 400;
        var corrected = await revisions.ApplyAsync(document, edit.Build(), "coordinate regression",
            sp.GetRequiredService<Station.Wpf.ManualWall.IWallCoordinatePreview>());
        var persisted = await db.Revisions.AsNoTracking().SingleAsync(r => r.Id == corrected);
        var point = Newtonsoft.Json.Linq.JObject.Parse(persisted.BimJson)["mepDevices"]![0]!["position"]!;
        Assert.Equal(2500, (int)point["x"]!);
        Assert.Equal(2000, (int)point["y"]!);
        Assert.NotNull(persisted.MomJson);
        Assert.Equal(document.Json, await reader.ReadAsync(row));
        Assert.Null(await jobs.Walls.Where(w => w.Id == local.Id).Select(w => w.MomJsonData).SingleAsync());
        input.ProjectName = "integration";
        Assert.NotEqual(created.Id, (await manual.CreateAsync(input)).Id);
    }

    // WPF constructs controls on an STA thread. No window or equipment connection is needed.
    private static Task CheckPagesAsync(IServiceProvider services, bool projectClient)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                if (projectClient)
                {
                    var orders = services.GetRequiredService<ProductionOrdersPage>();
                    Assert.IsType<System.Windows.Controls.DataGrid>(orders.FindName("Orders"));
                    var accounts = services.GetRequiredService<Station.Wpf.Views.UserManagementPage>();
                    Assert.IsType<System.Windows.Controls.TextBox>(accounts.FindName("StationCode"));
                }
                else
                {
                    Assert.Null(services.GetService<Station.Wpf.Views.UserManagementPage>());
                    using var settings = ActivatorUtilities.CreateInstance<Station.Wpf.ViewModels.SettingPageViewModel>(services);
                    var page = new Station.Wpf.Views.SettingPage(settings);
                    Assert.Same(settings,page.DataContext);
                    Assert.Contains("Dcw_Test",settings.StationDescription);
                    Assert.Contains("CNC_01",settings.StationDescription);
                    var strings = App.CreateStationOptions().Resources;
                    foreach (var culture in new[] { "en-US","zh-CN" })
                        Assert.False(string.IsNullOrWhiteSpace(strings.GetString("Menu_ProductionOrders",System.Globalization.CultureInfo.GetCultureInfo(culture))));
                }
                completion.SetResult();
            }
            catch (Exception ex) { completion.SetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }
}
