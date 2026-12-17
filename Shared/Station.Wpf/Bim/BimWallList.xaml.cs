using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ProductionManager.Services;
using Station.Localization;
using Station.Security;
using Station.Wpf.ViewModels;

namespace Station.Wpf.Bim;

public partial class BimWallList : UserControl
{
    private readonly BimWallReader _reader;
    private readonly MainPageViewModel _tabs;
    private readonly WorkstationSession _session;
    private int _request;
    private int _page, _pages;
    private string _project = "", _wall = "";
    private sealed record DisplayRow(BimWallRow Row)
    {
        public string Project => Row.Project;
        public string WallCode => Row.WallCode;
        public int Floor => Row.Floor;
        public int Revision => Row.Revision;
        public string Schema => Row.Schema;
        public string AuditText => LocalizationService.Instance["Bim_" + Row.Audit];
    }

    public BimWallList(BimWallReader reader, MainPageViewModel tabs, WorkstationSession session)
    {
        _reader = reader;
        _tabs = tabs;
        _session = session;
        InitializeComponent();
        Size.ItemsSource = new[] { 10, 20, 50, 100 };
        Size.SelectedItem = 20;
        SetPager(0, 0, 0);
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
        var id = ++_request;
        Rows.SelectedItem = null;
        Rows.ItemsSource = null;
        SetPager(0, 0, 0);
        try
        {
            var result = await _reader.PageAsync(Tasks.IsChecked == true, _project, _wall, page, (int)Size.SelectedItem);
            if (id != _request) return;
            SetPager(result.Total, result.Page, result.Pages);
            Rows.ItemsSource = result.Rows.Select(r => new DisplayRow(r)).ToArray();
            Status.Text = result.Total == 0 ? LocalizationService.Instance["Bim_NoMatch"] : "";
        }
        catch (Exception ex) { if (id == _request) Status.Text = ex.Message; }
    }
    private void DoubleClick(object sender, MouseButtonEventArgs e)
    {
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
