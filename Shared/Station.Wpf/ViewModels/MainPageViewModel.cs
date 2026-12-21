using Station.Security;
using Station.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Navigation;

namespace Station.Wpf.ViewModels
{
    public partial class MainPageViewModel : ObservableObject, IDisposable
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly ILogger<MainPageViewModel> _logger;

        private readonly WorkstationSession _session;
        private readonly PageRegistry _registry;
        private bool _disposed;

        public ObservableCollection<TabItemViewModel> Tabs { get; } = new();

        [ObservableProperty]
        private TabItemViewModel? _selectedTab;

        public MainPageViewModel(
            IServiceProvider serviceProvider,
            ILogger<MainPageViewModel> logger, WorkstationSession session, PageRegistry registry)
        {
            _serviceProvider = serviceProvider;
            _logger = logger;

            _session = session;
            _registry = registry;
            LocalizationService.Instance.CultureChanged += OnCultureChanged;
        }

        private void OnCultureChanged(object? sender, string culture) =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (_disposed) return;
                // Keep the selected BIM revision and unsaved manual wall while localization bindings refresh.
                foreach (var tab in Tabs.Where(t => t.PageKey != nameof(Bim.BimDataRenderPage)
                    && t.PageKey != nameof(ProjectManagement.ManualWallCreatePage)).ToArray())
                    CloseTab(tab);
            });

        private void ClearTabs()
        {
            foreach (var tab in Tabs) ReleaseTab(tab);
            Tabs.Clear();
            SelectedTab = null;
        }

        private static void ReleaseTab(TabItemViewModel tab)
        {
            if (tab.Content is Frame { Content: IDisposable page })
                page.Dispose();
            tab.Dispose();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            LocalizationService.Instance.CultureChanged -= OnCultureChanged;
            ClearTabs();
        }

        public void AddOrActivateTab(string pageKey, Action<Page>? onPageCreated = null)
        {
            var pageInfo = _registry.Pages.FirstOrDefault(item => item.Key == pageKey);
            if (pageInfo == null)
            {
                _logger.LogError("未找到页面: {PageKey}", pageKey);
                return;
            }

            if (_disposed || !_session.Allows(pageInfo.Permission))
            {
                _logger.LogWarning("页面访问被拒绝: {PageKey}, UserId={UserId}", pageKey, _session.Current?.Id);
                return;
            }

            // 检查是否已打开
            var existingTab = Tabs.FirstOrDefault(t => t.PageKey == pageKey);
            if (existingTab != null)
            {
                existingTab.IsSelected = true;
                SelectedTab = existingTab;

                // 对已有页面也触发回调（用于更新 WallId 等参数）
                if (existingTab.Content is Frame { Content: Page existingPage })
                    onPageCreated?.Invoke(existingPage);

                _logger.LogInformation("激活已有选项卡: {PageKey}", pageKey);
                return;
            }

            // 创建新选项卡
            var page = _serviceProvider.GetRequiredService(pageInfo.PageType) as Page;
            if (page == null)
            {
                _logger.LogError("无法创建页面: {PageKey}", pageKey);
                return;
            }

            onPageCreated?.Invoke(page);

            var frame = new Frame
            {
                Content = page,
                NavigationUIVisibility = NavigationUIVisibility.Hidden
            };
            var tab = new TabItemViewModel(pageInfo.TabKey, pageKey, frame)
            {
                IsSelected = true
            };

            Tabs.Add(tab);
            SelectedTab = tab;
            _logger.LogInformation("新建选项卡: {PageKey}", pageKey);
        }

        [RelayCommand]
        private void CloseTab(TabItemViewModel? tab)
        {
            if (tab == null) return;

            Tabs.Remove(tab);
            ReleaseTab(tab);
            _logger.LogInformation("关闭选项卡: {PageKey}", tab.PageKey);

            // 切换到最后一个选项卡
            if (Tabs.Count > 0)
            {
                var lastTab = Tabs[^1];
                lastTab.IsSelected = true;
                SelectedTab = lastTab;
            }
            else
            {
                SelectedTab = null;
            }
        }
    }
}
