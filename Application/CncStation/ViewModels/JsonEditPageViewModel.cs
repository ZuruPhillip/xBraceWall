using Station.Security;
using Station.Localization;
using Station.Wpf.JsonEditor;
using CncStation.Models.Dtos;
using CncStation.Services.Application;
using CncStation.Services.Configs;
using CommunityToolkit.Mvvm.ComponentModel;
using ProductionManager.Services;
using System.Windows.Input;
using RelayCommand = CncStation.Commands.RelayCommand;

namespace CncStation.ViewModels;

/// <summary>
/// JSON 编辑器页面 ViewModel
/// 支持树视图展开、节点增删改查、JSON校验与异常定位、Key中文翻译
/// 保存时将 PipelineStage 设为 待校验(Imported=0)
/// </summary>
public partial class JsonEditPageViewModel : JsonEditorViewModel
{
    private readonly IWallAppService _wallAppService;

    // ==================== 属性 ====================

    /// <summary>当前墙体 ID</summary>
    [ObservableProperty]
    private string _wallId = string.Empty;

    /// <summary>当前墙体详情</summary>
    private WallDetailDto? _wallDetail;

    /// <summary>是否正在加载</summary>
    [ObservableProperty]
    private bool _isLoading;

    /// <summary>加载墙体数据命令</summary>
    public ICommand LoadCommand { get; }

    /// <summary>保存命令</summary>
    public ICommand SaveCommand { get; }

    private readonly WorkstationSession _session;
    private readonly IWallDataReader _reader;

    public JsonEditPageViewModel(IWallAppService wallAppService, JsonKeyTranslationConfig translationConfig,
        WorkstationSession session, IWallDataReader reader) : base(translationConfig.GetTranslation)
    {
        _wallAppService = wallAppService;
        _reader = reader;
        _session = session;

        LoadCommand = new RelayCommand(async _ => await LoadAsync());
        SaveCommand = new RelayCommand(async _ => await SaveAsync(), _ => !IsLoading);
    }

    // ==================== 公共方法 ====================

    /// <summary>
    /// 设置墙体 ID 并加载数据
    /// </summary>
    public async Task SetWallIdAsync(string wallId)
    {
        WallId = wallId;
        await LoadAsync();
    }

    /// <summary>
    /// 加载墙体 JSON 数据
    /// </summary>
    public async Task LoadAsync()
    {
        _wallDetail = null;
        LoadDocument(null);
        if (string.IsNullOrWhiteSpace(WallId))
        {
            ShowError("墙体 ID 不能为空");
            return;
        }

        IsLoading = true;
        ClearError();
        SetStatus(LocalizationService.Instance["JsonStatus_Loading"], "#1677FF");

        try
        {
            var detail = await _wallAppService.GetDetailByWallIdAsync(WallId);
            if (detail == null)
            {
                ShowError(string.Format(LocalizationService.Instance["JsonStatus_NotFound"], WallId));
                return;
            }

            if (detail.CentralWallId is long wallId)
            {
                var wall = await _reader.WallAsync(wallId);
                var version = await _reader.VersionAsync(wall.CurrentVersionId!.Value);
                LoadDocument(version.BimJson);
            }
            else LoadDocument(detail.BimJsonData);
            if (HasError) return;

            if (string.IsNullOrWhiteSpace(JsonText))
            {
                SetStatus(LocalizationService.Instance["JsonStatus_Empty"], "#FF9800");
            }
            else
            {
                SetStatus(string.Format(LocalizationService.Instance["JsonStatus_LoadSuccess"],
                    detail.ProjectName ?? "Unknown", detail.Floor), "#4CAF50");
            }

            _wallDetail = detail;
            HasChanges = false;
        }
        catch (Exception ex)
        {
            ShowError(string.Format(LocalizationService.Instance["JsonStatus_LoadFailed"], ex.Message));
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// 保存 JSON 数据到墙体表，PipelineStage 设为 待校验
    /// </summary>
    public async Task SaveAsync()
    {
        if (!TryGetDocument(out var saveJson)) return;

        // 3. 墙体数据未加载
        if (_wallDetail == null)
        {
            ShowError("墙体数据未加载，请先点击\"加载\"按钮。");
            return;
        }

        IsLoading = true;
        SetStatus("正在保存...", "#1677FF");

        try
        {
            var updatedBy = _session.Current?.Username ?? string.Empty;

            // 4. 更新 JSON 数据
            await _wallAppService.UpdateJsonDataAsync(
                wallId: _wallDetail.Id,
                bimJsonData: saveJson,
                momJsonData: null,
                updatedBy: updatedBy
            );

            // 6. 保存成功后刷新状态
            LoadDocument(saveJson);

            SetStatus($"保存成功 - {DateTime.Now:yyyy-MM-dd HH:mm:ss} by {updatedBy}", "#4CAF50");
        }
        catch (Exception ex)
        {
            ShowError($"保存失败: {ex.Message}");
        }
        finally
        {
            IsLoading = false;
        }
    }

}
