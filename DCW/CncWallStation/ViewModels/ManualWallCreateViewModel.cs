using XBrace.Station.Wpf.ViewModels;
using XBrace.Station.Localization;
using CncWallStation.Consts;
using CncWallStation.Models;
using CncWallStation.Models.Dtos;
using CncWallStation.Models.Enums;
using CncWallStation.Services;
using CncWallStation.Services.Application;
using CncWallStation.Services.ManualWall;
using CncWallStation.Services.ManualWall.Versions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using System.Collections.ObjectModel;
using System.Windows;

namespace CncWallStation.ViewModels
{
    /// <summary>
    /// 「手动创建」页面 ViewModel：
    /// 左侧为已保存的手动墙体列表，右侧为按特征拆分的录入 Tab。
    /// </summary>
    public partial class ManualWallCreateViewModel : ObservableObject
    {
        private readonly IManualWallAppService _manualWallAppService;
        private readonly MainPageViewModel _mainPageViewModel;
        private readonly ILogger<ManualWallCreateViewModel> _logger;

        /// <summary>加载选中记录时抑制脏标记与二次加载</summary>
        private bool _isApplyingConfig;

        /// <summary>来源/项目下拉变化时抑制重复查询（初始化与回填期间）</summary>
        private bool _suppressFilterReload;

        /// <summary>回退列表选中项时抑制脏数据确认</summary>
        private bool _suppressSelectionReload;

        /// <summary>当前载入的编辑草稿（含版本、原始 JSON、能力矩阵）</summary>
        private ManualWallDraft? _draft;

        /// <summary>当前载入墙体的数据来源（用于判断是否需要重建确认）</summary>
        private int _loadedSourceType = (int)WallSourceType.手动创建;

        /// <summary>本次载入的导入墙体是否已确认过重建</summary>
        private bool _importedRebuildConfirmed;

        public ManualWallCreateViewModel(
            IManualWallAppService manualWallAppService,
            MainPageViewModel mainPageViewModel,
            ILogger<ManualWallCreateViewModel> logger)
        {
            _manualWallAppService = manualWallAppService;
            _mainPageViewModel = mainPageViewModel;
            _logger = logger;

            _ = InitializeAsync();
        }

        /// <summary>读取本地化字符串（键名见 Strings.resx）</summary>
        private static string L(string key) => LocalizationService.Instance[key];

        /// <summary>读取本地化字符串并按 {0}/{1} 占位符格式化</summary>
        private static string L(string key, params object?[] args)
            => string.Format(LocalizationService.Instance[key], args);

        // ══════════════════════════════════════════════════════
        //  选项集合
        // ══════════════════════════════════════════════════════

        public IReadOnlyList<WallTypeOption> WallTypeOptions { get; } = new List<WallTypeOption>
        {
            new(WallType.XBraceWall, "X-Brace Wall"),
            new(WallType.AacWall, "AAC Wall"),
            new(WallType.PonyWall, "Pony Wall")
        };

        public IReadOnlyList<EnumOption<RebarDirection>> RebarDirectionOptions { get; } = new List<EnumOption<RebarDirection>>
        {
            new(RebarDirection.Horizontal, L("Manual_Opt_DirectionHorizontal")),
            new(RebarDirection.Vertical, L("Manual_Opt_DirectionVertical"))
        };

        public IReadOnlyList<EnumOption<RebarFace>> RebarFaceOptions { get; } = new List<EnumOption<RebarFace>>
        {
            new(RebarFace.Top, L("Manual_Opt_FaceTop")),
            new(RebarFace.Bottom, L("Manual_Opt_FaceBottom"))
        };

        public IReadOnlyList<EnumOption<RebarArrayDirection>> RebarArrayDirectionOptions { get; } = new List<EnumOption<RebarArrayDirection>>
        {
            new(RebarArrayDirection.None, L("Manual_Opt_ArrayNone")),
            new(RebarArrayDirection.X, L("Manual_Opt_ArrayX")),
            new(RebarArrayDirection.Z, L("Manual_Opt_ArrayZ"))
        };

        /// <summary>MEP 电缆节点类型下拉选项（与转换器识别的 type 取值一致）</summary>
        public IReadOnlyList<TextOption> MepPointTypeOptions { get; } = new List<TextOption>
        {
            new(ManualWallDefaults.MepPointTypeNormal, L("Manual_Opt_MepNormal")),
            new(ManualWallDefaults.MepPointTypeCorner, L("Manual_Opt_MepCorner")),
            new(ManualWallDefaults.MepPointTypeWaffleBox, L("Manual_Opt_MepWaffleBox")),
            new(ManualWallDefaults.MepPointTypeDevice, L("Manual_Opt_MepDevice")),
            new(ManualWallDefaults.MepPointTypePiercing, L("Manual_Opt_MepPiercing"))
        };

        /// <summary>墙体来源筛选选项：全部 / 手动创建 / 自动导入</summary>
        public IReadOnlyList<SourceOption> SourceOptions { get; } = new List<SourceOption>
        {
            new(null, "Manual_Source_All"),
            new(WallSourceType.手动创建, "Manual_Source_Manual"),
            new(WallSourceType.自动导入, "Manual_Source_Imported")
        };

        // ══════════════════════════════════════════════════════
        //  列表 / 查询状态
        // ══════════════════════════════════════════════════════

        [ObservableProperty]
        private ObservableCollection<WallListItem> _wallItems = new();

        [ObservableProperty]
        private ObservableCollection<ProjectDto> _projects = new();

        /// <summary>查询栏项目下拉（含「全部项目」占位项，Id=0）</summary>
        [ObservableProperty]
        private ObservableCollection<ProjectDto> _projectFilters = new();

        [ObservableProperty]
        private ProjectDto? _selectedProject;

        /// <summary>查询栏当前项目筛选（Id=0 表示全部）</summary>
        [ObservableProperty]
        private ProjectDto? _filterProject;

        [ObservableProperty]
        private SourceOption _selectedSourceOption = null!;

        [ObservableProperty]
        private WallListItem? _selectedWall;

        /// <summary>当前墙体的 BimJson 版本（如 v0.0.1）；新建为 v0.0.0</summary>
        [ObservableProperty]
        private string _schemaVersionText = string.Empty;

        // ── 版本能力（控制右侧页签可编辑性）──────────────
        [ObservableProperty]
        private bool _isColumnsEditable = true;

        [ObservableProperty]
        private bool _isBracingEditable = true;

        [ObservableProperty]
        private bool _isBottomKeyEditable = true;

        [ObservableProperty]
        private bool _isTopKeyEditable = true;

        [ObservableProperty]
        private bool _isRebarEditable = true;

        [ObservableProperty]
        private bool _isPositioningHoleEditable = true;

        [ObservableProperty]
        private bool _isMepDeviceEditable = true;

        [ObservableProperty]
        private bool _isMepCableEditable = true;

        /// <summary>当前版本的能力受限说明（无受限时为空）</summary>
        [ObservableProperty]
        private string _capabilityHint = string.Empty;

        [ObservableProperty]
        private bool _hasCapabilityHint;

        [ObservableProperty]
        private string _searchKeyword = string.Empty;

        [ObservableProperty]
        private bool _isBusy;

        [ObservableProperty]
        private string _statusMessage = L("Manual_Status_Ready");

        [ObservableProperty]
        private string _errorSummary = string.Empty;

        [ObservableProperty]
        private int _currentPage = 1;

        [ObservableProperty]
        private int _totalPages;

        [ObservableProperty]
        private int _totalItems;

        public const int PageSize = 20;

        // ══════════════════════════════════════════════════════
        //  表单字段
        // ══════════════════════════════════════════════════════

        [ObservableProperty]
        private long _currentEntityId;

        [ObservableProperty]
        private string _wallId = string.Empty;

        [ObservableProperty]
        private string _wallName = string.Empty;

        [ObservableProperty]
        private int _floor = 1;

        [ObservableProperty]
        private double _length;

        [ObservableProperty]
        private double _height;

        [ObservableProperty]
        private double _thickness = 200;

        [ObservableProperty]
        private WallTypeOption _selectedWallTypeOption = null!;

        [ObservableProperty]
        private ObservableCollection<ManualColumnRow> _columns = new();

        [ObservableProperty]
        private ManualColumnRow? _selectedColumn;

        [ObservableProperty]
        private double _bottomKeyY = 118;

        [ObservableProperty]
        private ObservableCollection<KeyXRow> _bottomKeyXs = new();

        [ObservableProperty]
        private KeyXRow? _selectedBottomKeyX;

        [ObservableProperty]
        private double _topKeyY = 107;

        [ObservableProperty]
        private ObservableCollection<KeyXRow> _topKeyXs = new();

        [ObservableProperty]
        private KeyXRow? _selectedTopKeyX;

        [ObservableProperty]
        private ObservableCollection<KeyXRow> _bracingXs = new();

        [ObservableProperty]
        private KeyXRow? _selectedBracingX;

        [ObservableProperty]
        private ObservableCollection<RebarGroupRow> _rebarGroups = new();

        [ObservableProperty]
        private RebarGroupRow? _selectedRebarGroup;

        /// <summary>是否为外墙（边模槽判定）</summary>
        [ObservableProperty]
        private bool _isOutsideWall;

        [ObservableProperty]
        private ObservableCollection<PositioningHoleRow> _positioningHoles = new();

        [ObservableProperty]
        private PositioningHoleRow? _selectedPositioningHole;

        [ObservableProperty]
        private ObservableCollection<MepDeviceRow> _mepDevices = new();

        [ObservableProperty]
        private MepDeviceRow? _selectedMepDevice;

        [ObservableProperty]
        private ObservableCollection<MepCableRow> _mepCables = new();

        [ObservableProperty]
        private MepCableRow? _selectedMepCable;

        [ObservableProperty]
        private MepCablePointRow? _selectedMepCablePoint;

        [ObservableProperty]
        private string _jsonPreview = string.Empty;

        [ObservableProperty]
        private string _xBracePreview = string.Empty;

        [ObservableProperty]
        private bool _isDirty;

        /// <summary>当前是否编辑已有记录</summary>
        public bool IsEditing => CurrentEntityId > 0;

        // ══════════════════════════════════════════════════════
        //  初始化 / 查询
        // ══════════════════════════════════════════════════════

        private async Task InitializeAsync()
        {
            _suppressFilterReload = true;
            try
            {
                SelectedSourceOption ??= SourceOptions[0];
                SelectedWallTypeOption ??= WallTypeOptions[0];
            }
            finally
            {
                _suppressFilterReload = false;
            }

            await ReloadProjectsAsync();
            await LoadWallsAsync();
            NewWall();
        }

        private async Task ReloadProjectsAsync()
        {
            try
            {
                var projects = await _manualWallAppService.GetProjectsAsync();
                Projects = new ObservableCollection<ProjectDto>(projects);

                var filters = new List<ProjectDto>
                {
                    new() { Id = 0, ProjectName = L("Manual_Project_All") }
                };
                filters.AddRange(projects);
                ProjectFilters = new ObservableCollection<ProjectDto>(filters);

                _suppressFilterReload = true;
                try
                {
                    if (SelectedProject == null || !Projects.Any(p => p.Id == SelectedProject.Id))
                        SelectedProject = Projects.FirstOrDefault();

                    FilterProject = ProjectFilters.FirstOrDefault();
                }
                finally
                {
                    _suppressFilterReload = false;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "加载项目列表失败");
                ErrorSummary = L("Manual_Err_LoadProjects", ex.Message);
            }
        }

        /// <summary>来源下拉切换：重置分页并按新来源查询</summary>
        partial void OnSelectedSourceOptionChanged(SourceOption? value)
        {
            if (_suppressFilterReload || value == null)
                return;

            CurrentPage = 1;
            _ = LoadWallsAsync();
        }

        /// <summary>查询栏项目切换：重置分页并按新项目查询（不影响表单中的项目）</summary>
        partial void OnFilterProjectChanged(ProjectDto? value)
        {
            if (_suppressFilterReload)
                return;

            CurrentPage = 1;
            _ = LoadWallsAsync();
        }

        [RelayCommand]
        private async Task LoadWallsAsync()
        {
            try
            {
                IsBusy = true;

                var keepEntityId = CurrentEntityId;

                var projectFilter = FilterProject is { Id: > 0 } ? FilterProject.ProjectName : null;

                var result = await _manualWallAppService.QueryWallsAsync(
                    SearchKeyword,
                    projectFilter,
                    SelectedSourceOption?.Value,
                    CurrentPage,
                    PageSize);

                TotalItems = (int)result.TotalCount;
                TotalPages = TotalItems > 0 ? (int)Math.Ceiling((double)TotalItems / PageSize) : 0;

                WallItems = new ObservableCollection<WallListItem>(result.Items.Select(MapToListItem));

                if (TotalPages > 0 && CurrentPage > TotalPages)
                    CurrentPage = TotalPages;

                RestoreSelection(keepEntityId);

                StatusMessage = L("Manual_Status_WallCount", TotalItems);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "查询墙体清单失败");
                ErrorSummary = L("Manual_Err_QueryFailed", ex.Message);
            }
            finally
            {
                IsBusy = false;
            }
        }

        /// <summary>刷新列表后按实体主键恢复选中项，避免保存/转换后丢失上下文</summary>
        private void RestoreSelection(long entityId)
        {
            if (entityId <= 0)
                return;

            var matched = WallItems.FirstOrDefault(w => w.Id == entityId);
            if (matched == null)
                return;

            _suppressSelectionReload = true;
            try
            {
                SelectedWall = matched;
            }
            finally
            {
                _suppressSelectionReload = false;
            }
        }

        [RelayCommand]
        private async Task SearchAsync()
        {
            CurrentPage = 1;
            await LoadWallsAsync();
        }

        [RelayCommand]
        private async Task ResetSearchAsync()
        {
            SearchKeyword = string.Empty;

            _suppressFilterReload = true;
            try
            {
                SelectedSourceOption = SourceOptions[0];
                FilterProject = ProjectFilters.FirstOrDefault();
            }
            finally
            {
                _suppressFilterReload = false;
            }

            CurrentPage = 1;
            await LoadWallsAsync();
        }

        [RelayCommand]
        private async Task PreviousPageAsync()
        {
            if (CurrentPage <= 1) return;
            CurrentPage--;
            await LoadWallsAsync();
        }

        [RelayCommand]
        private async Task NextPageAsync()
        {
            if (CurrentPage >= TotalPages) return;
            CurrentPage++;
            await LoadWallsAsync();
        }

        private static WallListItem MapToListItem(WallDto dto) => new()
        {
            Id = dto.Id,
            ProjectName = dto.ProjectName,
            Floor = dto.Floor,
            WallId = dto.WallId,
            WallName = dto.WallName,
            ImportTime = dto.ImportTime,
            PipelineStage = dto.PipelineStage,
            Priority = dto.Priority,
            Status = (ProcessStatus)dto.Status,
            AuditStatus = dto.AuditStatus,
            SourceType = dto.SourceType,
            SchemaVersion = dto.SchemaVersion,
            UpdatedAt = dto.UpdatedAt,
            UpdatedBy = dto.UpdatedBy
        };

        // ══════════════════════════════════════════════════════
        //  选中记录加载 / 新建
        // ══════════════════════════════════════════════════════

        partial void OnSelectedWallChanged(WallListItem? value)
        {
            if (_isApplyingConfig || _suppressSelectionReload || value == null)
                return;

            // 存在未保存修改时，切换墙体需二次确认
            if (IsDirty && CurrentEntityId > 0)
            {
                var confirm = MessageBox.Show(
                    L("Manual_Msg_SwitchDirty"),
                    L("Manual_Title_Tip"), MessageBoxButton.YesNo, MessageBoxImage.Question);

                if (confirm != MessageBoxResult.Yes)
                {
                    RevertSelection();
                    return;
                }
            }

            _ = LoadSelectedWallAsync(value);
        }

        private async Task LoadSelectedWallAsync(WallListItem item)
        {
            try
            {
                IsBusy = true;
                ErrorSummary = string.Empty;

                var result = await _manualWallAppService.TryLoadDraftAsync(item.Id);
                if (!result.Success || result.Draft == null)
                {
                    StatusMessage = result.Message;
                    ErrorSummary = result.Message;

                    if (result.UnsupportedVersion)
                        PromptOpenJsonEditor(item, result.SchemaVersion);
                    else
                        RevertSelection();

                    return;
                }

                ApplyDraft(result.Draft);

                _loadedSourceType = item.SourceType;
                _importedRebuildConfirmed = false;

                StatusMessage = result.Message;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "加载墙体失败: WallId={WallId}", item.WallId);
                ErrorSummary = L("Manual_Err_LoadWall", ex.Message);
            }
            finally
            {
                IsBusy = false;
            }
        }

        /// <summary>版本未注册时的兜底：引导用户到 JSON 原文编辑器修改</summary>
        private void PromptOpenJsonEditor(WallListItem item, string version)
        {
            var message = L("Manual_Msg_UnsupportedVersion", item.WallId, version);

            var confirm = MessageBox.Show(
                message, L("Manual_Title_Tip"), MessageBoxButton.YesNo, MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.Yes)
            {
                RevertSelection();
                return;
            }

            _mainPageViewModel.AddOrActivateTab("JsonEditPage", onPageCreated: page =>
            {
                if (page is Views.JsonEditPage jsonPage && jsonPage.DataContext is JsonEditPageViewModel vm)
                    _ = vm.SetWallIdAsync($"{item.ProjectName}/{item.WallId}");
            });
        }

        /// <summary>把列表选中项回退到当前编辑中的墙体，保持表单内容与选中状态一致</summary>
        private void RevertSelection()
        {
            var current = CurrentEntityId > 0
                ? WallItems.FirstOrDefault(w => w.Id == CurrentEntityId)
                : null;

            _suppressSelectionReload = true;
            try
            {
                SelectedWall = current;
            }
            finally
            {
                _suppressSelectionReload = false;
            }
        }

        [RelayCommand]
        private void NewWall()
        {
            _loadedSourceType = (int)WallSourceType.手动创建;
            _importedRebuildConfirmed = false;

            ApplyDraft(new ManualWallDraft
            {
                Config = new ManualWallConfig
                {
                    ProjectName = Projects.FirstOrDefault()?.ProjectName ?? string.Empty,
                    Floor = 1,
                    WallType = WallType.XBraceWall
                },
                SchemaVersion = ManualWallDefaults.SchemaVersion,
                SourceJson = null,
                Capabilities = BimWallEditorCapabilities.V000
            });

            WallId = $"MANUAL-{DateTime.Now:yyyyMMddHHmmss}";

            _suppressSelectionReload = true;
            try
            {
                SelectedWall = null;
            }
            finally
            {
                _suppressSelectionReload = false;
            }

            StatusMessage = L("Manual_Status_NewWall");
        }

        /// <summary>应用草稿：回填表单、更新版本徽标与能力矩阵</summary>
        private void ApplyDraft(ManualWallDraft draft)
        {
            _draft = draft;
            ApplyConfig(draft.Config);

            SchemaVersionText = string.IsNullOrWhiteSpace(draft.SchemaVersion)
                ? string.Empty
                : $"v{draft.SchemaVersion}";

            ApplyCapabilities(draft.Capabilities);
        }

        /// <summary>按版本能力裁剪右侧页签并生成提示文案</summary>
        private void ApplyCapabilities(BimWallEditorCapabilities capabilities)
        {
            IsColumnsEditable = capabilities.EditColumns;
            IsBracingEditable = capabilities.EditBracing;
            IsBottomKeyEditable = capabilities.EditBottomKeys;
            IsTopKeyEditable = capabilities.EditTopKeys;
            IsRebarEditable = capabilities.EditRebars;
            IsPositioningHoleEditable = capabilities.EditPositioningHoles;
            IsMepDeviceEditable = capabilities.EditMepDevices;
            IsMepCableEditable = capabilities.EditMepCables;

            var hints = capabilities.DisabledFeatureKeys
                .Select(key => LocalizationService.Instance[key])
                .Where(text => !string.IsNullOrWhiteSpace(text)
                               && !text.StartsWith("#", StringComparison.Ordinal))
                .ToList();

            CapabilityHint = string.Join("  ·  ", hints);
            HasCapabilityHint = hints.Count > 0;
        }

        private void ApplyConfig(ManualWallConfig config)
        {
            _isApplyingConfig = true;
            try
            {
                CurrentEntityId = config.EntityId;
                WallId = config.WallId;
                WallName = config.WallName;
                Floor = config.Floor <= 0 ? 1 : config.Floor;
                Length = config.Length;
                Height = config.Height;
                Thickness = config.Thickness;

                SelectedWallTypeOption = WallTypeOptions.FirstOrDefault(o => o.Value == config.WallType)
                                         ?? WallTypeOptions[0];

                if (!string.IsNullOrWhiteSpace(config.ProjectName))
                {
                    _suppressFilterReload = true;
                    try
                    {
                        var project = Projects.FirstOrDefault(p => p.ProjectName == config.ProjectName);

                        // 项目可能已不在下拉列表（被过滤/删除），插入占位避免保存时误建同名项目
                        if (project == null)
                        {
                            project = new ProjectDto { ProjectName = config.ProjectName };
                            Projects.Insert(0, project);
                        }

                        SelectedProject = project;
                    }
                    finally
                    {
                        _suppressFilterReload = false;
                    }
                }

                // 起点/终点 X 联动，统一以起点 X 为准（钢柱中心线竖直）
                Columns = new ObservableCollection<ManualColumnRow>(config.Columns.Select(c => new ManualColumnRow
                {
                    StartX = c.StartX,
                    StartZ = c.StartZ,
                    EndZ = c.EndZ
                }));
                RefreshColumnSides();

                BottomKeyY = config.BottomKeyY;
                BottomKeyXs = new ObservableCollection<KeyXRow>(config.BottomKeyXs.Select(x => new KeyXRow { X = x }));

                TopKeyY = config.TopKeyY;
                TopKeyXs = new ObservableCollection<KeyXRow>(config.TopKeyXs.Select(x => new KeyXRow { X = x }));

                BracingXs = new ObservableCollection<KeyXRow>(config.BracingXs.Select(x => new KeyXRow { X = x }));

                RebarGroups = new ObservableCollection<RebarGroupRow>(config.RebarGroups.Select(g => new RebarGroupRow
                {
                    Direction = g.Direction,
                    Face = g.Face,
                    X1 = g.X1,
                    X2 = g.X2,
                    FixedZ = g.FixedZ,
                    Z1 = g.Z1,
                    Z2 = g.Z2,
                    FixedX = g.FixedX,
                    ArrayDirection = g.ArrayDirection,
                    ArraySpacing = g.ArraySpacing,
                    ArrayCount = g.ArrayCount
                }));

                IsOutsideWall = config.IsOutsideWall;

                PositioningHoles = new ObservableCollection<PositioningHoleRow>(
                    config.PositioningHoles.Select(h => new PositioningHoleRow
                    {
                        X = h.X,
                        Y = h.Y
                    }));

                MepDevices = new ObservableCollection<MepDeviceRow>(
                    config.MepDevices.Select(d => new MepDeviceRow
                    {
                        FrontFace = d.FrontFace,
                        X = d.X,
                        Y = d.Y
                    }));

                MepCables = new ObservableCollection<MepCableRow>(
                    config.MepCables.Select(c =>
                    {
                        var cable = new MepCableRow();
                        foreach (var p in c.Points)
                        {
                            cable.Points.Add(new MepCablePointRow
                            {
                                FrontFace = p.FrontFace,
                                X = p.X,
                                Y = p.Y,
                                Type = p.Type
                            });
                        }
                        return cable;
                    }));

                SelectMepCable(MepCables.FirstOrDefault());

                HookRows();

                ErrorSummary = string.Empty;
                IsDirty = false;
                UpdateXBracePreview();
                RefreshPreviewCore();
                OnPropertyChanged(nameof(IsEditing));
            }
            finally
            {
                _isApplyingConfig = false;
            }
        }

        // ══════════════════════════════════════════════════════
        //  行操作
        // ══════════════════════════════════════════════════════

        [RelayCommand]
        private void AddColumn()
        {
            var row = new ManualColumnRow
            {
                StartX = Columns.Count == 0 ? 0 : (float)Length,
                StartZ = 0,
                EndX = Columns.Count == 0 ? 0 : (float)Length,
                EndZ = Height
            };
            row.PropertyChanged += Row_PropertyChanged;

            Columns.Add(row);
            RefreshColumnSides();
            MarkDirty();
        }

        [RelayCommand]
        private void RemoveColumn(ManualColumnRow? row)
        {
            if (row == null) return;
            Columns.Remove(row);
            RefreshColumnSides();
            MarkDirty();
        }

        [RelayCommand]
        private void AddBottomKey()
        {
            var row = new KeyXRow { X = 0 };
            row.PropertyChanged += Row_PropertyChanged;
            BottomKeyXs.Add(row);
            MarkDirty();
        }

        [RelayCommand]
        private void RemoveBottomKey(KeyXRow? row)
        {
            if (row == null) return;
            BottomKeyXs.Remove(row);
            MarkDirty();
        }

        [RelayCommand]
        private void AddTopKey()
        {
            var row = new KeyXRow { X = 0 };
            row.PropertyChanged += Row_PropertyChanged;
            TopKeyXs.Add(row);
            MarkDirty();
        }

        [RelayCommand]
        private void RemoveTopKey(KeyXRow? row)
        {
            if (row == null) return;
            TopKeyXs.Remove(row);
            MarkDirty();
        }

        [RelayCommand]
        private void AddBracing()
        {
            var row = new KeyXRow { X = (float)(Length / 2) };
            row.PropertyChanged += Row_PropertyChanged;
            BracingXs.Add(row);
            MarkDirty();
        }

        [RelayCommand]
        private void RemoveBracing(KeyXRow? row)
        {
            if (row == null) return;
            BracingXs.Remove(row);
            MarkDirty();
        }

        [RelayCommand]
        private void AddRebarGroup()
        {
            var row = new RebarGroupRow
            {
                Direction = RebarDirection.Horizontal,
                Face = RebarFace.Top,
                X1 = 0,
                X2 = (float)Length,
                FixedZ = (float)(Height / 2),
                Z1 = 0,
                Z2 = (float)Height,
                FixedX = (float)(Length / 2),
                ArrayCount = 1
            };

            row.PropertyChanged += Row_PropertyChanged;
            RebarGroups.Add(row);
            MarkDirty();
        }

        [RelayCommand]
        private void RemoveRebarGroup(RebarGroupRow? row)
        {
            if (row == null) return;
            RebarGroups.Remove(row);
            MarkDirty();
        }

        // ══════════════════════════════════════════════════════
        //  定位孔 / MEP 行操作
        // ══════════════════════════════════════════════════════

        [RelayCommand]
        private void AddPositioningHole()
        {
            var row = new PositioningHoleRow
            {
                X = 0,
                Y = Math.Round(Thickness / 2, 1)
            };
            row.PropertyChanged += Row_PropertyChanged;
            PositioningHoles.Add(row);
            MarkDirty();
        }

        [RelayCommand]
        private void RemovePositioningHole(PositioningHoleRow? row)
        {
            if (row == null) return;
            PositioningHoles.Remove(row);
            MarkDirty();
        }

        [RelayCommand]
        private void AddMepDevice()
        {
            var row = new MepDeviceRow
            {
                FrontFace = true,
                X = 0,
                Y = 0
            };
            row.PropertyChanged += Row_PropertyChanged;
            MepDevices.Add(row);
            MarkDirty();
        }

        [RelayCommand]
        private void RemoveMepDevice(MepDeviceRow? row)
        {
            if (row == null) return;
            MepDevices.Remove(row);
            MarkDirty();
        }

        [RelayCommand]
        private void AddMepCable()
        {
            var cable = new MepCableRow();
            AddCablePointCore(cable, 0, 0);
            AddCablePointCore(cable, 0, 0);

            MepCables.Add(cable);
            SelectMepCable(cable);
            MarkDirty();
        }

        [RelayCommand]
        private void RemoveMepCable(MepCableRow? row)
        {
            if (row == null) return;
            MepCables.Remove(row);

            if (ReferenceEquals(SelectedMepCable, row))
                SelectMepCable(MepCables.LastOrDefault());

            MarkDirty();
        }

        [RelayCommand]
        private void AddMepCablePoint()
        {
            var cable = SelectedMepCable;
            if (cable == null) return;

            AddCablePointCore(cable, 0, 0);

            SelectedMepCablePoint = cable.Points.LastOrDefault();
            MarkDirty();
        }

        [RelayCommand]
        private void RemoveMepCablePoint(MepCablePointRow? row)
        {
            if (row == null) return;

            var cable = MepCables.FirstOrDefault(c => c.Points.Contains(row));
            if (cable == null) return;

            cable.Points.Remove(row);

            if (ReferenceEquals(SelectedMepCablePoint, row))
                SelectedMepCablePoint = cable.Points.LastOrDefault();

            MarkDirty();
        }

        // ══════════════════════════════════════════════════════
        //  多选删除（表格复选框）
        // ══════════════════════════════════════════════════════

        [RelayCommand]
        private void RemoveSelectedColumns()
        {
            if (RemoveSelected(Columns) == 0) return;
            RefreshColumnSides();
        }

        [RelayCommand]
        private void RemoveSelectedBottomKeys() => RemoveSelected(BottomKeyXs);

        [RelayCommand]
        private void RemoveSelectedTopKeys() => RemoveSelected(TopKeyXs);

        [RelayCommand]
        private void RemoveSelectedBracings() => RemoveSelected(BracingXs);

        [RelayCommand]
        private void RemoveSelectedRebarGroups() => RemoveSelected(RebarGroups);

        [RelayCommand]
        private void RemoveSelectedPositioningHoles() => RemoveSelected(PositioningHoles);

        [RelayCommand]
        private void RemoveSelectedMepDevices() => RemoveSelected(MepDevices);

        [RelayCommand]
        private void RemoveSelectedMepCables()
        {
            var selectedCableRemoved = SelectedMepCable?.IsSelected == true;

            if (RemoveSelected(MepCables) > 0 && selectedCableRemoved)
                SelectMepCable(MepCables.LastOrDefault());
        }

        [RelayCommand]
        private void RemoveSelectedMepCablePoints()
        {
            var cable = SelectedMepCable;
            if (cable == null)
                return;

            var selectedPointRemoved = SelectedMepCablePoint?.IsSelected == true;

            if (RemoveSelected(cable.Points) > 0 && selectedPointRemoved)
                SelectedMepCablePoint = cable.Points.LastOrDefault();
        }

        /// <summary>删除集合中所有勾选行，返回删除数量（有删除时置脏）</summary>
        private int RemoveSelected<T>(ObservableCollection<T> rows) where T : SelectableRow
        {
            var selected = rows.Where(r => r.IsSelected).ToList();
            if (selected.Count == 0)
                return 0;

            foreach (var row in selected)
                rows.Remove(row);

            MarkDirty();
            return selected.Count;
        }

        /// <summary>向电缆追加一个节点（沿用首个节点的加工面，转换器只读取首节点）</summary>
        private void AddCablePointCore(MepCableRow cable, double x, double y)
        {
            var frontFace = cable.Points.FirstOrDefault()?.FrontFace ?? true;

            var point = new MepCablePointRow
            {
                FrontFace = frontFace,
                X = x,
                Y = y,
                Type = ManualWallDefaults.MepPointTypeNormal
            };
            point.PropertyChanged += Row_PropertyChanged;

            cable.Points.Add(point);
        }

        /// <summary>切换选中电缆并同步节点选中项</summary>
        private void SelectMepCable(MepCableRow? cable)
        {
            SelectedMepCable = cable;
            SelectedMepCablePoint = cable?.Points.FirstOrDefault();
        }

        partial void OnSelectedMepCableChanged(MepCableRow? value)
        {
            SelectedMepCablePoint = value?.Points.FirstOrDefault();
        }

        // ══════════════════════════════════════════════════════
        //  保存 / 转换 / 删除
        // ══════════════════════════════════════════════════════

        [RelayCommand]
        private async Task SaveAsync()
        {
            await SaveInternalAsync(convertAfterSave: false);
        }

        [RelayCommand]
        private async Task SaveAndConvertAsync()
        {
            await SaveInternalAsync(convertAfterSave: true);
        }

        private async Task SaveInternalAsync(bool convertAfterSave)
        {
            if (IsBusy) return;

            var config = ToConfig();

            // 已有墙体不允许修改 WallId：BimJson.id 与数据库 WallId 必须保持一致
            if (CurrentEntityId > 0 && _draft != null
                && !string.Equals(_draft.Config.WallId, config.WallId, StringComparison.Ordinal))
            {
                var message = L("Manual_Err_WallIdImmutable");
                ErrorSummary = message;
                StatusMessage = L("Manual_Status_SaveFailedDetail", message);
                MessageBox.Show(message, L("Manual_Title_SaveFailed"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var draft = new ManualWallDraft
            {
                Config = config,
                SchemaVersion = _draft?.SchemaVersion ?? ManualWallDefaults.SchemaVersion,
                SourceJson = _draft?.SourceJson,
                Capabilities = _draft?.Capabilities ?? BimWallEditorCapabilities.V000
            };

            // 编辑导入来源墙体：BimJson 将按版本规则重建表单覆盖的字段，先确认一次
            if (CurrentEntityId > 0
                && _loadedSourceType != (int)WallSourceType.手动创建
                && !_importedRebuildConfirmed)
            {
                var confirm = MessageBox.Show(
                    L("Manual_Msg_RebuildImported"),
                    L("Manual_Title_Tip"), MessageBoxButton.YesNo, MessageBoxImage.Question);

                if (confirm != MessageBoxResult.Yes)
                    return;

                _importedRebuildConfirmed = true;
            }

            try
            {
                IsBusy = true;
                ErrorSummary = string.Empty;

                var result = await _manualWallAppService.SaveDraftAsync(draft);
                if (!result.Success)
                {
                    var detail = result.Errors.Count > 0
                        ? string.Join(L("Manual_Sep_List"), result.Errors)
                        : result.Message;

                    ErrorSummary = detail;
                    StatusMessage = L("Manual_Status_SaveFailed");
                    MessageBox.Show(detail, L("Manual_Title_SaveFailed"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                CurrentEntityId = result.EntityId;
                config.EntityId = result.EntityId;
                OnPropertyChanged(nameof(IsEditing));
                IsDirty = false;
                StatusMessage = result.Message;

                // 刷新补丁基线：连续多次保存时始终基于最新 BimJson 写回
                _draft = new ManualWallDraft
                {
                    Config = config,
                    SchemaVersion = draft.SchemaVersion,
                    SourceJson = result.BimJsonData ?? _draft?.SourceJson,
                    Capabilities = _draft?.Capabilities ?? BimWallEditorCapabilities.V000
                };

                await LoadWallsAsync();
                RefreshPreviewCore();

                if (!convertAfterSave)
                    return;

                var pipeline = await _manualWallAppService.ConvertAsync(result.EntityId);
                if (pipeline.FinalStage == PipelineStage.Ready)
                {
                    StatusMessage = L("Manual_Msg_SaveConvertOk", result.Message);
                }
                else
                {
                    var detail = pipeline.Errors.Count > 0
                        ? string.Join(L("Manual_Sep_List"), pipeline.Errors.Select(e => e.ErrorMessage))
                        : pipeline.FinalStage.ToDisplayText();
                    StatusMessage = L("Manual_Msg_SaveConvertFailed", result.Message, pipeline.FinalStage.ToDisplayText());
                    ErrorSummary = detail;
                    MessageBox.Show(detail, L("Manual_Title_ConvertFailed"), MessageBoxButton.OK, MessageBoxImage.Warning);
                }

                await LoadWallsAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "保存手动墙体异常");
                ErrorSummary = L("Manual_Err_SaveException", ex.Message);
                MessageBox.Show(ErrorSummary, L("Manual_Title_SaveException"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private async Task DeleteAsync()
        {
            if (CurrentEntityId <= 0)
            {
                MessageBox.Show(L("Manual_Msg_SelectWallToDelete"), L("Manual_Title_Tip"),
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var confirm = MessageBox.Show(
                L("Manual_Msg_ConfirmDelete", WallId),
                L("Manual_Title_ConfirmDelete"), MessageBoxButton.YesNo, MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.Yes)
                return;

            try
            {
                IsBusy = true;

                var success = await _manualWallAppService.DeleteAsync(CurrentEntityId);
                if (!success)
                {
                    MessageBox.Show(L("Manual_Err_DeleteFailed"), L("Manual_Title_Error"),
                        MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                StatusMessage = L("Manual_Status_Deleted", WallId);
                NewWall();
                await LoadWallsAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "删除手动墙体异常");
                MessageBox.Show(L("Manual_Err_DeleteException", ex.Message), L("Manual_Title_Error"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                IsBusy = false;
            }
        }

        // ══════════════════════════════════════════════════════
        //  预览
        // ══════════════════════════════════════════════════════

        [RelayCommand]
        private void RefreshPreview()
        {
            RefreshPreviewCore();
        }

        private void RefreshPreviewCore()
        {
            try
            {
                var draft = new ManualWallDraft
                {
                    Config = ToConfig(),
                    SchemaVersion = _draft?.SchemaVersion ?? ManualWallDefaults.SchemaVersion,
                    SourceJson = _draft?.SourceJson,
                    Capabilities = _draft?.Capabilities ?? BimWallEditorCapabilities.V000
                };

                JsonPreview = _manualWallAppService.BuildPreview(draft);
            }
            catch (Exception ex)
            {
                JsonPreview = L("Manual_Err_GeneratePreview", ex.Message);
            }
        }

        private void UpdateXBracePreview()
        {
            if (SelectedWallTypeOption?.Value != WallType.XBraceWall)
            {
                XBracePreview = L("Manual_Msg_XBraceNotApplicable");
                return;
            }

            var validColumns = Columns.Where(c => c != null).ToList();
            if (validColumns.Count < 2)
            {
                XBracePreview = L("Manual_Msg_XBraceNeedColumns");
                return;
            }

            var leftX = validColumns.Min(c => c.StartX);
            var rightX = validColumns.Max(c => c.StartX);
            if (Math.Abs(leftX - rightX) < ManualWallDefaults.CoordinateTolerance)
            {
                XBracePreview = L("Manual_Msg_XBraceSameX");
                return;
            }

            var top = Height + WallConstants.XBraceTopOffset;
            var bottom = -WallConstants.XBraceBottomOffset;

            XBracePreview =
                L("Manual_Msg_XBraceSummaryColumns", leftX, rightX) + "\n" +
                L("Manual_Msg_XBraceSummaryPoints", leftX, top, bottom, rightX) + "\n" +
                L("Manual_Msg_XBraceSummaryGrooves",
                    WallConstants.XBraceGrooveWidth,
                    WallConstants.XBraceUpperGrooveWidth,
                    WallConstants.XBraceGrooveDepth,
                    WallConstants.XBraceCenterOffset);
        }

        private void RefreshColumnSides()
        {
            foreach (var column in Columns)
            {
                column.SideText = column.StartX < ManualWallDefaults.ColumnEdgeThreshold
                    ? L("Manual_Side_Left")
                    : column.StartX > Length - ManualWallDefaults.ColumnEdgeThreshold
                        ? L("Manual_Side_Right")
                        : L("Manual_Side_Center");
            }
        }

        // ══════════════════════════════════════════════════════
        //  配置转换 / 脏标记
        // ══════════════════════════════════════════════════════

        private ManualWallConfig ToConfig() => new()
        {
            EntityId = CurrentEntityId,
            WallId = WallId?.Trim() ?? string.Empty,
            WallName = WallName?.Trim() ?? string.Empty,
            ProjectName = SelectedProject?.ProjectName ?? string.Empty,
            Floor = Floor,
            Length = (float)Length,
            Height = (float)Height,
            Thickness = (float)Thickness,
            WallType = SelectedWallTypeOption?.Value ?? WallType.XBraceWall,
            IsOutsideWall = IsOutsideWall,
            PositioningHoles = PositioningHoles.Select(h => new ManualPositioningHoleConfig
            {
                X = (float)h.X,
                Y = (float)h.Y
            }).ToList(),
            MepDevices = MepDevices.Select(d => new ManualMepDeviceConfig
            {
                FrontFace = d.FrontFace,
                X = (float)d.X,
                Y = (float)d.Y
            }).ToList(),
            MepCables = MepCables.Select(c => new ManualMepCableConfig
            {
                Points = c.Points.Select(p => new ManualMepCablePointConfig
                {
                    FrontFace = p.FrontFace,
                    X = (float)p.X,
                    Y = (float)p.Y,
                    Type = p.Type ?? string.Empty
                }).ToList()
            }).ToList(),
            Columns = Columns.Select(c => new ManualColumnConfig
            {
                StartX = (float)c.StartX,
                StartZ = (float)c.StartZ,
                EndX = (float)c.EndX,
                EndZ = (float)c.EndZ
            }).ToList(),
            BottomKeyY = (float)BottomKeyY,
            BottomKeyXs = BottomKeyXs.Select(r => (float)r.X).ToList(),
            TopKeyY = (float)TopKeyY,
            TopKeyXs = TopKeyXs.Select(r => (float)r.X).ToList(),
            BracingXs = BracingXs.Select(r => (float)r.X).ToList(),
            RebarGroups = RebarGroups.Select(g => new ManualRebarGroupConfig
            {
                Direction = g.Direction,
                Face = g.Face,
                X1 = (float)g.X1,
                X2 = (float)g.X2,
                FixedZ = (float)g.FixedZ,
                Z1 = (float)g.Z1,
                Z2 = (float)g.Z2,
                FixedX = (float)g.FixedX,
                ArrayDirection = g.ArrayDirection,
                ArraySpacing = (float)g.ArraySpacing,
                ArrayCount = g.ArrayCount
            }).ToList()
        };

        private void MarkDirty()
        {
            if (_isApplyingConfig) return;

            IsDirty = true;
            UpdateXBracePreview();
        }

        /// <summary>订阅行对象的属性变更，使 DataGrid 单元格编辑也能置脏</summary>
        private void HookRows()
        {
            foreach (var row in Columns) row.PropertyChanged += Row_PropertyChanged;
            foreach (var row in BottomKeyXs) row.PropertyChanged += Row_PropertyChanged;
            foreach (var row in TopKeyXs) row.PropertyChanged += Row_PropertyChanged;
            foreach (var row in BracingXs) row.PropertyChanged += Row_PropertyChanged;
            foreach (var row in RebarGroups) row.PropertyChanged += Row_PropertyChanged;
            foreach (var row in PositioningHoles) row.PropertyChanged += Row_PropertyChanged;
            foreach (var row in MepDevices) row.PropertyChanged += Row_PropertyChanged;

            foreach (var cable in MepCables)
            {
                foreach (var point in cable.Points) point.PropertyChanged += Row_PropertyChanged;
            }
        }

        private void Row_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (_isApplyingConfig) return;

            // 勾选行仅用于多选删除，不代表数据变更
            if (e.PropertyName == nameof(SelectableRow.IsSelected))
                return;

            IsDirty = true;

            if (sender is ManualColumnRow)
            {
                RefreshColumnSides();
                UpdateXBracePreview();
            }

            // 同一条电缆的所有节点共用加工面（转换器只读取首节点）
            if (sender is MepCablePointRow changedPoint
                && e.PropertyName == nameof(MepCablePointRow.FrontFace))
            {
                SyncCablePointFace(changedPoint);
            }
        }

        /// <summary>把节点的加工面同步到同一条电缆的其他节点</summary>
        private void SyncCablePointFace(MepCablePointRow changedPoint)
        {
            var cable = MepCables.FirstOrDefault(c => c.Points.Contains(changedPoint));
            if (cable == null) return;

            foreach (var point in cable.Points)
            {
                if (ReferenceEquals(point, changedPoint) || point.FrontFace == changedPoint.FrontFace)
                    continue;

                point.FrontFace = changedPoint.FrontFace;
            }
        }

        /// <summary>表单关键字段变化时置脏并刷新 X-Brace 预览</summary>
        private static readonly HashSet<string> FormPropertyNames = new()
        {
            nameof(WallId), nameof(WallName), nameof(Floor),
            nameof(Length), nameof(Height), nameof(Thickness),
            nameof(SelectedWallTypeOption),
            nameof(BottomKeyY), nameof(TopKeyY),
            nameof(IsOutsideWall),
            nameof(SelectedProject)
        };

        protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);

            if (_isApplyingConfig || e.PropertyName == null)
                return;

            if (FormPropertyNames.Contains(e.PropertyName))
            {
                IsDirty = true;
                UpdateXBracePreview();
                RefreshColumnSides();
            }
        }
    }

    /// <summary>墙体类型下拉选项</summary>
    public sealed record WallTypeOption(WallType Value, string Display);

    /// <summary>通用枚举下拉选项</summary>
    public sealed record EnumOption<T>(T Value, string Display) where T : struct, Enum;

    /// <summary>字符串值下拉选项</summary>
    public sealed record TextOption(string Value, string Display);

    /// <summary>
    /// 墙体来源下拉选项（Value 为 null 表示「全部」）。
    /// Display 延迟读取本地化资源，语言切换后重新打开页面即可生效。
    /// </summary>
    public sealed class SourceOption
    {
        public SourceOption(WallSourceType? value, string displayKey)
        {
            Value = value;
            DisplayKey = displayKey;
        }

        /// <summary>来源值；null 表示不过滤</summary>
        public WallSourceType? Value { get; }

        /// <summary>本地化资源键</summary>
        public string DisplayKey { get; }

        /// <summary>显示文本</summary>
        public string Display => LocalizationService.Instance[DisplayKey];
    }
}
