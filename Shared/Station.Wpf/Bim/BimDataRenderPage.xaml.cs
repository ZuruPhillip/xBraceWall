using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using BimWallData;
using Microsoft.Web.WebView2.Core;
using ProductionManager.Services;
using Station.Localization;

namespace Station.Wpf.Bim;

public partial class BimDataRenderPage : Page, IDisposable
{
    private readonly BimWallReader _reader;
    private Task? _ready;
    private int _request;
    private bool _disposed;
    private BimWallRow? _shown;
    private readonly CancellationTokenSource _lifetime = new();
    public BimDataRenderPage(BimWallReader reader)
    {
        _reader = reader;
        InitializeComponent();
        LocalizationService.Instance.CultureChanged += CultureChanged;
    }

    private async void CultureChanged(object? sender, string culture)
    {
        if (_disposed) return;
        try
        {
            if (_ready?.IsCompletedSuccessfully == true) await Browser.ExecuteScriptAsync(culture.StartsWith("en") ? "setLanguage('en')" : "setLanguage('zh')");
            if (!_disposed && _shown != null) Describe(_shown);
        }
        catch (Exception ex) { if (!_disposed) Status.Text = ex.Message; }
    }

    private void Describe(BimWallRow row)
    {
        _shown = row;
        DetailWallId.Text = row.WallCode;
        DetailProject.Text = row.Project;
        DetailFloor.Text = row.Floor.ToString();
        var version = row.Schema?.Trim().TrimStart('v', 'V');
        DetailVersion.Text = string.IsNullOrEmpty(version) ? "—" : $"v{version}";
        DetailImportTime.Text = row.ImportedAt.ToString("yyyy-MM-dd HH:mm");
        Details.Visibility = Visibility.Visible;
        LoadButton.IsEnabled = true;
    }

    private async Task InitializeAsync()
    {
        await Browser.EnsureCoreWebView2Async();
        _lifetime.Token.ThrowIfCancellationRequested();
        var core = Browser.CoreWebView2;
        var file = new Uri(Path.Combine(AppContext.BaseDirectory, "Resources", "Bim", "BimWall3D.html"));
        core.NavigationStarting += (_, e) => e.Cancel = !String.Equals(e.Uri, file.AbsoluteUri, StringComparison.OrdinalIgnoreCase);
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.WebMessageReceived += Message;
        var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Complete(object? sender, CoreWebView2NavigationCompletedEventArgs e) => loaded.TrySetResult(e.IsSuccess);
        core.NavigationCompleted += Complete;
        try
        {
            core.Navigate(file.AbsoluteUri);
            if (!await loaded.Task.WaitAsync(_lifetime.Token)) throw new IOException(file.LocalPath);
            var lang = LocalizationService.Instance.CurrentLanguage.StartsWith("en") ? "en" : "zh";
            await core.ExecuteScriptAsync($"setLanguage('{lang}')");
        }
        finally { core.NavigationCompleted -= Complete; }
    }

    private void Message(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_disposed || Browser.Visibility != Visibility.Visible) return;
        var text = e.TryGetWebMessageAsString();
        if (text.StartsWith("edgeMeasure:"))
        {
            var json = text["edgeMeasure:".Length..];
            if (json.Length == 0) { Status.Text = ""; return; }
            using var doc = JsonDocument.Parse(json);
            var edge = doc.RootElement;
            Status.Text = $"{edge.GetProperty("length")} mm   {edge.GetProperty("start")} → {edge.GetProperty("end")}";
        }
        else if (text.StartsWith("status:")) Status.Text = text[7..];
    }

    private int Clear()
    {
        Browser.Visibility = Visibility.Hidden;
        _shown = null;
        Status.Text = "";
        Details.Visibility = ProjectChoice.Visibility = Visibility.Collapsed;
        ProjectChoice.ItemsSource = null;
        PlaceholderPanel.Visibility = Visibility.Visible;
        LoadButton.IsEnabled = false;
        return ++_request;
    }

    private void WallChanged(object sender, TextChangedEventArgs e)
    {
        if (IsInitialized) Clear();
    }
    private async void WallKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; await SearchAsync(); }
    }
    private void ChooseProject(object sender, SelectionChangedEventArgs e)
    {
        if (ProjectChoice.SelectedItem is BimWallRow row)
        {
            Describe(row);
            Status.Text = "";
        }
    }
    private async void Search(object sender, RoutedEventArgs e) => await SearchAsync();
    private async Task SearchAsync()
    {
        var id = Clear();
        try
        {
            if (string.IsNullOrWhiteSpace(Wall.Text)) { Status.Text = LocalizationService.Instance["Bim_EnterWall"]; return; }
            var rows = await _reader.ListAsync(false, "", Wall.Text.Trim(), preview: true, ct: _lifetime.Token);
            if (id != _request) return;
            if (rows.Count == 1) Describe(rows[0]);
            else if (rows.Count > 1)
            {
                ProjectChoice.ItemsSource = rows;
                ProjectChoice.Visibility = Visibility.Visible;
                ProjectChoice.IsDropDownOpen = true;
                Status.Text = LocalizationService.Instance["Bim_SelectProject"];
            }
            else Status.Text = LocalizationService.Instance["Bim_NoMatch"];
        }
        catch (Exception ex) { if (id == _request) Status.Text = ex.Message; }
    }

    private async void Load(object sender, RoutedEventArgs e)
    {
        if (_shown != null) await ShowAsync(_shown);
    }

    public async Task ShowAsync(BimWallRow row)
    {
        Wall.Text = row.WallCode;
        var id = Clear();
        Describe(row);
        LoadButton.IsEnabled = false;
        Status.Text = LocalizationService.Instance["Bim_Loading"];
        try
        {
            var raw = await _reader.ReadAsync(row.VersionId, _lifetime.Token);
            var scene = await Task.Run(() => BimScene.Build(raw), _lifetime.Token);
            if (id != _request) return;
            await (_ready ??= InitializeAsync());
            if (id != _request) return;
            var ok = await Browser.ExecuteScriptAsync($"loadWallData({JsonSerializer.Serialize(scene)})");
            if (id != _request) return;
            if (ok != "true") throw new InvalidDataException(LocalizationService.Instance["Bim_Failed"]);
            foreach (ToggleButton layer in Layers.Children.OfType<ToggleButton>()) layer.IsChecked = true;
            _shown = row;
            Describe(row);
            PlaceholderPanel.Visibility = Visibility.Collapsed;
            Browser.Visibility = Visibility.Visible;
            Status.Text = LocalizationService.Instance["Status_BimModelLoaded"];
        }
        catch (Exception ex)
        {
            if (id != _request) return;
            if (_ready?.IsFaulted == true) _ready = null;
            if (Browser.CoreWebView2 != null) await Browser.ExecuteScriptAsync("window.clearWall?.()");
            if (id == _request) Status.Text = ex.Message;
        }
        finally { if (id == _request) LoadButton.IsEnabled = true; }
    }

    private async void LayerClick(object sender, RoutedEventArgs e)
    {
        if (Browser.Visibility == Visibility.Visible && sender is ToggleButton box)
            await Browser.ExecuteScriptAsync($"toggleLayer('{box.Tag}', {(box.IsChecked == true ? "true" : "false")})");
    }
    private async void Reset(object sender, RoutedEventArgs e)
    {
        if (Browser.Visibility == Visibility.Visible) await Browser.ExecuteScriptAsync("resetCamera()");
    }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        LocalizationService.Instance.CultureChanged -= CultureChanged;
        ++_request;
        _lifetime.Cancel();
        Browser.Dispose();
        _lifetime.Dispose();
    }
}
