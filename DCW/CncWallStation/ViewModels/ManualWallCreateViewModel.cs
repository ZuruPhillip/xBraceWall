using CncWallStation.Consts;
using CncWallStation.Models;
using CncWallStation.Models.Dtos;
using CncWallStation.Models.Enums;
using CncWallStation.Services;
using CncWallStation.Services.Application;
using CncWallStation.Services.ManualWall;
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
        private readonly ILogger<ManualWallCreateViewModel> _logger;

        /// <summary>加载选中记录时抑制脏标记与二次加载</summary>
        private bool _isApplyingConfig;

        public ManualWallCreateViewModel(
            IManualWallAppService manualWallAppService,
            ILogger<ManualWallCreateViewModel> logger)
        {
            _manualWallAppService = manualWallAppService;
            _logger = logger;

            _ = InitializeAsync();
        }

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
            new(RebarDirection.Horizontal, "横向"),
            new(RebarDirection.Vertical, "纵向")
        };

        public IReadOnlyList<EnumOption<RebarFace>> RebarFaceOptions { get; } = new List<EnumOption<RebarFace>>
        {
            new(RebarFace.Top, "顶面"),
            new(RebarFace.Bottom, "底面")
        };

        public IReadOnlyList<EnumOption<RebarArrayDirection>> RebarArrayDirectionOptions { get; } = new List<EnumOption<RebarArrayDirection>>
        {
            new(RebarArrayDirection.None, "不阵列"),
            new(RebarArrayDirection.X, "沿 X"),
            new(RebarArrayDirection.Z, "沿 Z")
        };

        /// <summary>MEP 电缆节点类型下拉选项（与转换器识别的 type 取值一致）</summary>
        public IReadOnlyList<TextOption> MepPointTypeOptions { get; } = new List<TextOption>
        {
            new(ManualWallDefaults.MepPointTypeNormal, "普通"),
            new(ManualWallDefaults.MepPointTypeCorner, "拐角"),
            new(ManualWallDefaults.MepPointTypeWaffleBox, "华夫盒"),
            new(ManualWallDefaults.MepPointTypeDevice, "设备"),
            new(ManualWallDefaults.MepPointTypePiercing, "穿出")
        };

        // ══════════════════════════════════════════════════════
        //  列表 / 查询状态
        // ══════════════════════════════════════════════════════

        [ObservableProperty]
        private ObservableCollection<WallListItem> _wallItems = new();

        [ObservableProperty]
        private ObservableCollection<ProjectDto> _projects = new();

        [ObservableProperty]
        private ProjectDto? _selectedProject;

        [ObservableProperty]
        private WallListItem? _selectedWall;

        [ObservableProperty]
        private string _searchKeyword = string.Empty;

        [ObservableProperty]
        private bool _isBusy;

        [ObservableProperty]
        private string _statusMessage = "就绪";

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
            SelectedWallTypeOption ??= WallTypeOptions[0];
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

                if (SelectedProject == null || !Projects.Any(p => p.Id == SelectedProject.Id))
                    SelectedProject = Projects.FirstOrDefault();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "加载项目列表失败");
                ErrorSummary = $"加载项目列表失败：{ex.Message}";
            }
        }

        [RelayCommand]
        private async Task LoadWallsAsync()
        {
            try
            {
                IsBusy = true;

                var result = await _manualWallAppService.QueryManualWallsAsync(
                    SearchKeyword, null, CurrentPage, PageSize);

                TotalItems = (int)result.TotalCount;
                TotalPages = TotalItems > 0 ? (int)Math.Ceiling((double)TotalItems / PageSize) : 0;

                WallItems = new ObservableCollection<WallListItem>(result.Items.Select(MapToListItem));

                if (TotalPages > 0 && CurrentPage > TotalPages)
                    CurrentPage = TotalPages;

                StatusMessage = $"共 {TotalItems} 面手动墙体";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "查询手动墙体失败");
                ErrorSummary = $"查询失败：{ex.Message}";
            }
            finally
            {
                IsBusy = false;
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
            if (_isApplyingConfig || value == null)
                return;

            _ = LoadSelectedWallAsync(value);
        }

        private async Task LoadSelectedWallAsync(WallListItem item)
        {
            try
            {
                IsBusy = true;

                var config = await _manualWallAppService.LoadConfigAsync(item.Id);
                if (config == null)
                {
                    StatusMessage = $"未找到墙体 \"{item.WallId}\" 的 BimJson 数据";
                    return;
                }

                ApplyConfig(config);
                StatusMessage = $"已加载墙体 \"{item.WallId}\"";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "加载手动墙体失败: WallId={WallId}", item.WallId);
                ErrorSummary = $"加载失败：{ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private void NewWall()
        {
            ApplyConfig(new ManualWallConfig
            {
                ProjectName = Projects.FirstOrDefault()?.ProjectName ?? string.Empty,
                Floor = 1,
                WallType = WallType.XBraceWall
            });

            WallId = $"MANUAL-{DateTime.Now:yyyyMMddHHmmss}";
            SelectedWall = null;
            StatusMessage = "新建墙体";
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
                    var project = Projects.FirstOrDefault(p => p.ProjectName == config.ProjectName);
                    if (project != null)
                        SelectedProject = project;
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
            var errors = BimWallJsonBuilder.Validate(config);
            if (errors.Count > 0)
            {
                ErrorSummary = string.Join("；", errors);
                StatusMessage = "保存失败：数据校验未通过";
                MessageBox.Show(ErrorSummary, "校验未通过", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                IsBusy = true;
                ErrorSummary = string.Empty;

                var result = await _manualWallAppService.SaveAsync(config);
                if (!result.Success)
                {
                    ErrorSummary = result.Message;
                    StatusMessage = "保存失败";
                    MessageBox.Show(result.Message, "保存失败", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                CurrentEntityId = result.EntityId;
                OnPropertyChanged(nameof(IsEditing));
                IsDirty = false;
                StatusMessage = result.Message;

                await LoadWallsAsync();
                RefreshPreviewCore();

                if (!convertAfterSave)
                    return;

                var pipeline = await _manualWallAppService.ConvertAsync(result.EntityId);
                if (pipeline.FinalStage == PipelineStage.Ready)
                {
                    StatusMessage = $"{result.Message}，Bim→Mom 转换成功";
                }
                else
                {
                    var detail = pipeline.Errors.Count > 0
                        ? string.Join("；", pipeline.Errors.Select(e => e.ErrorMessage))
                        : pipeline.FinalStage.ToDisplayText();
                    StatusMessage = $"{result.Message}，转换未通过（{pipeline.FinalStage.ToDisplayText()}）";
                    ErrorSummary = detail;
                    MessageBox.Show(detail, "转换未通过", MessageBoxButton.OK, MessageBoxImage.Warning);
                }

                await LoadWallsAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "保存手动墙体异常");
                ErrorSummary = $"保存异常：{ex.Message}";
                MessageBox.Show(ErrorSummary, "保存异常", MessageBoxButton.OK, MessageBoxImage.Error);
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
                MessageBox.Show("请先在左侧选择要删除的手动墙体", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var confirm = MessageBox.Show(
                $"确认删除墙体 \"{WallId}\" ？\n\n（软删除，可在墙体清单中恢复）",
                "确认删除", MessageBoxButton.YesNo, MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.Yes)
                return;

            try
            {
                IsBusy = true;

                var success = await _manualWallAppService.DeleteAsync(CurrentEntityId);
                if (!success)
                {
                    MessageBox.Show("删除失败，请查看日志", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                StatusMessage = $"墙体 \"{WallId}\" 已删除";
                NewWall();
                await LoadWallsAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "删除手动墙体异常");
                MessageBox.Show($"删除异常：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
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
                JsonPreview = _manualWallAppService.BuildPreview(ToConfig());
            }
            catch (Exception ex)
            {
                JsonPreview = $"// 生成失败：{ex.Message}";
            }
        }

        private void UpdateXBracePreview()
        {
            if (SelectedWallTypeOption?.Value != WallType.XBraceWall)
            {
                XBracePreview = "当前墙体类型不生成 X-Brace 槽。";
                return;
            }

            var validColumns = Columns.Where(c => c != null).ToList();
            if (validColumns.Count < 2)
            {
                XBracePreview = "至少需要 2 根钢柱才能生成 X-Brace 槽。";
                return;
            }

            var leftX = validColumns.Min(c => c.StartX);
            var rightX = validColumns.Max(c => c.StartX);
            if (Math.Abs(leftX - rightX) < ManualWallDefaults.CoordinateTolerance)
            {
                XBracePreview = "钢柱中心 X 全部相同，无法定位左右端点。";
                return;
            }

            var top = Height + WallConstants.XBraceTopOffset;
            var bottom = -WallConstants.XBraceBottomOffset;

            XBracePreview =
                $"左柱 X = {leftX:F1}，右柱 X = {rightX:F1}\n" +
                $"端点：( {leftX:F1}, {top:F1} ) / ( {leftX:F1}, {bottom:F1} ) / " +
                $"( {rightX:F1}, {top:F1} ) / ( {rightX:F1}, {bottom:F1} )\n" +
                $"槽宽：下段 {WallConstants.XBraceGrooveWidth} / 上段 {WallConstants.XBraceUpperGrooveWidth}，" +
                $"槽深 {WallConstants.XBraceGrooveDepth}，交点偏移 {WallConstants.XBraceCenterOffset}";
        }

        private void RefreshColumnSides()
        {
            foreach (var column in Columns)
            {
                column.SideText = column.StartX < ManualWallDefaults.ColumnEdgeThreshold
                    ? "左"
                    : column.StartX > Length - ManualWallDefaults.ColumnEdgeThreshold
                        ? "右"
                        : "中";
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
}
