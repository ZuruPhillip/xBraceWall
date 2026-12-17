using BimWallData.VersionMappers;
using Station.Security;
using Station.Localization;
using CncStation.Models.Dtos;
using CncStation.Models.Entities;
using CncStation.Models.Enums;
using CncStation.Services.Application;
using CncStation.Services.DataCheck;
using CncStation.VersionMappers;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Data;

namespace WallInspection.Wpf.ViewModels
{
    public partial class DataCheckViewModel : ObservableObject, IDisposable
    {
        private readonly ILogger<DataCheckViewModel> _logger;
        private readonly IDataCheckService _dataCheckService;
        private readonly IWallAppService _wallAppService;
        private readonly ExportService _exportService;

        // ==================== 搜索区域 ====================

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(SearchCommand))]
        private string _searchWallId = string.Empty;

        // ==================== 墙体信息 ====================

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(StartCheckCommand))]
        private bool _hasWallInfo;

        // 墙体详情行显示字段（与 BimDataRenderPage 保持一致）
        [ObservableProperty]
        private string _detailWallId = "—";

        [ObservableProperty]
        private string _detailProject = "—";

        [ObservableProperty]
        private string _detailFloor = "—";

        [ObservableProperty]
        private string _detailStage = "—";

        [ObservableProperty]
        private string _detailVersion = "—";

        [ObservableProperty]
        private string _detailImportTime = "—";

        [ObservableProperty]
        private long _currentWallId;  // DB 主键

        [ObservableProperty]
        private string _currentOperator = string.Empty;

        // ==================== 预检状态 ====================

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(SearchCommand))]
        [NotifyCanExecuteChangedFor(nameof(StartCheckCommand))]
        [NotifyCanExecuteChangedFor(nameof(ExportPdfCommand))]
        [NotifyCanExecuteChangedFor(nameof(ExportExcelCommand))]
        private bool _isChecking;

        [ObservableProperty]
        private string _checkStatusText = LocalizationService.Instance["CheckStatus_Ready"];

        [ObservableProperty]
        private double _checkProgress;

        [ObservableProperty]
        private bool _hasCheckResult;

        // ==================== 预检结果 ====================

        [ObservableProperty]
        private DataCheckResultDto? _checkResult;

        [ObservableProperty]
        private double _bimTotalScore;

        [ObservableProperty]
        private double _momTotalScore;

        [ObservableProperty]
        private int _criticalCount;

        [ObservableProperty]
        private int _errorCount;

        [ObservableProperty]
        private int _warningCount;

        [ObservableProperty]
        private int _infoCount;

        [ObservableProperty]
        private string _groupInfoText = string.Empty;

        [ObservableProperty]
        private string _checkDurationText = string.Empty;

        [ObservableProperty]
        private bool _isPassed;

        // ==================== 特征分类统计 ====================

        [ObservableProperty]
        private ObservableCollection<FeatureCategoryResult> _bimFeatureResults = new();

        [ObservableProperty]
        private ObservableCollection<FeatureCategoryResult> _momFeatureResults = new();

        // ==================== 不通过特征（存在 Critical / Error） ====================

        /// <summary>不通过特征清单（按 BIM → MOM 顺序，含首条阻断错误摘要）</summary>
        [ObservableProperty]
        private ObservableCollection<FailedFeatureItem> _failedFeatures = new();

        [ObservableProperty]
        private bool _hasFailedFeatures;

        // ==================== 异常清单 ====================

        [ObservableProperty]
        private ObservableCollection<ValidationErrorEntity> _allErrors = new();

        [ObservableProperty]
        private ObservableCollection<ValidationErrorEntity> _filteredErrors = new();

        /// <summary>异常清单分组视图（按特征类别分组、严重等级降序）</summary>
        private ListCollectionView? _filteredErrorsView;

        public ListCollectionView? FilteredErrorsView
        {
            get => _filteredErrorsView;
            private set
            {
                if (ReferenceEquals(_filteredErrorsView, value)) return;
                _filteredErrorsView = value;
                OnPropertyChanged(nameof(FilteredErrorsView));
            }
        }

        [ObservableProperty]
        private ErrorSeverity? _selectedSeverityFilter;

        /// <summary>是否仅显示阻断项（Critical + Error），默认开启</summary>
        [ObservableProperty]
        private bool _blockingOnly = true;

        // ==================== 批量预检 ====================

        [ObservableProperty]
        private bool _isBatchMode = true;

        [ObservableProperty]
        private string _batchFilterProjectNumber = string.Empty;

        [ObservableProperty]
        private int? _batchFilterFloor;

        [ObservableProperty]
        private bool _batchFilterLatestOnly = true;

        [ObservableProperty]
        private ObservableCollection<string> _batchFilterVersionOptions = new();

        [ObservableProperty]
        private string _batchFilterSelectedVersion = string.Empty;

        [ObservableProperty]
        private DateTime? _batchFilterStartTime;

        [ObservableProperty]
        private DateTime? _batchFilterEndTime;

        [ObservableProperty]
        private ObservableCollection<PipelineStage> _batchFilterStages = new();

        [ObservableProperty]
        private int _batchTotalCount;

        [ObservableProperty]
        private int _batchCompletedCount;

        [ObservableProperty]
        private int _batchErrorCount;

        [ObservableProperty]
        private double _batchProgress;

        [ObservableProperty]
        private string _batchStatusText = string.Empty;

        [ObservableProperty]
        private BatchCheckSummaryDto? _batchSummary;

        [ObservableProperty]
        private ObservableCollection<DataCheckResultDto> _topProblemWalls = new();

        // ==================== 历史记录 ====================

        [ObservableProperty]
        private ObservableCollection<DataCheckRecordDto> _historyRecords = new();

        [ObservableProperty]
        private DataCheckRecordDto? _selectedHistory1;

        [ObservableProperty]
        private DataCheckRecordDto? _selectedHistory2;

        [ObservableProperty]
        private HistoryDiffResultDto? _diffResult;

        [ObservableProperty]
        private bool _hasDiffResult;

        // ==================== 构造函数 ====================

        public DataCheckViewModel(
            ILogger<DataCheckViewModel> logger,
            IDataCheckService dataCheckService,
            IWallAppService wallAppService,
            ExportService exportService, WorkstationSession session)
        {
            _logger = logger;
            _dataCheckService = dataCheckService;
            _wallAppService = wallAppService;
            _exportService = exportService;

            // 显示当前工位账号。
            CurrentOperator = session.Current?.Username ?? string.Empty;

            // 初始化批量预检版本选项（基于当前语言）
            InitBatchFilterVersionOptions();

            // 语言切换时刷新特征类别名称（中/英文）
            LocalizationService.Instance.CultureChanged += OnCultureChanged;
        }

        public void Dispose() => LocalizationService.Instance.CultureChanged -= OnCultureChanged;

        private void OnCultureChanged(object? sender, string cultureName)
        {
            // 重新赋值集合，触发 FeatureCategoryNameConverter 重新求值
            if (BimFeatureResults.Count > 0)
                BimFeatureResults = new ObservableCollection<FeatureCategoryResult>(BimFeatureResults);
            if (MomFeatureResults.Count > 0)
                MomFeatureResults = new ObservableCollection<FeatureCategoryResult>(MomFeatureResults);
            if (FailedFeatures.Count > 0)
                FailedFeatures = new ObservableCollection<FailedFeatureItem>(FailedFeatures);

            // 重建分组视图，使分组头特征名随语言切换刷新
            ApplySeverityFilter();
        }

        private void InitBatchFilterVersionOptions()
        {
            var latest = LocalizationService.Instance["BatchFilter_LatestVersion"];
            var all = LocalizationService.Instance["BatchFilter_AllVersion"];
            _batchFilterVersionOptions = new ObservableCollection<string> { latest, all };
            OnPropertyChanged(nameof(BatchFilterVersionOptions));

            if (string.IsNullOrEmpty(BatchFilterSelectedVersion))
                BatchFilterSelectedVersion = latest;
        }

        // ==================== 搜索 ====================

        private bool CanSearch => !string.IsNullOrWhiteSpace(SearchWallId) && !IsChecking;

        [RelayCommand(CanExecute = nameof(CanSearch))]
        private async Task SearchAsync()
        {
            try
            {
                CheckStatusText = LocalizationService.Instance["CheckStatus_Searching"];
                HasWallInfo = false;

                var detail = await _wallAppService.GetDetailByWallIdAsync(SearchWallId);

                if (detail == null)
                {
                    CheckStatusText = string.Format(LocalizationService.Instance["CheckStatus_NotFound"], SearchWallId);
                    MessageBox.Show(string.Format(LocalizationService.Instance["Msg_NotFound"], SearchWallId),
                        LocalizationService.Instance["Msg_Title_Info"], MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                CurrentWallId = detail.Id;

                // 解析 BimJson 中的 schema 版本号
                var resolvedVersion = BimDataVersionResolver.ResolveVersion(detail.BimJsonData);

                // 设置墙体详情行显示字段
                DetailWallId = detail.WallId;
                DetailProject = detail.ProjectName;
                DetailFloor = string.Format(LocalizationService.Instance["DetailFormat_Floor"], detail.Floor);
                DetailStage = detail.PipelineStageText;
                DetailVersion = $"v{resolvedVersion}";
                DetailImportTime = detail.ImportTime.ToString("yyyy-MM-dd HH:mm");

                HasWallInfo = true;
                CheckStatusText = LocalizationService.Instance["CheckStatus_Found"];

                _logger.LogInformation("搜索墙体成功: {WallId}", SearchWallId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "搜索墙体失败");
                CheckStatusText = string.Format(LocalizationService.Instance["CheckStatus_SearchFailed"], ex.Message);
                MessageBox.Show(string.Format(LocalizationService.Instance["Msg_SearchFailed"], ex.Message),
                    LocalizationService.Instance["Msg_Title_Error"], MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ==================== 单墙预检 ====================

        private bool CanStartCheck => HasWallInfo && !IsChecking;

        [RelayCommand(CanExecute = nameof(CanStartCheck))]
        private async Task StartCheckAsync()
        {
            try
            {
                IsChecking = true;
                HasCheckResult = false;
                CheckProgress = 0;
                CheckStatusText = LocalizationService.Instance["CheckStatus_Checking"];

                var result = await Task.Run(() =>
                    _dataCheckService.CheckSingleWallAsync(CurrentWallId, CurrentOperator)
                );

                ApplyCheckResult(result);
                CheckProgress = 100;
                var passedText = LocalizationService.Instance[result.IsPassed ? "CheckStatus_Passed" : "CheckStatus_Failed"];
                CheckStatusText = $"{passedText}";
                HasCheckResult = true;

                _logger.LogInformation("预检完成: GroupId={GroupId}, Passed={Passed}",
                    result.GroupId, result.IsPassed);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "预检执行失败");
                CheckStatusText = string.Format(LocalizationService.Instance["CheckStatus_CheckFailed"], ex.Message);
                MessageBox.Show(string.Format(LocalizationService.Instance["Msg_CheckFailed"], ex.Message),
                    LocalizationService.Instance["Msg_Title_Error"], MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                IsChecking = false;
            }
        }

        private void ApplyCheckResult(DataCheckResultDto result)
        {
            CheckResult = result;
            BimTotalScore = result.BimTotalScore;
            MomTotalScore = result.MomTotalScore;
            CriticalCount = result.CriticalCount;
            ErrorCount = result.ErrorCount;
            WarningCount = result.WarningCount;
            InfoCount = result.InfoCount;
            IsPassed = result.IsPassed;
            GroupInfoText = $"GroupId: {result.GroupId} | 耗时: {result.DurationMs}ms | 操作员: {result.Operator}";
            CheckDurationText = $"{result.DurationMs}ms";

            BimFeatureResults = new ObservableCollection<FeatureCategoryResult>(result.BimFeatureResults);
            MomFeatureResults = new ObservableCollection<FeatureCategoryResult>(result.MomFeatureResults);

            // 不通过特征：存在 Critical/Error 的类别，BIM 在前、MOM 在后
            var failed = new List<FailedFeatureItem>();
            failed.AddRange(result.FailedBimFeatures.Select(f => FailedFeatureItem.From("BIM", f)));
            failed.AddRange(result.FailedMomFeatures.Select(f => FailedFeatureItem.From("MOM", f)));
            FailedFeatures = new ObservableCollection<FailedFeatureItem>(failed);
            HasFailedFeatures = FailedFeatures.Count > 0;

            AllErrors = new ObservableCollection<ValidationErrorEntity>(result.AllErrors);

            // 每次新结果默认只看阻断项（清空上次的单一等级筛选，避免组合出空集）
            SelectedSeverityFilter = null;
            BlockingOnly = true;
            ApplySeverityFilter();
        }

        // ==================== 严重等级筛选 ====================

        partial void OnSelectedSeverityFilterChanged(ErrorSeverity? value)
        {
            ApplySeverityFilter();
        }

        partial void OnBlockingOnlyChanged(bool value)
        {
            ApplySeverityFilter();
        }

        /// <summary>
        /// 异常清单过滤：Blocking=仅阻断项（Critical+Error），All=全部，
        /// 其余为单一严重等级过滤
        /// </summary>
        [RelayCommand]
        private void SetSeverityFilter(string? severity)
        {
            if (severity == "Blocking")
            {
                BlockingOnly = true;
                SelectedSeverityFilter = null;
                return;
            }

            // 切到具体等级或全部时，取消“仅阻断项”限制，避免组合出空集
            BlockingOnly = false;
            SelectedSeverityFilter = severity switch
            {
                "Critical" => ErrorSeverity.Critical,
                "Error" => ErrorSeverity.Error,
                "Warning" => ErrorSeverity.Warning,
                "Info" => ErrorSeverity.Info,
                _ => null
            };
        }

        private void ApplySeverityFilter()
        {
            IEnumerable<ValidationErrorEntity> query = AllErrors;

            if (BlockingOnly)
            {
                query = query.Where(e =>
                    e.Severity == ErrorSeverity.Critical || e.Severity == ErrorSeverity.Error);
            }

            if (SelectedSeverityFilter != null)
                query = query.Where(e => e.Severity == SelectedSeverityFilter.Value);

            FilteredErrors = new ObservableCollection<ValidationErrorEntity>(query);

            // 按特征类别分组、组内按严重等级降序（阻断项优先）
            var view = new ListCollectionView(FilteredErrors);
            view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ValidationErrorEntity.FeatureCategory)));
            view.SortDescriptions.Add(new SortDescription(
                nameof(ValidationErrorEntity.Severity), ListSortDirection.Descending));
            view.SortDescriptions.Add(new SortDescription(
                nameof(ValidationErrorEntity.FeatureCategory), ListSortDirection.Ascending));

            FilteredErrorsView = view;
        }

        // ==================== 批量预检 ====================

        /// <summary>版本选择变更时同步 LatestOnly</summary>
        partial void OnBatchFilterSelectedVersionChanged(string value)
        {
            var latestText = LocalizationService.Instance["BatchFilter_LatestVersion"];
            BatchFilterLatestOnly = value == latestText;
        }

        [RelayCommand]
        private void ToggleBatchMode()
        {
            IsBatchMode = !IsBatchMode;
        }

        [RelayCommand]
        private async Task StartBatchCheckAsync()
        {
            try
            {
                IsChecking = true;

                var filter = new WallFilterDto
                {
                    //ProjectName = string.IsNullOrWhiteSpace(BatchFilterProjectName) ? null : BatchFilterProjectName,
                    Floor = BatchFilterFloor,
                    StartTime = BatchFilterStartTime,
                    EndTime = BatchFilterEndTime,
                    PipelineStages = BatchFilterStages.Count > 0 ? BatchFilterStages.ToList() : null
                };

                var progress = new Progress<(int Done, int Total, int Errors)>(p =>
                {
                    BatchCompletedCount = p.Done;
                    BatchTotalCount = p.Total;
                    BatchErrorCount = p.Errors;
                    BatchProgress = p.Total > 0 ? (double)p.Done / p.Total * 100 : 0;
                    BatchStatusText = $"已检 {p.Done}/{p.Total}，发现异常 {p.Errors} 个";
                });

                BatchStatusText = "正在批量预检...";
                var summary = await Task.Run(() =>
                    _dataCheckService.CheckBatchAsync(filter, CurrentOperator, progress)
                );

                BatchSummary = summary;
                TopProblemWalls = new ObservableCollection<DataCheckResultDto>(summary.TopProblemWalls);
                BatchStatusText = $"批量预检完成 — 总数:{summary.TotalCount} 通过:{summary.PassedCount} 失败:{summary.FailedCount}";

                _logger.LogInformation("批量预检完成: Total={Total}, Passed={Passed}, Failed={Failed}",
                    summary.TotalCount, summary.PassedCount, summary.FailedCount);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "批量预检失败");
                BatchStatusText = $"批量预检失败：{ex.Message}";
                MessageBox.Show($"批量预检失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                IsChecking = false;
            }
        }

        // ==================== 历史记录 ====================

        [RelayCommand]
        private async Task LoadHistoryAsync()
        {
            try
            {
                var records = await _dataCheckService.GetHistoryAsync(CurrentWallId);
                HistoryRecords = new ObservableCollection<DataCheckRecordDto>(records);
                _logger.LogInformation("加载历史记录: {Count} 条", records.Count);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "加载历史记录失败");
                MessageBox.Show($"加载历史记录失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        [RelayCommand]
        private async Task CompareDiffAsync()
        {
            try
            {
                if (SelectedHistory1 == null || SelectedHistory2 == null)
                {
                    MessageBox.Show("请选择两次预检记录进行对比", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                if (SelectedHistory1.GroupId == SelectedHistory2.GroupId)
                {
                    MessageBox.Show("请选择不同的记录进行对比", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                DiffResult = await _dataCheckService.CompareAsync(
                    SelectedHistory1.GroupId, SelectedHistory2.GroupId);
                HasDiffResult = true;

                _logger.LogInformation("差异对比完成: New={New}, Fixed={Fixed}, Persistent={Persistent}",
                    DiffResult.NewErrors.Count, DiffResult.FixedErrors.Count, DiffResult.PersistentErrors.Count);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "差异对比失败");
                MessageBox.Show($"差异对比失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ==================== 导出 ====================

        private bool CanExport => HasCheckResult && !IsChecking;

        [RelayCommand(CanExecute = nameof(CanExport))]
        private async Task ExportPdfAsync()
        {
            try
            {
                var dialog = new SaveFileDialog
                {
                    Filter = "PDF 文件|*.pdf",
                    FileName = $"数据预检报告_{SearchWallId}_{DateTime.Now:yyyyMMddHHmmss}.pdf"
                };

                if (dialog.ShowDialog() == true)
                {
                    await _exportService.ExportPdfAsync(CheckResult!, dialog.FileName);
                    MessageBox.Show($"PDF 报告已导出：{dialog.FileName}", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PDF 导出失败");
                MessageBox.Show($"PDF 导出失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        [RelayCommand(CanExecute = nameof(CanExport))]
        private async Task ExportExcelAsync()
        {
            try
            {
                var dialog = new SaveFileDialog
                {
                    Filter = "Excel 文件|*.xlsx",
                    FileName = $"数据预检报告_{SearchWallId}_{DateTime.Now:yyyyMMddHHmmss}.xlsx"
                };

                if (dialog.ShowDialog() == true)
                {
                    await _exportService.ExportExcelAsync(CheckResult!, dialog.FileName);
                    MessageBox.Show($"Excel 报告已导出：{dialog.FileName}", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Excel 导出失败");
                MessageBox.Show($"Excel 导出失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        [RelayCommand]
        private async Task ExportBatchExcelAsync()
        {
            try
            {
                if (BatchSummary == null) return;

                var dialog = new SaveFileDialog
                {
                    Filter = "Excel 文件|*.xlsx",
                    FileName = $"批量预检汇总_{DateTime.Now:yyyyMMddHHmmss}.xlsx"
                };

                if (dialog.ShowDialog() == true)
                {
                    await _exportService.ExportBatchExcelAsync(BatchSummary, dialog.FileName);
                    MessageBox.Show($"批量预检 Excel 已导出：{dialog.FileName}", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "批量预检 Excel 导出失败");
                MessageBox.Show($"导出失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
