using CncWallStation.Security;
using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using CncWallStation.Localization;
using CncWallStation.Models;
using CncWallStation.Models.Dtos;
using CncWallStation.Services.Application;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace CncWallStation.ViewModels
{
    /// <summary>
    /// 报表分析页面 ViewModel
    /// - 统计口径：Wall 表按 ProjectName 聚合，完成数 = 已质检 + 已完成
    /// - 服务端一次性聚合，前端内存分页（项目数按百级估算）
    /// - 图表数据由 WebView2 + ECharts 渲染，与表格共用同一批聚合结果
    /// </summary>
    public partial class ReportPageViewModel : ObservableObject
    {
        private const int DefaultPageSize = 10;

        private readonly IReportAppService _reportService;
        private readonly ReportExportService _exportService;
        private readonly ILogger<ReportPageViewModel> _logger;

        private List<ProjectReportRowViewModel> _allRows = new();
        private ReportOverviewDto? _lastOverview;
        private bool _isInitialized;
        private bool _chartsReady;
        private bool _suppressChartPush;

        private readonly WorkstationSession _session;
        private bool CanExport() => _session.Allows(Permission.ExportReports);
        public ReportPageViewModel(
            IReportAppService reportService,
            ReportExportService exportService,
            ILogger<ReportPageViewModel> logger, WorkstationSession session)
        {
            _session = session;
            _reportService = reportService;
            _exportService = exportService;
            _logger = logger;

            HtmlFilePath = Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                "Resources",
                "Htmls",
                "ReportCharts.html");
        }

        // ═══════════════ 图表桥接（由 code-behind 注入） ═══════════════

        /// <summary>图表 HTML 文件绝对路径</summary>
        public string HtmlFilePath { get; }

        /// <summary>执行 JS 的委托（code-behind 注入）</summary>
        public Func<string, Task>? ExecuteScriptAsync { get; set; }

        // ═══════════════ 明细数据 ═══════════════

        /// <summary>当前页项目明细</summary>
        public ObservableCollection<ProjectReportRowViewModel> Projects { get; } = new();

        // ═══════════════ KPI 汇总 ═══════════════

        [ObservableProperty] private int _projectCount;
        [ObservableProperty] private int _totalWallCount;
        [ObservableProperty] private int _completedWallCount;
        [ObservableProperty] private double _overallCompletionRate;

        /// <summary>整体完成率显示文本</summary>
        public string OverallCompletionRateText => OverallCompletionRate.ToString("0.0") + "%";

        partial void OnOverallCompletionRateChanged(double value)
            => OnPropertyChanged(nameof(OverallCompletionRateText));

        // ═══════════════ 筛选条件 ═══════════════

        [ObservableProperty] private string _projectKeyword = string.Empty;
        [ObservableProperty] private FloorFilterItem? _selectedFloorFilter;
        [ObservableProperty] private DateTime? _startProductionFrom;
        [ObservableProperty] private DateTime? _endProductionTo;

        /// <summary>楼层下拉选项（首项为「全部楼层」）</summary>
        public ObservableCollection<FloorFilterItem> FloorOptions { get; } = new();

        // ═══════════════ 图表项目选择 ═══════════════

        /// <summary>饼图可选项目列表（按墙体总数降序）</summary>
        public ObservableCollection<ChartProjectOption> ChartProjectOptions { get; } = new();

        /// <summary>饼图当前选中的项目</summary>
        [ObservableProperty] private ChartProjectOption? _selectedChartProject;

        partial void OnSelectedChartProjectChanged(ChartProjectOption? value)
        {
            if (_suppressChartPush || value == null)
            {
                return;
            }

            _ = PushChartDataAsync();
        }

        // ═══════════════ 分页 ═══════════════

        [ObservableProperty] private int _pageIndex;
        [ObservableProperty] private int _totalPages = 1;
        [ObservableProperty] private int _totalCount;
        [ObservableProperty] private bool _canPreviousPage;
        [ObservableProperty] private bool _canNextPage;

        /// <summary>页码（从 1 开始，仅用于显示）</summary>
        public int DisplayPageIndex => PageIndex + 1;

        /// <summary>分页指示文本</summary>
        public string PageIndicatorText => string.Format(
            LocalizationService.Instance["Report_PageFormat"], DisplayPageIndex, TotalPages);

        // ═══════════════ 状态 ═══════════════

        [ObservableProperty] private bool _isLoading;
        [ObservableProperty] private bool _isExporting;
        [ObservableProperty] private bool _chartAvailable = true;
        [ObservableProperty] private string _chartStatusMessage = string.Empty;

        /// <summary>内联提示消息（统计失败、导出结果）</summary>
        [ObservableProperty] private string _statusMessage = string.Empty;

        /// <summary>提示是否为错误级（错误红色，成功绿色）</summary>
        [ObservableProperty] private bool _isStatusError;

        /// <summary>是否显示内联提示</summary>
        public bool HasStatusMessage => !string.IsNullOrEmpty(StatusMessage);

        /// <summary>是否无数据（显示空态）</summary>
        public bool IsEmpty => TotalCount == 0 && !IsLoading;

        /// <summary>项目数文本（“共 N 个项目”）</summary>
        public string TotalProjectsText => string.Format(
            LocalizationService.Instance["Report_TotalProjectsFormat"], TotalCount);

        partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasStatusMessage));

        partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(IsEmpty));

        partial void OnTotalCountChanged(int value)
        {
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(TotalProjectsText));
        }

        // ═══════════════ 初始化 ═══════════════

        /// <summary>页面首次加载时调用（只执行一次统计）</summary>
        public async Task EnsureInitializedAsync()
        {
            if (_isInitialized)
            {
                return;
            }

            _isInitialized = true;
            await LoadFloorOptionsAsync();
            await LoadAsync(resetPage: true);
        }

        private async Task LoadFloorOptionsAsync()
        {
            try
            {
                var floors = await _reportService.GetFloorsAsync();

                FloorOptions.Clear();
                FloorOptions.Add(new FloorFilterItem { Name = LocalizationService.Instance["Report_AllFloors"], Value = null });
                foreach (var floor in floors)
                {
                    FloorOptions.Add(new FloorFilterItem
                    {
                        Name = string.Format(LocalizationService.Instance["DetailFormat_Floor"], floor),
                        Value = floor
                    });
                }

                SelectedFloorFilter = FloorOptions.FirstOrDefault();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "加载楼层选项失败");
            }
        }

        // ═══════════════ 数据加载 ═══════════════

        private async Task LoadAsync(bool resetPage)
        {
            if (IsLoading)
            {
                return;
            }

            IsLoading = true;
            try
            {
                var input = BuildQueryInput();
                var overview = await _reportService.GetOverviewAsync(input);

                _lastOverview = overview;
                _allRows = overview.Projects.Select(ProjectReportRowViewModel.FromDto).ToList();

                RebuildChartProjectOptions();

                ProjectCount = overview.ProjectCount;
                TotalWallCount = overview.TotalWallCount;
                CompletedWallCount = overview.CompletedWallCount;
                OverallCompletionRate = overview.OverallCompletionRate;

                if (resetPage)
                {
                    PageIndex = 0;
                }

                ApplyPage();

                StatusMessage = string.Empty;
                IsStatusError = false;

                await PushChartDataAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "报表统计失败: 关键词={Keyword}, 楼层={Floor}, 开始生产={From}, 结束生产={To}",
                    ProjectKeyword, SelectedFloorFilter?.Value, StartProductionFrom, EndProductionTo);

                IsStatusError = true;
                StatusMessage = LocalizationService.Instance["Report_LoadFailed"];
            }
            finally
            {
                IsLoading = false;
            }
        }

        private ReportQueryInput BuildQueryInput()
        {
            return new ReportQueryInput
            {
                ProjectKeyword = string.IsNullOrWhiteSpace(ProjectKeyword) ? null : ProjectKeyword.Trim(),
                Floor = SelectedFloorFilter?.Value,
                StartProductionFrom = StartProductionFrom,
                EndProductionTo = EndProductionTo
            };
        }

        /// <summary>按当前页码刷新表格内容（不重新查询）</summary>
        private void ApplyPage()
        {
            TotalCount = _allRows.Count;
            TotalPages = TotalCount > 0
                ? (int)Math.Ceiling((double)TotalCount / DefaultPageSize)
                : 1;

            if (PageIndex > TotalPages - 1)
            {
                PageIndex = TotalPages - 1;
            }
            if (PageIndex < 0)
            {
                PageIndex = 0;
            }

            CanPreviousPage = PageIndex > 0;
            CanNextPage = PageIndex < TotalPages - 1;

            Projects.Clear();
            foreach (var row in _allRows.Skip(PageIndex * DefaultPageSize).Take(DefaultPageSize))
            {
                Projects.Add(row);
            }

            OnPropertyChanged(nameof(DisplayPageIndex));
            OnPropertyChanged(nameof(PageIndicatorText));
            OnPropertyChanged(nameof(IsEmpty));
        }

        /// <summary>
        /// 重建饼图项目下拉项，尽量保留上一次的选择（按项目名匹配）
        /// </summary>
        private void RebuildChartProjectOptions()
        {
            if (_lastOverview == null)
            {
                return;
            }

            _suppressChartPush = true;
            try
            {
                var previousProjectName = SelectedChartProject?.ProjectName;

                ChartProjectOptions.Clear();
                foreach (var project in _lastOverview.Projects)
                {
                    ChartProjectOptions.Add(new ChartProjectOption
                    {
                        ProjectName = project.ProjectName,
                        DisplayName = DisplayProjectName(project.ProjectName)
                    });
                }

                SelectedChartProject =
                    ChartProjectOptions.FirstOrDefault(o => o.ProjectName == previousProjectName)
                    ?? ChartProjectOptions.FirstOrDefault();
            }
            finally
            {
                _suppressChartPush = false;
            }
        }

        /// <summary>项目名显示值（空名回退为「未命名项目」）</summary>
        private static string DisplayProjectName(string projectName) =>
            string.IsNullOrWhiteSpace(projectName)
                ? LocalizationService.Instance["Report_UnnamedProject"]
                : projectName;

        // ═══════════════ 命令 ═══════════════

        [RelayCommand]
        private Task SearchAsync() => LoadAsync(resetPage: true);

        [RelayCommand]
        private async Task ClearFiltersAsync()
        {
            ProjectKeyword = string.Empty;
            SelectedFloorFilter = FloorOptions.FirstOrDefault();
            StartProductionFrom = null;
            EndProductionTo = null;

            await LoadAsync(resetPage: true);
        }

        [RelayCommand]
        private Task RefreshAsync() => LoadAsync(resetPage: true);

        [RelayCommand]
        private void PreviousPage()
        {
            if (!CanPreviousPage)
            {
                return;
            }

            PageIndex--;
            ApplyPage();
        }

        [RelayCommand]
        private void NextPage()
        {
            if (!CanNextPage)
            {
                return;
            }

            PageIndex++;
            ApplyPage();
        }

        [RelayCommand(CanExecute = nameof(CanExport))]
        private async Task ExportExcelAsync()
        {
            if (_lastOverview == null || _lastOverview.ProjectCount == 0)
            {
                IsStatusError = false;
                StatusMessage = LocalizationService.Instance["Report_ExportNoData"];
                return;
            }

            var dialog = new SaveFileDialog
            {
                Title = LocalizationService.Instance["Report_ExportDialogTitle"],
                Filter = "Excel (*.xlsx)|*.xlsx",
                DefaultExt = ".xlsx",
                FileName = $"Report_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx"
            };

            if (dialog.ShowDialog() != true)
            {
                return;
            }

            IsExporting = true;
            try
            {
                await _exportService.ExportAsync(_lastOverview, dialog.FileName);
                IsStatusError = false;
                StatusMessage = string.Format(
                    LocalizationService.Instance["Report_ExportSuccess"], dialog.FileName);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "报表导出失败: {File}", dialog.FileName);
                IsStatusError = true;
                StatusMessage = string.Format(
                    LocalizationService.Instance["Report_ExportFailed"], ex.Message);
            }
            finally
            {
                IsExporting = false;
            }
        }

        // ═══════════════ 图表 ═══════════════

        /// <summary>WebView2 页面加载完成后调用</summary>
        public void NotifyChartsReady()
        {
            _chartsReady = true;
            _ = PushChartDataAsync();
        }

        /// <summary>WebView2 不可用时调用（不影响表格与导出）</summary>
        public void NotifyChartsUnavailable(string reason)
        {
            _chartsReady = false;
            ChartAvailable = false;
            ChartStatusMessage = string.Format(LocalizationService.Instance["Report_ChartUnavailable"], reason);
            _logger.LogWarning("报表图表不可用: {Reason}", reason);
        }

        /// <summary>语言切换后重绘图表标签</summary>
        public async Task RelocalizeChartsAsync()
        {
            await PushChartDataAsync();
        }

        /// <summary>把聚合结果推送给 ECharts（含全部项目，不只当前页）</summary>
        private async Task PushChartDataAsync()
        {
            if (!_chartsReady || ExecuteScriptAsync == null || _lastOverview == null)
            {
                return;
            }

            try
            {
                var isEnglish = LocalizationService.Instance.CurrentLanguage.StartsWith("en");

                // 饼图数据集：当前选中项目
                var selectedProjectName = SelectedChartProject?.ProjectName;
                var selectedProject = selectedProjectName == null
                    ? null
                    : _lastOverview.Projects.FirstOrDefault(p => p.ProjectName == selectedProjectName);

                object? selected = selectedProject == null
                    ? null
                    : new
                    {
                        name = DisplayProjectName(selectedProject.ProjectName),
                        total = selectedProject.TotalCount,
                        completed = selectedProject.CompletedCount,
                        rate = selectedProject.CompletionRate,
                        counts = ReportStatusCatalog.AllStatuses
                            .Select(selectedProject.GetStatusCount)
                            .ToArray()
                    };

                var payload = new
                {
                    lang = isEnglish ? "en" : "zh",
                    statuses = ReportStatusCatalog.AllStatuses
                        .Select(s => new { key = s, name = StatusName(s, isEnglish) })
                        .ToArray(),
                    projects = _lastOverview.Projects.Select(p => new
                    {
                        name = DisplayProjectName(p.ProjectName),
                        total = p.TotalCount,
                        completed = p.CompletedCount,
                        rate = p.CompletionRate,
                        counts = ReportStatusCatalog.AllStatuses.Select(p.GetStatusCount).ToArray()
                    }).ToArray(),
                    selected = selected
                };

                var json = JsonSerializer.Serialize(payload);
                await ExecuteScriptAsync($"renderReport({json})");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "推送报表图表数据失败");
            }
        }

        private static string StatusName(int status, bool isEnglish)
        {
            var processStatus = (ProcessStatus)status;
            return isEnglish ? processStatus.ToDisplayTextEn() : processStatus.ToDisplayText();
        }
    }

    /// <summary>
    /// 楼层筛选选项
    /// </summary>
    public class FloorFilterItem
    {
        /// <summary>显示文本</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>楼层值（null 表示全部楼层）</summary>
        public int? Value { get; set; }
    }

    /// <summary>
    /// 饼图项目选项
    /// </summary>
    public class ChartProjectOption
    {
        /// <summary>项目名称（分组键）</summary>
        public string ProjectName { get; set; } = string.Empty;

        /// <summary>下拉显示文本</summary>
        public string DisplayName { get; set; } = string.Empty;
    }
}
