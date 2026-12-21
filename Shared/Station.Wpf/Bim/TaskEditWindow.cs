using System.Windows;
using System.Windows.Controls;
using Station.Wpf.JsonEditor;
using ProductionManager.Services;

namespace Station.Wpf.Bim;

internal sealed class TaskEditWindow : Window
{
    internal TaskEditWindow(TaskDocument document,TaskRevisionService revisions, ManualWall.IWallCoordinatePreview? preview=null)
    {
        Title=$"手动编辑 · {document.WallCode} · 任务 {document.TaskId}"; Width=1050;Height=730;
        var model=new JsonEditorViewModel();model.LoadDocument(document.Json);
        var tabs=new TabControl();
        var raw=new TabItem{Header="JSON · BIM",Content=new JsonEditorControl{DataContext=model}};
        var schema=BimWallData.VersionMappers.BimDataVersionResolver.ResolveVersion(document.Json);
        ProductionManager.ManualWall.Versions.IBimWallEditor? adapter=schema switch {
            "0.0.0"=>new ProductionManager.ManualWall.Versions.BimWallEditorV000(),"0.0.1"=>new ProductionManager.ManualWall.Versions.BimWallEditorV001(),
            "0.0.2"=>new ProductionManager.ManualWall.Versions.BimWallEditorV002(), _=>null};
        ManualWall.TaskWallForm? form=null; TabItem? feature=null;
        if(adapter!=null)
        {
            try{
                form=new ManualWall.TaskWallForm(adapter,document.Json,document.Project){PreviewService=preview};
                feature=new TabItem{Header="手动编辑",Content=new ManualWall.TaskWallFormView{DataContext=form}};
                tabs.Items.Add(feature);
            }catch(Exception ex){raw.ToolTip="无法读取表单，可在 JSON 中修复："+ex.Message;}
        }
        tabs.Items.Add(raw);
        tabs.SelectionChanged+=(_,e)=>{
            if(e.OriginalSource!=tabs || form==null || feature==null)return;
            if(tabs.SelectedItem==raw && form.IsDirty){tabs.SelectedItem=feature;MessageBox.Show("当前表单有修改，请先保存或关闭后重新打开。");}
            else if(tabs.SelectedItem==feature && model.HasChanges){tabs.SelectedItem=raw;MessageBox.Show("JSON 有修改，请先保存或关闭后重新打开。");}
        };
        var root=new DockPanel();var actions=new WrapPanel{Margin=new Thickness(8)};
        var reason=new TextBox{Width=300,MaxLength=1024}; var apply=new Button{Content="应用修正"};
        actions.Children.Add(new Label{Content="修正原因"});actions.Children.Add(reason);actions.Children.Add(apply);
        DockPanel.SetDock(actions,Dock.Top);root.Children.Add(actions);root.Children.Add(tabs);Content=root;
        apply.Click+=async(_,_)=>{
            string json;
            IsEnabled=false;
            try
            {
                var manual = tabs.SelectedItem == feature && form != null;
                if (manual)
                {
                    ((ManualWall.TaskWallFormView)feature!.Content).EnsureValidInput();
                    json = form!.Build();
                }
                else if (!model.TryGetDocument(out json)) return;
                await revisions.ApplyAsync(document, json, reason.Text, manual ? preview : null);
                DialogResult = true;
            }
            catch(Exception ex){MessageBox.Show(this,ex.GetBaseException().Message,"无法应用修正");}
            finally{IsEnabled=true;}
        };
    }
}

public interface IStationTaskCheck
{
    Task<string> CheckAsync(long versionId);
}
