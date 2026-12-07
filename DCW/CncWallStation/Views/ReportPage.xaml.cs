using CncWallStation.Localization;
using CncWallStation.ViewModels;
using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace CncWallStation.Views
{
    /// <summary>
    /// 报表分析页面
    /// - 通过 DI 注入 ViewModel
    /// - 管理 WebView2 生命周期并把聚合结果注入 ECharts
    /// - 图表不可用时降级，不影响表格与导出
    /// </summary>
    public partial class ReportPage : Page, IDisposable
    {
        private bool _disposed;

        private readonly ReportPageViewModel _viewModel;

        public ReportPage(ReportPageViewModel viewModel)
        {
            InitializeComponent();

            _viewModel = viewModel;
            DataContext = _viewModel;

            // 向 ViewModel 注入 JS 执行委托
            _viewModel.ExecuteScriptAsync = async script =>
            {
                if (ChartWebView?.CoreWebView2 != null)
                {
                    await ChartWebView.CoreWebView2.ExecuteScriptAsync(script);
                }
            };

            InitializeWebViewAsync();

            LocalizationService.Instance.CultureChanged += OnCultureChanged;
            Unloaded += ReportPage_Unloaded;
        }

        private void ReportPage_Unloaded(object sender, RoutedEventArgs e)
        {
            LocalizationService.Instance.CultureChanged -= OnCultureChanged;
        }

        private async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            await _viewModel.EnsureInitializedAsync();
        }

        /// <summary>语言切换后重绘图表标签</summary>
        private async void OnCultureChanged(object? sender, string cultureName)
        {
            try
            {
                await _viewModel.RelocalizeChartsAsync();
            }
            catch (Exception)
            {
                // 图表语言切换失败不应影响主流程
            }
        }

        /// <summary>异步初始化 WebView2 运行时</summary>
        private async void InitializeWebViewAsync()
        {
            try
            {
                await ChartWebView.EnsureCoreWebView2Async(null);
            }
            catch (Exception ex)
            {
                _viewModel.NotifyChartsUnavailable(ex.Message);
            }
        }

        private void ChartWebView_CoreWebView2InitializationCompleted(
            object sender,
            CoreWebView2InitializationCompletedEventArgs e)
        {
            if (!e.IsSuccess)
            {
                _viewModel.NotifyChartsUnavailable(Np("Report_ChartInitFailed"));
                return;
            }

            ChartWebView.CoreWebView2.Settings.IsWebMessageEnabled = true;
            ChartWebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;

            var htmlPath = _viewModel.HtmlFilePath;
            if (!File.Exists(htmlPath))
            {
                _viewModel.NotifyChartsUnavailable(string.Format(Np("Report_ChartFileMissing"), htmlPath));
                return;
            }

            ChartWebView.CoreWebView2.Navigate(new Uri(htmlPath).AbsoluteUri);
        }

        private void ChartWebView_NavigationCompleted(
            object sender,
            CoreWebView2NavigationCompletedEventArgs e)
        {
            if (e.IsSuccess)
            {
                _viewModel.NotifyChartsReady();
            }
            else
            {
                _viewModel.NotifyChartsUnavailable($"HTTP {e.HttpStatusCode}");
            }
        }

        /// <summary>取本地化文本（缺失时回退为 key，避免显示 #key#）</summary>
        private static string Np(string key)
        {
            var value = LocalizationService.Instance[key];
            return value.StartsWith('#') ? key : value;
        }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            LocalizationService.Instance.CultureChanged -= OnCultureChanged;
            ChartWebView.Dispose();
        }
    }
}
