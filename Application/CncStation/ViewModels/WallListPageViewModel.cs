using ProductionManager.Services;
using Station.Wpf.ViewModels;
using Station.Security;
using Station.Localization;
using CncStation.Models;
using CncStation.Models.Dtos;
using CncStation.Models.Entities;
using CncStation.Models.Enums;
using CncStation.Services;
using CncStation.Services.Application;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JetBrains.Annotations;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;

namespace CncStation.ViewModels
{
    public partial class WallListPageViewModel : ObservableObject
    {
        private readonly ILogger<WallListPageViewModel> _logger;
        private readonly IWallAppService _wallAppService;
        private readonly IMjsonImportService _imports;
        private readonly CncProductionJobs _jobs;
        private HashSet<long> _pendingVersions = new();
        private readonly IPipelineService _pipelineService;

        // ==================== 全量数据缓存（当前筛选结果） ====================
        private List<WallListItem> _filteredItems = new();

        // ==================== 分页属性 ====================
        [ObservableProperty]
        private int _currentPage = 1;

        [ObservableProperty]
        private int _pageSize = 20;

        [ObservableProperty]
        private int _totalItems;

        [ObservableProperty]
        private int _totalPages;

        [ObservableProperty]
        private ObservableCollection<WallListItem> _displayItems = new();

        // ==================== 选中项 ====================
        [ObservableProperty]
        private ObservableCollection<WallListItem> _selectedItems = new();

        [ObservableProperty]
        private bool? _isAllSelected = false;

        // ==================== 分页按钮状态 ====================
        [ObservableProperty]
        private bool _hasPreviousPage;

        [ObservableProperty]
        private bool _hasNextPage;

        // ==================== 筛选属性 ====================
        [ObservableProperty]
        private string _searchProjectName = string.Empty;

        [ObservableProperty]
        private string _searchWallId = string.Empty;

        [ObservableProperty]
        private string _searchWallName = string.Empty;

        [ObservableProperty]
        private int? _filterFloor;

        [ObservableProperty]
        private ObservableCollection<int> _availableFloors = new();

        [ObservableProperty]
        private ProcessStatus? _filterStatus;

        [ObservableProperty]
        private ProcessPriority? _filterPriority;

        [ObservableProperty]
        private PipelineStage? _filterPipelineStage;

		[ObservableProperty]
		private AuditStatus? _filterAuditStatus;

		[ObservableProperty]
		private DateTime? _filterDateFrom;

		[ObservableProperty]
		private DateTime? _filterDateTo;

        // ==================== 状态属性 ====================
        [ObservableProperty]
        private bool _isLoading;

        [ObservableProperty]
        private bool _isEmpty;

        [ObservableProperty]
        private bool _hasError;

        [ObservableProperty]
        private string _errorMessage = string.Empty;

        [ObservableProperty]
        private string? _importProgressMessage;

        [ObservableProperty]
        private int _importProgressValue;

        [ObservableProperty]
        private int _importProgressMax = 1;

        // ==================== 排序 ====================
		[ObservableProperty]
		private string _sortField = nameof(WallListItem.EndProductionTime);

		[ObservableProperty]
		private bool _sortAscending;

        // ==================== 可用选项列表（用于下拉筛选） ====================
		public List<ProcessStatus> AllStatuses { get; } = new()
		{ ProcessStatus.待校验, ProcessStatus.待加工, ProcessStatus.加工中, ProcessStatus.已完成, ProcessStatus.异常, ProcessStatus.已质检 };

        public List<ProcessPriority> AllPriorities { get; } = new()
        { ProcessPriority.高, ProcessPriority.中, ProcessPriority.低 };

        public List<PipelineStage> AllPipelineStages { get; } = new()
        {
            PipelineStage.Imported, PipelineStage.BimInvalid,
            PipelineStage.ConversionFailed, PipelineStage.MomInvalid,
            PipelineStage.Ready
        };

        public List<AuditStatus> AllAuditStatuses { get; } = new()
        { AuditStatus.未审核, AuditStatus.已审核 };

        public List<int> PageSizeOptions { get; } = new() { 10, 20, 50, 100 };

        // ==================== 构造函数 ====================
        private readonly WorkstationSession _session;
        public bool CanEditWalls => _session.Allows(Permission.EditWall);
        public bool CanPreviewWalls => _session.Allows(Permission.Preview);
        private readonly WorkstationAuthorization _authorization;
        private bool CanEditWall() => CanEditWalls;
        private bool CanEditWallItem(WallListItem? item) => CanEditWalls && item != null;
        private bool CanPreviewWallItem(WallListItem? item) => CanPreviewWalls && item != null;
        private bool CanModifyPriority(ProcessPriority _) => CanEditWalls;
        private bool CanModifyStatus(ProcessStatus _) => CanEditWalls;
        private bool CanAuditWall() => _session.Allows(Permission.AuditWall);
        private bool CanExport() => _session.Allows(Permission.ExportReports);
        private readonly BimWallReader _bim;

        public WallListPageViewModel(
            ILogger<WallListPageViewModel> logger, BimWallReader bim,
            IWallAppService wallAppService,
            IMjsonImportService imports, CncProductionJobs jobs,
            IPipelineService pipelineService,
            MainPageViewModel mainPageViewModel, WorkstationSession session,
            WorkstationAuthorization authorization)
        {
            _bim = bim;
            _session = session;
            _authorization = authorization;
            _logger = logger;
            _wallAppService = wallAppService;
            _imports = imports;
            _jobs = jobs;
            _pipelineService = pipelineService;
            _mainPageViewModel = mainPageViewModel;

            LocalizationService.Instance.CultureChanged += OnCultureChanged;

            _ = LoadDataFromDbAsync();
        }

        private void OnCultureChanged(object? sender, string e)
        {
            // 强制刷新显示以触发所有 Status/AuditStatus 转换器重新评估
            if (_filteredItems.Count > 0)
                RefreshDisplay();
        }

        private readonly MainPageViewModel _mainPageViewModel;

        // ==================== 从数据库加载数据 ====================
        private async Task LoadDataFromDbAsync()
        {
            try
            {
                IsLoading = true;
                await ApplyFiltersAsync();
                await UpdateAvailableFloorsAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "从数据库加载数据失败");
                HasError = true;
                ErrorMessage = $"数据库加载失败: {ex.Message}";
            }
            finally
            {
                IsLoading = false;
            }
        }

        // ==================== 命令：批量导入 ====================
        [RelayCommand(CanExecute = nameof(CanEditWall))]
        private async Task ImportAsync()
        {
            var dialog = new OpenFolderDialog
            {
                Title = "选择房屋根文件夹（包含数字楼层子文件夹）",
                Multiselect = false
            };

            var result = dialog.ShowDialog();
            if (result != true || string.IsNullOrWhiteSpace(dialog.FolderName))
                return;

            IsLoading = true;
            ImportProgressValue = 0;
            ImportProgressMax = 0;
            ImportProgressMessage = "正在扫描文件夹结构...";

            try
            {
                await ShowImportResultAsync(await _imports.ImportFolderAsync(dialog.FolderName));
            }
            catch (Exception ex)
            {
                ImportProgressMessage = $"导入异常: {ex.Message}";
                _logger.LogError(ex, "批量导入异常");
            }
            finally
            {
                IsLoading = false;
            }
        }

        // ==================== 命令：单墙导入 ====================
        [RelayCommand(CanExecute = nameof(CanEditWall))]
        private async Task ImportSingleWallAsync()
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择单面墙的 .mjson 文件",
                Filter = "MJSON 文件|*.mjson|JSON 文件|*.json|所有文件|*.*",
                Multiselect = false
            };

            if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.FileName))
                return;

            IsLoading = true;

            try
            {
                await ShowImportResultAsync(await _imports.ImportFileAsync(dialog.FileName));
            }
            catch (Exception ex)
            {
                MessageBox.Show($"导入失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                _logger.LogError(ex, "单墙导入异常");
            }
            finally
            {
                IsLoading = false;
            }
        }

        // ==================== 命令：执行管线（完整流程：校验Bim→转换→校验Mom） ====================
        [RelayCommand(CanExecute = nameof(CanEditWall))]
        private async Task ExecutePipelineAsync()
        {
            if (!SelectedItems.Any())
            {
                MessageBox.Show("请先选择要执行管线的墙体", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            IsLoading = true;
            ImportProgressMessage = "正在执行管线...";
            ImportProgressMax = SelectedItems.Count;
            ImportProgressValue = 0;

            int successCount = 0;
            int failCount = 0;
            var failedIds = new List<string>();

            try
            {
                foreach (var item in SelectedItems)
                {
                    ImportProgressValue++;
                    ImportProgressMessage = $"管线处理: {item.WallId} ({ImportProgressValue}/{ImportProgressMax})";

                    try
                    {
                        var result = await _pipelineService.ExecutePipelineAsync(item.Id);

                        if (result.FinalStage == PipelineStage.Ready)
                        {
                            successCount++;
                            item.PipelineStage = PipelineStage.Ready;
                            item.Status = ProcessStatus.待加工;
                        }
                        else
                        {
                            failCount++;
                            failedIds.Add(item.WallId);
                            item.PipelineStage = result.FinalStage;

                            if (result.Errors.Count > 0)
                            {
                                item.ValidationErrorSummary = string.Join("; ",
                                    result.Errors.Select(e => e.ErrorMessage));
                            }
                        }

                        if (result.MomJsonData != null)
                            item.MomJsonData = result.MomJsonData;
                    }
                    catch (Exception ex)
                    {
                        failCount++;
                        failedIds.Add(item.WallId);
                        _logger.LogError(ex, "管线执行异常: {WallId}", item.WallId);
                    }
                }

                ImportProgressMessage = $"管线执行完成：成功 {successCount}，失败 {failCount}";

                if (failCount > 0)
                {
                    var failList = string.Join("\n", failedIds.Select(id => $"  • {id}"));
                    MessageBox.Show(
                        $"管线执行完成\n成功: {successCount}\n失败: {failCount}\n\n失败墙体:\n{failList}",
                        "管线结果", MessageBoxButton.OK, MessageBoxImage.Warning);
                }

                await Task.Delay(2000);
                RefreshDisplay();
            }
            catch (Exception ex)
            {
                ImportProgressMessage = $"管线异常: {ex.Message}";
                _logger.LogError(ex, "批量管线异常");
            }
            finally
            {
                IsLoading = false;
            }
        }

        // ==================== 命令：批量 Bim→Mom 转换 ====================
        [RelayCommand(CanExecute = nameof(CanEditWall))]
        private async Task BatchConvertBimToMomAsync()
        {
            if (!SelectedItems.Any())
            {
                MessageBox.Show("请先选择要转换的墙体", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var confirmResult = MessageBox.Show(
                $"将对选中的 {SelectedItems.Count} 面墙体执行 Bim→Mom 转换管线。\n\n是否继续？",
                "确认批量转换", MessageBoxButton.YesNo, MessageBoxImage.Question);

            if (confirmResult != MessageBoxResult.Yes)
                return;

            IsLoading = true;
            ImportProgressMessage = "正在批量转换 Bim→Mom...";
            ImportProgressMax = SelectedItems.Count;
            ImportProgressValue = 0;

            int successCount = 0;
            int failCount = 0;

            try
            {
                foreach (var item in SelectedItems)
                {
                    ImportProgressValue++;
                    ImportProgressMessage = $"转换: {item.WallId} ({ImportProgressValue}/{ImportProgressMax})";

                    try
                    {
                        var result = await _pipelineService.ExecutePipelineAsync(item.Id);
                        if (result.FinalStage == PipelineStage.Ready)
                        {
                            successCount++;
                            item.PipelineStage = PipelineStage.Ready;
                            item.Status = ProcessStatus.待加工;
                        }
                        else
                        {
                            failCount++;
                            item.PipelineStage = result.FinalStage;
                            if (result.Errors.Count > 0)
                                item.ValidationErrorSummary = string.Join("; ", result.Errors.Select(e => e.ErrorMessage));
                        }
                        if (result.MomJsonData != null)
                            item.MomJsonData = result.MomJsonData;
                    }
                    catch (Exception ex)
                    {
                        failCount++;
                        _logger.LogError(ex, "转换异常: {WallId}", item.WallId);
                    }
                }

                ImportProgressMessage = $"批量转换完成：成功 {successCount}，失败 {failCount}";
                MessageBox.Show($"批量转换完成\n成功: {successCount}\n失败: {failCount}",
                    "转换结果", MessageBoxButton.OK,
                    failCount > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);

                await Task.Delay(2000);
                RefreshDisplay();
            }
            catch (Exception ex)
            {
                ImportProgressMessage = $"转换异常: {ex.Message}";
                _logger.LogError(ex, "批量转换异常");
            }
            finally
            {
                IsLoading = false;
            }
        }

        // ==================== 命令：审核 ====================
        [RelayCommand(CanExecute = nameof(CanAuditWall))]
        private Task AuditSelectedAsync() => ChangeReleaseAsync(true);

        [RelayCommand(CanExecute = nameof(CanAuditWall))]
        private Task UnauditSelectedAsync() => ChangeReleaseAsync(false);

        private async Task ChangeReleaseAsync(bool publish)
        {
            var ids = SelectedItems.Select(i => i.Id).ToList();
            var loc = LocalizationService.Instance;
            var title = loc[publish ? "Button_Audit" : "Button_Unaudit"];
            if (ids.Count == 0)
            {
                MessageBox.Show(loc["Production_SelectWalls"], title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var prompt = string.Format(loc[publish ? "Production_ConfirmRelease" : "Production_ConfirmWithdraw"], ids.Count);
            if (MessageBox.Show(prompt, title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            try
            {
                var status = publish ? AuditStatus.已审核 : AuditStatus.未审核;
                await _wallAppService.SetAuditStatusBatchAsync(ids, (int)status, _session.Current?.Username ?? string.Empty);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "变更墙体发布状态失败");
                MessageBox.Show(ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            await ApplyFiltersAsync();
        }

        // ==================== 命令：提高优先级（Priority+1） ====================
        [RelayCommand(CanExecute = nameof(CanEditWall))]
        private async Task IncreasePriorityAsync()
        {
            if (!SelectedItems.Any())
            {
                MessageBox.Show("请先选择要调整优先级的墙体", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var updatedBy = _session.Current?.Username ?? string.Empty;
            foreach (var item in SelectedItems)
            {
                var newPriority = item.Priority + 1;
                await _wallAppService.UpdatePrioritiesAsync(new List<long> { item.Id }, newPriority, updatedBy);
                item.Priority = newPriority;
                item.UpdatedBy = updatedBy;
                item.UpdatedAt = DateTime.Now;
            }

            RefreshDisplay();
            _logger.LogInformation("提高优先级: {Count}条", SelectedItems.Count);
        }

        // ==================== 命令：降低优先级（Priority-1） ====================
        [RelayCommand(CanExecute = nameof(CanEditWall))]
        private async Task DecreasePriorityAsync()
        {
            if (!SelectedItems.Any())
            {
                MessageBox.Show("请先选择要调整优先级的墙体", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var updatedBy = _session.Current?.Username ?? string.Empty;
            foreach (var item in SelectedItems)
            {
                var newPriority = Math.Max(0, item.Priority - 1);
                await _wallAppService.UpdatePrioritiesAsync(new List<long> { item.Id }, newPriority, updatedBy);
                item.Priority = newPriority;
                item.UpdatedBy = updatedBy;
                item.UpdatedAt = DateTime.Now;
            }

            RefreshDisplay();
            _logger.LogInformation("降低优先级: {Count}条", SelectedItems.Count);
        }

        // ==================== 命令：批量设置优先级 ====================
        [RelayCommand(CanExecute = nameof(CanModifyPriority))]
        private async Task ModifyPriorityAsync(ProcessPriority priority)
        {
            if (!SelectedItems.Any())
            {
                MessageBox.Show("请先选择要修改的墙体", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var updatedBy = _session.Current?.Username ?? string.Empty;
            var wallIds = SelectedItems.Select(i => i.Id).ToList();

            await _wallAppService.UpdatePrioritiesAsync(wallIds, (int)priority, updatedBy);

            foreach (var item in SelectedItems)
            {
                item.Priority = (int)priority;
                item.UpdatedBy = updatedBy;
                item.UpdatedAt = DateTime.Now;
            }

            RefreshDisplay();
            _logger.LogInformation("批量修改优先级: {Count}条 → {Priority}", SelectedItems.Count, priority);
        }

        // ==================== 命令：修改生产状态 ====================
        [RelayCommand(CanExecute = nameof(CanModifyStatus))]
        private async Task ModifyStatusAsync(ProcessStatus status)
        {
            if (!SelectedItems.Any())
            {
                MessageBox.Show("请先选择要修改的墙体", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var updatedBy = _session.Current?.Username ?? string.Empty;
            var wallIds = SelectedItems.Select(i => i.Id).ToList();

            await _wallAppService.UpdateStatusesAsync(wallIds, (int)status, updatedBy);

            foreach (var item in SelectedItems)
            {
                item.Status = status;
                item.UpdatedBy = updatedBy;
                item.UpdatedAt = DateTime.Now;
            }

            RefreshDisplay();
            _logger.LogInformation("批量修改状态: {Count}条 → {Status}", SelectedItems.Count, status);
        }

        // ==================== 命令：修改墙体名称 ====================
        [RelayCommand(CanExecute = nameof(CanEditWallItem))]
        private async Task RenameWallAsync(WallListItem? item)
        {
            if (item == null) return;

            var newName = InteractionHelper.ShowInputDialog(
                LocalizationService.Instance["Dlg_RenameWallTitle"],
                string.Format(LocalizationService.Instance["Dlg_RenameWallPrompt"], item.WallId),
                item.WallName);

            if (newName == null) // 用户取消
                return;

            var updatedBy = _session.Current?.Username ?? string.Empty;
            await _wallAppService.UpdateWallNameAsync(item.Id, newName, updatedBy);

            _logger.LogInformation("修改墙体名称: WallId={WallId}, NewName={WallName}", item.WallId, newName);

            // 立刻刷新表格数据
            await ApplyFiltersAsync();
        }

        // ==================== 命令：软删除 ====================
        [RelayCommand(CanExecute = nameof(CanEditWall))]
        private async Task DeleteSelectedAsync()
        {
            if (!SelectedItems.Any())
            {
                MessageBox.Show("请先选择要删除的墙体", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var result = MessageBox.Show(
                $"确认软删除选中的 {SelectedItems.Count} 条墙体数据？\n\n（软删除后可通过\"显示已删除\"筛选找到并恢复）",
                "确认软删除",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result != MessageBoxResult.Yes)
                return;

            var updatedBy = _session.Current?.Username ?? string.Empty;
            var toRemove = SelectedItems.ToList();
            var wallIds = toRemove.Select(i => i.Id).ToList();

            await _wallAppService.SoftDeleteManyAsync(wallIds, updatedBy);

            foreach (var item in toRemove)
            {
                item.IsSelected = false;
                item.IsDeleted = true;
            }

            SelectedItems.Clear();
            await ApplyFiltersAsync();
            _logger.LogInformation("批量软删除: {Count}条", toRemove.Count);
        }

        // ==================== 命令：恢复已删除 ====================
        [RelayCommand(CanExecute = nameof(CanEditWall))]
        private async Task RestoreSelectedAsync()
        {
            if (!SelectedItems.Any())
            {
                MessageBox.Show("请先选择要恢复的墙体", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var updatedBy = _session.Current?.Username ?? string.Empty;
            var wallIds = SelectedItems.Select(i => i.Id).ToList();

            await _wallAppService.RestoreManyAsync(wallIds, updatedBy);

            foreach (var item in SelectedItems)
            {
                item.IsDeleted = false;
                item.UpdatedBy = updatedBy;
                item.UpdatedAt = DateTime.Now;
            }

            await ApplyFiltersAsync();
            _logger.LogInformation("批量恢复: {Count}条", SelectedItems.Count);
        }

        // ==================== 命令：导出 ====================
        [RelayCommand(CanExecute = nameof(CanExport))]
        private async Task ExportAsync()
        {
            await _authorization.RequireAsync(Permission.ExportReports);
            var dialog = new SaveFileDialog
            {
                Title = "导出墙体清单",
                Filter = "CSV 文件|*.csv|JSON 文件|*.json",
                FileName = $"墙体清单_{DateTime.Now:yyyyMMdd_HHmmss}"
            };

            if (dialog.ShowDialog() != true)
                return;

            try
            {
                var data = _filteredItems;
                var ext = Path.GetExtension(dialog.FileName).ToLower();

                if (ext == ".csv")
                    await ExportCsvAsync(dialog.FileName, data);
                else
                    await ExportJsonAsync(dialog.FileName, data);

                MessageBox.Show($"成功导出 {data.Count} 条记录", "导出完成",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                _logger.LogInformation("导出完成: {Path}, {Count}条", dialog.FileName, data.Count);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"导出失败: {ex.Message}", "错误",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                _logger.LogError(ex, "导出失败");
            }
        }

        // ==================== 命令：查看BIM模型渲染 ====================
        [RelayCommand(CanExecute = nameof(CanPreviewWallItem))]
        private async Task ViewDetail(WallListItem? item)
        {
            if (item == null) return;

            try
            {
                var matches = await _bim.ListAsync(false, item.ProjectName, item.WallId, preview: true);
                var row = matches.SingleOrDefault();
                if (row == null) { MessageBox.Show(LocalizationService.Instance["Bim_NoMatch"]); return; }
                _mainPageViewModel.AddOrActivateTab(nameof(Station.Wpf.Bim.BimDataRenderPage), page =>
                    _ = ((Station.Wpf.Bim.BimDataRenderPage)page).ShowAsync(row));
            }
            catch (Exception ex) { MessageBox.Show(ex.Message); }
            _logger.LogInformation("跳转到BIM模型渲染: WallId={WallId}", item.WallId);
        }

        // ==================== 命令：查看MOM模型渲染 ====================
        [RelayCommand(CanExecute = nameof(CanPreviewWallItem))]
        private void ViewMomRender(WallListItem? item)
        {
            if (item == null) return;

            _mainPageViewModel.AddOrActivateTab("MomDataRenderPage", onPageCreated: page =>
            {
                if (page is WallInspection.Wpf.Views.MomDataRenderPage momPage && momPage.DataContext is WallInspection.Wpf.ViewModels.MomDataRenderViewModel vm)
                {
                    _ = vm.SearchAndLoadAsync(item.Id, item.WallId);
                }
            });

            _logger.LogInformation("跳转到MOM模型渲染: WallId={WallId}", item.WallId);
        }

        // ==================== 命令：编辑 JSON 数据（跳转到 JSON 编辑器） ====================
        [RelayCommand(CanExecute = nameof(CanEditWallItem))]
        private void EditJsonData(WallListItem? item)
        {
            if (item == null) return;

            _mainPageViewModel.AddOrActivateTab("JsonEditPage", onPageCreated: page =>
            {
                if (page is Views.JsonEditPage jsonPage && jsonPage.DataContext is JsonEditPageViewModel vm)
                    _ = vm.SetWallIdAsync($"{item.ProjectName}/{item.WallId}");
            });

            _logger.LogInformation("跳转到JSON编辑器: WallId={WallId}", item.WallId);
        }

        // ==================== 命令：搜索 ====================
        [RelayCommand]
        private async Task SearchAsync()
        {
            CurrentPage = 1;
            await ApplyFiltersAsync();
        }

        // ==================== 命令：重置筛选 ====================
        [RelayCommand]
        private async Task ResetFilterAsync()
        {
            SearchProjectName = string.Empty;
            SearchWallId = string.Empty;
            SearchWallName = string.Empty;
            FilterFloor = null;
            FilterStatus = null;
            FilterPriority = null;
            FilterPipelineStage = null;
			FilterAuditStatus = null;
			FilterDateFrom = null;
            FilterDateTo = null;
            CurrentPage = 1;
            await ApplyFiltersAsync();
        }

        // ==================== 命令：翻页 ====================
        [RelayCommand]
        private async Task GoToPage(object? parameter)
        {
            var page = parameter switch
            {
                int p => p,
                string s when int.TryParse(s, out var p) => p,
                _ => -1
            };

            if (page < 1 || page > TotalPages) return;
            CurrentPage = page;
            await ApplyFiltersAsync();
        }

        // ==================== 命令：修改每页条数 ====================
        [RelayCommand]
        private async Task ChangePageSizeAsync(object? parameter)
        {
            var size = parameter switch
            {
                int s => s,
                string str when int.TryParse(str, out var s) => s,
                _ => 20
            };

            PageSize = size;
            CurrentPage = 1;
            await ApplyFiltersAsync();
        }

        // ==================== 命令：排序 ====================
        [RelayCommand]
        private async Task SortByAsync(string field)
        {
            if (SortField == field)
                SortAscending = !SortAscending;
            else
            {
                SortField = field;
                SortAscending = true;
            }

            await ApplyFiltersAsync();
        }

        // ==================== 核心方法：应用筛选 ====================
        public async Task ApplyFiltersAsync()
        {
            try
            {
                var input = new WallQueryInput
                {
                    ProjectName = string.IsNullOrWhiteSpace(SearchProjectName) ? null : SearchProjectName,
                    Floor = FilterFloor,
                    WallId = string.IsNullOrWhiteSpace(SearchWallId) ? null : SearchWallId,
                    WallName = string.IsNullOrWhiteSpace(SearchWallName) ? null : SearchWallName,
                    Statuses = FilterStatus.HasValue
                        ? new List<int> { (int)FilterStatus.Value }
                        : null,
                    Priorities = FilterPriority.HasValue
                        ? new List<int> { (int)FilterPriority.Value }
                        : null,
                    PipelineStages = FilterPipelineStage.HasValue
                        ? new List<PipelineStage> { FilterPipelineStage.Value }
                        : null,
                    AuditStatuses = FilterAuditStatus.HasValue
                        ? new List<int> { (int)FilterAuditStatus.Value }
                        : null,
                    EndProductionTimeFrom = FilterDateFrom,
                    EndProductionTimeTo = FilterDateTo,
                    SortField = SortField,
                    SortAscending = SortAscending,
                    Page = CurrentPage,
                    PageSize = PageSize
                };

                _pendingVersions = await _jobs.SynchronizeAsync();
                var pagedResult = await _wallAppService.QueryWallsAsync(input);

                var entities = pagedResult.Items;
                _filteredItems = MapDtosToWallListItems(entities);
                var orderInfo = (await _jobs.OrderInfoAsync(entities.Where(w => w.CentralWallId.HasValue)
                    .Select(w => w.CentralWallId!.Value).ToArray())).ToDictionary(i => i.WallId);
                foreach (var (item, dto) in _filteredItems.Zip(entities))
                    if (dto.CentralWallId is long id && orderInfo.TryGetValue(id, out var info))
                    {
                        item.OrderNo = info.Number;
                        item.OrderStatus = info.Status.ToString();
                        item.OrderSource = info.Source.ToString();
                    }

                TotalItems = (int)pagedResult.TotalCount;
                TotalPages = TotalItems > 0
                    ? (int)Math.Ceiling((double)TotalItems / PageSize)
                    : 0;

                if (TotalPages == 0)
                {
                    CurrentPage = 1;
                }
                else if (CurrentPage > TotalPages)
                {
                    CurrentPage = TotalPages;
                }

                HasPreviousPage = TotalPages > 0 && CurrentPage > 1;
                HasNextPage = TotalPages > 0 && CurrentPage < TotalPages;
                IsEmpty = TotalItems == 0;

                RefreshDisplay();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "应用筛选失败");
                HasError = true;
                ErrorMessage = $"查询失败: {ex.Message}";
            }
        }

        // ==================== 刷新当前页数据 ====================
        private void RefreshDisplay()
        {
            // 复用 ObservableCollection，避免每次 new 导致 DataGrid 整体重建可视化树
            var existing = DisplayItems;
            var newItems = _filteredItems;

            // 先同步 IsSelected 状态（保留用户已选中的勾选状态）
            var selectedIds = new HashSet<long>(existing.Where(x => x.IsSelected).Select(x => x.Id));

            existing.Clear();
            foreach (var item in newItems)
            {
                if (selectedIds.Contains(item.Id))
                    item.IsSelected = true;
                existing.Add(item);
            }

            UpdateIsAllSelected();
        }

        // ==================== DTO → WallListItem 映射 ====================
		private List<WallListItem> MapDtosToWallListItems(List<WallDto> dtos)
		{
			return dtos.Select(dto => new WallListItem
			{
				Id = dto.Id,
				ProjectName = dto.ProjectName,
				Floor = dto.Floor,
				WallId = dto.WallId,
				WallName = dto.WallName,
				ImportTime = dto.ImportTime,
				StartProductionTime = dto.StartProductionTime,
				EndProductionTime = dto.EndProductionTime,
				PipelineStage = dto.PipelineStage,
				Priority = dto.Priority,
				Status = (ProcessStatus)dto.Status,
				AuditStatus = dto.AuditStatus,
				HasPendingVersion = dto.CentralWallId is long id && _pendingVersions.Contains(id),
				SourceType = dto.SourceType,
				SchemaVersion = dto.SchemaVersion,
				IsDeleted = dto.IsDeleted,
				UpdatedAt = dto.UpdatedAt,
				UpdatedBy = dto.UpdatedBy,
				ValidationErrorSummary = dto.ValidationErrorSummary
			}).ToList();
		}

        // ==================== CheckBox 选中同步 ====================
        public void SyncSelectedItemsAndAllSelected()
        {
            var allItems = GetAllCurrentDisplayedItems();
            var selected = allItems.Where(x => x.IsSelected).ToList();
            SelectedItems = new ObservableCollection<WallListItem>(selected);
            UpdateIsAllSelected();
        }

        private List<WallListItem> GetAllCurrentDisplayedItems()
        {
            return _filteredItems.ToList();
        }

        private void UpdateIsAllSelected()
        {
            if (DisplayItems.Count == 0)
            {
                IsAllSelected = false;
                return;
            }

            var selectedCount = DisplayItems.Count(x => x.IsSelected);
            IsAllSelected = selectedCount == DisplayItems.Count
                ? true
                : selectedCount == 0
                    ? false
                    : null;
        }

        public void SelectAllCurrentPage()
        {
            foreach (var item in DisplayItems)
                item.IsSelected = true;
            SyncSelectedItemsAndAllSelected();
        }

        public void DeselectAllCurrentPage()
        {
            foreach (var item in DisplayItems)
                item.IsSelected = false;
            SyncSelectedItemsAndAllSelected();
        }

        // ==================== 更新可选楼层列表 ====================
        private async Task UpdateAvailableFloorsAsync()
        {
            var floors = await _wallAppService.GetAvailableFloorsAsync(
                string.IsNullOrWhiteSpace(SearchProjectName) ? null : SearchProjectName);
            AvailableFloors = new ObservableCollection<int>(floors);
        }

        private async Task ShowImportResultAsync(ImportResult result)
        {
            var batch = result.Batch;
            ImportProgressMessage = string.Format(LocalizationService.Instance["Production_ImportResult"],
                batch.NewWalls, batch.NewVersions, batch.Unchanged, batch.Skipped, batch.Failed);
            if (result.OrderNo != null) ImportProgressMessage += $"  任务单 {result.OrderNo}";
            await ApplyFiltersAsync();
            await UpdateAvailableFloorsAsync();
            MessageBox.Show(string.Join("\n", new[] { ImportProgressMessage }.Concat(result.Errors).Concat(result.SkippedFiles.Select(p => $"跳过 {p}"))),
                "生产管理", MessageBoxButton.OK,
                batch.Failed == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }

        // ==================== 导出 CSV ====================
        private static async Task ExportCsvAsync(string filePath, List<WallListItem> data)
        {
            await using var writer = new StreamWriter(filePath, false, System.Text.Encoding.UTF8);
            await writer.WriteLineAsync("项目名称,楼层,墙体ID,墙体名称,版本号,导入时间,管线阶段,加工优先级,生产状态,审核状态,数据来源");

            foreach (var item in data)
            {
                await writer.WriteLineAsync(
                    $"\"{item.ProjectName}\",{item.Floor},\"{item.WallId}\",\"{item.WallName}\"," +
                    $"{item.SchemaVersion}," +
                    $"\"{item.ImportTime:yyyy-MM-dd HH:mm:ss}\",{item.PipelineStageText},{item.Priority},{item.Status},{item.AuditStatusText},{item.SourceTypeText}");
            }
        }

        // ==================== 导出 JSON ====================
        private static async Task ExportJsonAsync(string filePath, List<WallListItem> data)
        {
            var exportList = data.Select(x => new
            {
                x.ProjectName,
                x.Floor,
                x.WallId,
                x.WallName,
                Version = x.SchemaVersion,
                ImportTime = x.ImportTime.ToString("yyyy-MM-dd HH:mm:ss"),
                PipelineStage = x.PipelineStageText,
                Priority = x.Priority,
                Status = x.Status.ToString(),
                AuditStatus = x.AuditStatusText,
                SourceType = x.SourceTypeText,
                x.ValidationErrorSummary
            }).ToList();

            var json = JsonSerializer.Serialize(exportList, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(filePath, json, System.Text.Encoding.UTF8);
        }
    }

    /// <summary>
    /// 简单的输入对话框辅助类
    /// </summary>
    internal static class InteractionHelper
    {
        public static string? ShowInputDialog(string title, string message, string defaultValue = "")
        {
            var result = Microsoft.VisualBasic.Interaction.InputBox(
                message, title, defaultValue, -1, -1);
            return string.IsNullOrWhiteSpace(result) ? null : result;
        }
    }
}
