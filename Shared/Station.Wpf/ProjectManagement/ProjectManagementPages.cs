using Microsoft.Extensions.DependencyInjection;
using ProductionManager.ManualWall.Versions;
using Station.Security;
using Station.Wpf.Bim;
using Station.Wpf.Views;
using ProductionManager.Services;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;

namespace Station.Wpf.ProjectManagement;

public static class ProjectManagementPages
{
    public static IServiceCollection AddProjectManagement(this IServiceCollection services, Action<IServiceCollection>? registerInspection = null)
    {
        services.AddStationPage<ProjectWallsPage>("WallList", Permission.Walls);
        services.AddSingleton<BimWallEditorRegistry>();
        services.AddStationPage<ManualWallCreatePage>("ManualWallCreate", Permission.EditWall);
        services.AddStationPage<ProductionOrdersPage>("ProductionOrders", Permission.Walls);
        services.AddBimPreview();
        registerInspection?.Invoke(services);
        return services.AddStationPage<UserManagementPage>("Users", Permission.ManageUsers);
    }
}

public sealed class ProjectWallsPage : Page
{
    private readonly BimWallList wallList;
    private readonly TextBlock status = new() { Margin = new Thickness(12,4,12,4), TextWrapping = TextWrapping.Wrap };

    internal void ShowWall(long versionId, string message)
    {
        status.Text = message;
        wallList.FocusVersion(versionId);
    }

    public ProjectWallsPage(BimWallList list, IMjsonImportService imports,IWallReleaseService releases,WorkstationSession session)
    {
        var panel=new DockPanel();
        wallList = list;
        list.UseProjectMode();
        void Action(string labelKey, bool beforePipeline, Permission permission,Func<Task> run)
        {
            if (!session.Allows(permission)) return;
            list.AddProjectAction(labelKey, beforePipeline, async (_,_) =>
            {
                list.IsEnabled = false;
                try { await run(); await list.ReloadAsync(); }
                catch (Exception ex) { status.Text = ex.GetBaseException().Message; }
                finally { list.IsEnabled = true; }
            });
        }
        void Report(ImportResult r)=>status.Text=$"任务单 {r.OrderNo??"—"}   新墙 {r.Batch.NewWalls}   新版本 {r.Batch.NewVersions}   重复 {r.Batch.Unchanged}   跳过 {r.Batch.Skipped}   失败 {r.Batch.Failed}\n"+string.Join("\n",r.Errors.Concat(r.SkippedFiles));
        Action("WallList_Bulk", true, Permission.EditWall,async()=>{var dlg=new OpenFolderDialog();if(dlg.ShowDialog()==true) Report(await imports.ImportFolderAsync(dlg.FolderName));});
        Action("WallList_Single", true, Permission.EditWall,async()=>{var dlg=new OpenFileDialog{Filter="MJSON / JSON|*.mjson;*.json"};if(dlg.ShowDialog()==true) Report(await imports.ImportFileAsync(dlg.FileName));});
        async Task ChangeWalls(string title, Func<long, Task> change)
        {
            var ids = list.CheckedVersionIds;
            if (ids.Length == 0) { status.Text = "请先勾选墙体。"; return; }
            if (ids.Length > 1 && MessageBox.Show($"确认对本页勾选的 {ids.Length} 面墙执行{title}？", title, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            int completed = 0;
            try { foreach (var id in ids) { await change(id); completed++; } }
            catch (Exception ex) { status.Text = $"{title}已完成 {completed}/{ids.Length}，已停止。{ex.GetBaseException().Message}"; return; }
            status.Text = $"{title}已完成 {completed} 面墙。";
        }
        Action("WallList_Release", false, Permission.AuditWall,()=>ChangeWalls("审核下发", id=>releases.ReleaseAsync(id)));
        Action("WallList_Withdraw", false, Permission.AuditWall,()=>ChangeWalls("撤审", id=>releases.WithdrawAsync(id)));
        DockPanel.SetDock(status,Dock.Bottom);
        panel.Children.Add(status);panel.Children.Add(list);Content=panel;
    }
}
