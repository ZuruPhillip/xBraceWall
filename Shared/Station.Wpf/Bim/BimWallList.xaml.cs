using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ProductionManager.Services;
using ProductionManager;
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
        public string WallName => Row.WallName;
        public int Floor => Row.Floor;
        public int Revision => Row.Revision;
        public string Schema => Row.Schema;
        public string AuditText => Row.NeedsSliceGeneration ? LocalizationService.Instance["Manual_PendingSlices"]
            : LocalizationService.Instance["Bim_" + Row.Audit];
    }

    private readonly ManualWall.IWallCoordinatePreview? _preview;
    public BimWallList(BimWallReader reader, MainPageViewModel tabs, WorkstationSession session, IProcessTaskService? tasks=null, TaskRevisionService? revisions=null, IStationTaskCheck? checker=null, IWallModelActions? models=null, ManualWall.IWallCoordinatePreview? preview=null)
    {
        (_tasks,_revisions,_checker)=(tasks,revisions,checker);
        _reader = reader;
        _tabs = tabs;
        _session = session;
        _models = models;
        _preview = preview;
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
        new TaskEditWindow(doc,_revisions,_preview){Owner=Window.GetWindow(this)}.ShowDialog();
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
    public void UseProjectMode()
    {
        All.Visibility = Tasks.Visibility = Visibility.Collapsed;
        EnablePageChecks();
        if (ProjectToolbar.Children.Contains(ConvertButton)) return;
        Filters.Children.Remove(ConvertButton);
        ProjectToolbar.Children.Add(ConvertButton);
        ConvertButton.Style = (Style)FindResource("BaseButtonStyle");
        ConvertButton.Width = 130;
        ConvertButton.Margin = new Thickness(0,0,12,2);
        BindLabel(ConvertButton, "WallList_Run");
        if (_session.Allows(Permission.EditWall))
            AddProjectAction("Manual_EditPending", true, EditPending);
        ProjectToolbarBand.Visibility = Visibility.Visible;
        FiltersBand.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(250,250,250));
        FiltersBand.Padding = new Thickness(12,10,12,10);
        SearchButton.Style = (Style)FindResource("PrimaryButtonStyle");
        SearchButton.Width = 110;
        SearchButton.Height = 28;
        BindLabel(SearchButton, "Common_Search");
        ResetButton.Visibility = Visibility.Visible;
    }

    private void EditPending(object sender, RoutedEventArgs e)
    {
        var checkedRows = Rows.Items.OfType<DisplayRow>().Where(r => r.Check.Value).ToArray();
        var row = checkedRows.Length == 0 ? Rows.SelectedItem as DisplayRow : checkedRows.Length == 1 ? checkedRows[0] : null;
        if (row?.Row.Audit != WallVersionStatus.Pending)
        {
            Status.Text = LocalizationService.Instance["Manual_SelectPending"];
            return;
        }
        void ShowWall(long versionId, string message) => _tabs.AddOrActivateTab(nameof(ProjectWallsPage),
            page => ((ProjectWallsPage)page).ShowWall(versionId, message));
        _tabs.AddOrActivateTab(nameof(ManualWallCreatePage), page => _ = ((ManualWallCreatePage)page).OpenPendingAsync(row.Row.VersionId, ShowWall));
    }

    private long? focusVersion;
    internal void FocusVersion(long id)
    {
        focusVersion = id;
        if (IsLoaded) _ = ReloadAsync();
    }

    internal void AddProjectAction(string labelKey, bool beforePipeline, RoutedEventHandler click)
    {
        var button = new Button { Style = (Style)FindResource("BaseButtonStyle"),
            MinWidth = beforePipeline ? 130 : 110, Margin = new Thickness(0,0,4,2) };
        BindLabel(button, labelKey);
        button.Click += click;
        if (beforePipeline) ProjectToolbar.Children.Insert(ProjectToolbar.Children.IndexOf(ConvertButton), button);
        else ProjectToolbar.Children.Add(button);
    }

    private static void BindLabel(Button button, string key) =>
        button.SetBinding(ContentControl.ContentProperty, new System.Windows.Data.Binding($"[{key}]") { Source = LocalizationService.Instance });

    internal void EnablePageChecks() => checks ??= new PageChecks(Rows);

    private async void ResetSearch(object sender, RoutedEventArgs e)
    {
        Project.Clear();
        Wall.Clear();
        _project = _wall = "";
        await RefreshAsync(1);
    }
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
        ConvertButton.Visibility = _models != null && _session.Allows(Permission.EditWall) && _session.Allows(Permission.Preview) ? Visibility.Visible : Visibility.Collapsed;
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
            if (focusVersion is long version && rows.FirstOrDefault(r => r.Row.VersionId == version) is {} focus)
            {
                Rows.SelectedItem = focus;
                Rows.ScrollIntoView(focus);
                focusVersion = null;
            }
            Status.Text = result.Total == 0 ? LocalizationService.Instance["Bim_NoMatch"] : "";
        }
        catch (Exception ex) { if (id == _request) Status.Text = ex.Message; }
    }
    private readonly IWallModelActions? _models;
    private BimWallRow? _contextRow;

    private void OpenRowMenu(object sender, ContextMenuEventArgs e)
    {
        var container = e.CursorLeft == -1 && e.CursorTop == -1
            ? Rows.ItemContainerGenerator.ContainerFromItem(Rows.SelectedItem) as DataGridRow
            : ItemsControl.ContainerFromElement(Rows, e.OriginalSource as DependencyObject) as DataGridRow;
        _contextRow = (container?.Item as DisplayRow)?.Row;
        if (_models == null || _contextRow == null) { e.Handled = true; return; }
        Rows.SelectedItem = container!.Item;
        ConvertItem.IsEnabled = _session.Allows(Permission.EditWall) && _session.Allows(Permission.Preview);
        BimItem.IsEnabled = MomItem.IsEnabled = _session.Allows(Permission.Preview);
    }

    private async Task ConvertRowsAsync(BimWallRow[] rows)
    {
        if (_models == null) return;
        var loc = LocalizationService.Instance;
        if (rows.Length == 0) { Status.Text = loc["WallModel_Select"]; return; }
        IsEnabled = false;
        try
        {
            var errors = new List<string>();
            foreach (var row in rows)
            {
                Status.Text = $"{loc["WallModel_Convert"]} · {row.Project} / {row.WallCode}";
                try { await _models.ConvertAsync(row); }
                catch (Exception ex) { errors.Add($"{row.Project} / {row.WallCode} · {ex.GetBaseException().Message}"); }
            }
            Status.Text = string.Join(Environment.NewLine, new[] { string.Format(loc["WallModel_Result"], rows.Length - errors.Count, rows.Length) }.Concat(errors));
        }
        finally { IsEnabled = true; }
    }
    private async void ConvertSelection(object sender, RoutedEventArgs e)
    {
        var rows = Rows.Items.OfType<DisplayRow>().Where(r => r.Check.Value).Select(r => r.Row).ToArray();
        if (rows.Length == 0 && Rows.SelectedItem is DisplayRow selected) rows = [selected.Row];
        await ConvertRowsAsync(rows);
    }
    private async void ConvertRow(object sender, RoutedEventArgs e)
    {
        if (_contextRow is {} row) await ConvertRowsAsync([row]);
    }
    private void OpenBim(object sender, RoutedEventArgs e)
    {
        if (_contextRow is {} row) PreviewRow(row);
    }
    private async void OpenMom(object sender, RoutedEventArgs e)
    {
        if (_contextRow is not {} row || _models == null) return;
        IsEnabled = false;
        try { await _models.OpenMomAsync(row, _tabs); }
        catch (Exception ex) { Status.Text = ex.GetBaseException().Message; }
        finally { IsEnabled = true; }
    }
    private void CopyWallId(object sender, RoutedEventArgs e)
    {
        if (_contextRow is not {} row) return;
        try { Clipboard.SetText(row.WallCode); }
        catch (System.Runtime.InteropServices.ExternalException ex) { Status.Text = ex.Message; }
    }
    private void PreviewRow(BimWallRow row)
    {
        if (_session.Allows(Permission.Preview))
            _tabs.AddOrActivateTab(nameof(BimDataRenderPage), p => _ = ((BimDataRenderPage)p).ShowAsync(row));
    }

    private void DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (checks != null && Rows.CurrentColumn == Rows.Columns[0]) return;
        if (ItemsControl.ContainerFromElement(Rows, e.OriginalSource as DependencyObject) is DataGridRow) Preview();
    }
    private void Preview()
    {
        if (Rows.SelectedItem is DisplayRow selected) PreviewRow(selected.Row);
    }
}
public sealed class StationWorkPage : Page
{
    public StationWorkPage(BimWallList list, bool showChecks = false)
    {
        if (showChecks) list.EnablePageChecks();
        Content = list;
    }
}
