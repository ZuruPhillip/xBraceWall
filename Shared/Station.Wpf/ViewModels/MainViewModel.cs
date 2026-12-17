using Station.Localization;
using Station.Security;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Station.Models.Enums;
using Station.Services.OpcUa;
using Microsoft.Extensions.Logging;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace Station.Wpf.ViewModels
{
    public partial class MainViewModel : ObservableObject, IDisposable
    {
        private readonly MainPageViewModel _mainPageViewModel;
        private readonly ILogger<MainViewModel> _logger;
        private readonly IOpcUaService? _opcUaService;
        private readonly DispatcherTimer _timer;

        [ObservableProperty]
        private string _currentTime = string.Empty;

        [ObservableProperty]
        private string _opcStatusText = LocalizationService.Instance["OpcStatus_Disconnected"];

        [ObservableProperty]
        private string _opcStatusColor = "#9E9E9E";

        public MainViewModel(
            MainPageViewModel mainPageViewModel,
            ILogger<MainViewModel> logger,
            IOpcUaService? opcUaService, WorkstationSession session, PageRegistry registry)
        {
            _mainPageViewModel = mainPageViewModel;
            _logger = logger;
            _opcUaService = opcUaService;
            Pages = registry.VisibleTo(session).ToList();

            NavigateCommand = new RelayCommand<string>(NavigateToPage);

            // 定时器每秒更新当前时间
            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _timer.Tick += (_, _) => UpdateTime();
        }

        internal IReadOnlyList<WorkstationPage> Pages { get; }

        public bool HasOpcStatus => _opcUaService != null;

        public ICommand NavigateCommand { get; }

        public void Initialize()
        {
            // 启动时间更新
            UpdateTime();
            _timer.Start();

            // 订阅 OPC 连接状态变更
            if (_opcUaService != null)
            {
                _opcUaService.StatusChanged += OnOpcStatusChanged;
                LocalizationService.Instance.CultureChanged += OnCultureChanged;
                UpdateOpcStatus(_opcUaService.Status);
            }

            // 打开第一个有权访问的页面
            if (Pages.FirstOrDefault() is { } firstPage) NavigateToPage(firstPage.Key);

            _logger.LogInformation("MainViewModel 初始化完成");
        }

        private void OnOpcStatusChanged(object? sender, OpcConnectionStatus status)
        {
            Application.Current.Dispatcher.BeginInvoke(() => UpdateOpcStatus(status));
        }

        private void OnCultureChanged(object? sender, string culture) { if (_opcUaService != null) UpdateOpcStatus(_opcUaService.Status); }

        private void UpdateOpcStatus(OpcConnectionStatus status)
        {
            var (key, color) = status switch
            {
                OpcConnectionStatus.Connected => ("OpcStatus_Connected", "#4CAF50"),
                OpcConnectionStatus.Connecting => ("OpcStatus_Connecting", "#FF9800"),
                OpcConnectionStatus.Error => ("OpcStatus_Error", "#F44336"),
                _ => ("OpcStatus_Disconnected", "#9E9E9E")
            };
            OpcStatusText = LocalizationService.Instance[key];
            OpcStatusColor = color;
        }

        private void UpdateTime()
        {
            CurrentTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        }

        public void Dispose()
        {
            _timer.Stop();
            if (_opcUaService != null) _opcUaService.StatusChanged -= OnOpcStatusChanged;
            LocalizationService.Instance.CultureChanged -= OnCultureChanged;
        }

        private void NavigateToPage(string? pageName)
        {
            if (string.IsNullOrWhiteSpace(pageName)) return;
            _mainPageViewModel.AddOrActivateTab(pageName);
        }
    }
}
