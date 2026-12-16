using Station.Services.Application;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Station.Localization;
using Station.Services.OpcUa;
using Microsoft.Extensions.Logging;
using System.Windows;

namespace Station.Wpf.ViewModels;

/// <summary>
/// 系统设置页 ViewModel：语言设置 + OPC 连接配置。
/// 说明：OPC 节点管理已独立到【OPC节点配置】页（OpcNodeConfigPage），本页不再持有节点列表。
/// </summary>
public partial class SettingPageViewModel : ObservableObject, IDisposable
{
    private readonly IOpcUaService _opcUaService = null!;
    private readonly ILogger<SettingPageViewModel> _logger = null!;
    private readonly OpcSettingsAppService _settings = null!;
    private bool _disposed;

    [ObservableProperty]
    private bool _isChinese = true;

    [ObservableProperty]
    private bool _isEnglish = false;

    // ══════════════════════════════════════════
    //  OPC 连接配置
    // ══════════════════════════════════════════

    [ObservableProperty]
    private string _opcIpAddress = "127.0.0.1";

    [ObservableProperty]
    private int _opcPort = 4840;

    [ObservableProperty]
    private bool _opcAutoConnect;

    public string StationDescription { get; private set; } = "";

    public SettingPageViewModel()
    {
        var lang = LocalizationService.Instance.CurrentLanguage;
        _isChinese = lang == "zh-CN";
        _isEnglish = lang != "zh-CN";
    }

    public SettingPageViewModel(
        IOpcUaService opcUaService,
        OpcSettingsAppService settings, StationOptions station,
        ILogger<SettingPageViewModel> logger) : this()
    {
        _opcUaService = opcUaService;
        StationDescription = $"{station.EnvironmentInfo.Name}   ·   {station.EnvironmentInfo.Database}   ·   {station.LineCode}   ·   {station.Code}";
        _settings = settings;
        _logger = logger;
    }

    /// <summary>
    /// 加载连接配置（页面激活时调用）
    /// </summary>
    public void LoadConfig()
    {
        try
        {
            var config = _opcUaService.GetCurrentConfig();
            OpcIpAddress = config.IpAddress;
            OpcPort = config.Port;
            OpcAutoConnect = config.AutoConnect;

            _logger.LogInformation("OPC 连接配置已加载");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "加载 OPC 连接配置失败");
        }
    }

    /// <summary>
    /// 保存连接配置到 appsettings.json
    /// </summary>
    [RelayCommand]
    private async Task SaveOpcConfigAsync()
    {
        try
        {
            await _settings.SaveAsync(OpcIpAddress, OpcPort, OpcAutoConnect);

            MessageBox.Show("OPC 连接配置已保存", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存 OPC 配置失败");
            MessageBox.Show($"保存配置失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>
    /// 连接 OPC 服务器
    /// </summary>
    [RelayCommand]
    private async Task ConnectOpcAsync()
    {
        try
        {
            await _settings.ConnectAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "OPC 手动连接失败");
            MessageBox.Show($"连接失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>
    /// 断开 OPC 连接
    /// </summary>
    [RelayCommand]
    private async Task DisconnectOpcAsync()
    {
        try
        {
            await _settings.DisconnectAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "OPC 手动断开失败");
        }
    }

    // ══════════════════════════════════════════
    //  语言切换
    // ══════════════════════════════════════════

    [RelayCommand]
    private void SwitchToChinese()
    {
        if (IsChinese) return;
        IsChinese = true;
        IsEnglish = false;
        LocalizationService.Instance.SetCulture("zh-CN");
    }

    [RelayCommand]
    private void SwitchToEnglish()
    {
        if (IsEnglish) return;
        IsChinese = false;
        IsEnglish = true;
        LocalizationService.Instance.SetCulture("en-US");
    }

    // ══════════════════════════════════════════
    //  释放
    // ══════════════════════════════════════════

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        GC.SuppressFinalize(this);
    }
}
