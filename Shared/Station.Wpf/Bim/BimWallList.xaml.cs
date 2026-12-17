using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ProductionManager.Services;
using Station.Localization;
using Station.Security;
using Station.Wpf.ViewModels;
using Station.Wpf.ProjectManagement;

namespace Station.Wpf.Bim;

public partial class BimWallList : UserControl
{
    private readonly BimWallReader _reader;
    private readonly MainPageViewModel _tabs;
    private readonly WorkstationSession _session;
    private int _request;
    private int _page, _pages;
    private string _project = "", _wall = "";
    private PageChecks? checks;
    private sealed record DisplayRow(BimWallRow Row) : ICheckableRow
    {
        public PageCheck Check { get; } = new();
        public string Project => Row.Project;
        public string WallCode => Row.WallCode;
        public int Floor => Row.Floor;
        public int Revision => Row.Revision;
        public string Schema => Row.Schema;
        public string AuditText => LocalizationService.Instance["Bim_" + Row.Audit];
    }

    public BimWallList(BimWallReader reader, MainPageViewModel tabs, WorkstationSession session, IProcessTaskService? tasks=null, TaskRevisionService? revisions=null, IStationTaskCheck? checker=null)
    {
        (_tasks,_revisions,_checker)=(tasks,revisions,checker);
        _reader = reader;
        _tabs = tabs;
        _session = session;
        InitializeComponent();
        Size.ItemsSource = new[] { 10, 20, 50, 100 };
        Size.SelectedItem = 20;
        SetPager(0, 0, 0);
    }
    private readonly IProcessTaskService? _tasks;
    private readonly TaskRevisionService? _revisions;
    private readonly IStationTaskCheck? _checker;
    private async Task Execute(Func<BimWallRow,Task> run)
    {
        if(Tasks.IsChecked!=true || Rows.SelectedItem is not DisplayRow row || row.Row.TaskId==null) return;
        IsEnabled=false;try{await run(row.Row);await ReloadAsync();}catch(Exception ex){Status.Text=ex.GetBaseException().Message;}finally{IsEnabled=true;}
    }
    private async void Claim(object sender,RoutedEventArgs e)=>await Execute(async r=>{
        if(!await _tasks!.ClaimAsync(r.TaskId!.Value)) throw new InvalidOperationException("任务已被领取。");
    });
    private async void Finish(object sender,RoutedEventArgs e)=>await Execute(async r=>{
        if(MessageBox.Show("确认现场工序已完成并交接下道工序？","完成任务",MessageBoxButton.YesNo)==MessageBoxResult.Yes)
            await _tasks!.CompleteAsync(r.TaskId!.Value);
    });
    private async void Edit(object sender,RoutedEventArgs e)=>await Execute(async r=>{
        var doc=await _revisions!.OpenAsync(r.TaskId!.Value);
        new TaskEditWindow(doc,_revisions){Owner=Window.GetWindow(this)}.ShowDialog();
    });
    private async void Verify(object sender,RoutedEventArgs e)=>await Execute(async r=>{
        var last=await _revisions!.LastDispatchAsync(r.TaskId!.Value);
        var text=Microsoft.VisualBasic.Interaction.InputBox($"仅在现场已停机并确认设备通信结束后填写。记录实际已执行位置、实物状态及允许的后续操作。下发记录 {last?.ToString()??"历史"}","登记现场核实");
        if(text.Length!=0) await _revisions.VerifyStoppedAsync(r.TaskId.Value,last,text);
    });
    private async void Check(object sender,RoutedEventArgs e)=>await Execute(async r=>{
        await _revisions!.OpenAsync(r.TaskId!.Value);MessageBox.Show(await _checker!.CheckAsync(r.VersionId),"预检结果");
    });
    public long[] CheckedVersionIds => Rows.Items.OfType<DisplayRow>().Where(r => r.Check.Value).Select(r => r.Row.VersionId).ToArray();
    public Task ReloadAsync() => RefreshAsync(Math.Max(1,_page));
    public void UseProjectMode() { All.Visibility=Tasks.Visibility=Visibility.Collapsed; checks ??= new PageChecks(Rows); }
    private async void OnLoaded(object sender, RoutedEventArgs e) => await RefreshAsync(Math.Max(1, _page));
    private async void Search(object sender, RoutedEventArgs e)
    {
        _project = Project.Text.Trim();
        _wall = Wall.Text.Trim();
        await RefreshAsync(1);
    }
    private async void ModeChanged(object sender, RoutedEventArgs e) { if (IsLoaded) await RefreshAsync(1); }
    private async void SizeChangedHandler(object sender, SelectionChangedEventArgs e) { if (IsLoaded) await RefreshAsync(1); }
    private async void Turn(object sender, RoutedEventArgs e) => await RefreshAsync(((Button)sender).Tag switch
    {
        "first" => 1, "prev" => _page - 1, "next" => _page + 1, _ => _pages
    });
    private void SetPager(int total, int page, int pages)
    {
        _page = page; _pages = pages;
        Total.Text = total.ToString();
        Position.Text = $"{page} / {pages}";
        First.IsEnabled = Prev.IsEnabled = page > 1;
        Next.IsEnabled = Last.IsEnabled = page < pages;
    }
    private async Task RefreshAsync(int page)
    {
        TaskActions.Visibility = Tasks.IsChecked==true ? Visibility.Visible : Visibility.Collapsed;
        EditButton.IsEnabled=_session.Allows(Permission.EditWall);
        ClaimButton.IsEnabled=VerifyButton.IsEnabled=_session.Allows(Permission.Control);
        FinishButton.Visibility=_checker==null && _session.Allows(Permission.Control)?Visibility.Visible:Visibility.Collapsed;
        CheckButton.Visibility=_checker==null ? Visibility.Collapsed : Visibility.Visible;
        var id = ++_request;
        Rows.SelectedItem = null;
        Rows.ItemsSource = null;
        checks?.Reset([]);
        SetPager(0, 0, 0);
        try
        {
            var result = await _reader.PageAsync(Tasks.IsChecked == true, _project, _wall, page, (int)Size.SelectedItem);
            if (id != _request) return;
            SetPager(result.Total, result.Page, result.Pages);
            var rows = result.Rows.Select(r => new DisplayRow(r)).ToArray();
            Rows.ItemsSource = rows;
            checks?.Reset(rows);
            Status.Text = result.Total == 0 ? LocalizationService.Instance["Bim_NoMatch"] : "";
        }
        catch (Exception ex) { if (id == _request) Status.Text = ex.Message; }
    }
    private void DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (checks != null && Rows.CurrentColumn == Rows.Columns[0]) return;
        if (ItemsControl.ContainerFromElement(Rows, e.OriginalSource as DependencyObject) is DataGridRow) Preview();
    }
    private void Preview()
    {
        if (Rows.SelectedItem is DisplayRow selected && _session.Allows(Permission.Preview))
            _tabs.AddOrActivateTab(nameof(BimDataRenderPage), p => _ = ((BimDataRenderPage)p).ShowAsync(selected.Row));
    }
}
public sealed class StationWorkPage : Page
{
    public StationWorkPage(BimWallList list) => Content = list;
}
