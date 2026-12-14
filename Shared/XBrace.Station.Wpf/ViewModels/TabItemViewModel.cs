using XBrace.Station.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Windows.Controls;

namespace XBrace.Station.Wpf.ViewModels
{
    public partial class TabItemViewModel : ObservableObject
    {
        private readonly string _headerKey = string.Empty;

        [ObservableProperty]
        private string _header = string.Empty;

        [ObservableProperty]
        private string _pageKey = string.Empty;

        [ObservableProperty]
        private object? _content;

        [ObservableProperty]
        private bool _isSelected;

        public TabItemViewModel(string headerKey, string pageKey, object? content)
        {
            _headerKey = headerKey;
            _pageKey = pageKey;
            _content = content;
            RefreshHeader();

            LocalizationService.Instance.CultureChanged += OnCultureChanged;
        }

        private void OnCultureChanged(object? sender, string e)
        {
            RefreshHeader();
        }

        private void RefreshHeader()
        {
            Header = LocalizationService.Instance[_headerKey];
        }

        /// <summary>
        /// 清理事件订阅，防止内存泄漏
        /// </summary>
        public void Dispose()
        {
            LocalizationService.Instance.CultureChanged -= OnCultureChanged;
        }
    }
}
