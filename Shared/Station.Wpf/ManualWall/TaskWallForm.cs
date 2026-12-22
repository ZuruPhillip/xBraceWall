using Station.Localization;
using BimWallData.Coordinates;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using ProductionManager.ManualWall;
using ProductionManager.ManualWall.Versions;
using ProductionManager.Services;
using Newtonsoft.Json.Linq;

namespace Station.Wpf.ManualWall
{
    public partial class TaskWallForm : ObservableObject
    {
        [ObservableProperty] private string _project = string.Empty;
        [ObservableProperty] private string[] _projects = [];
        public bool IsCreating { get; }
        public bool IsEditing => !IsCreating;
        public bool IsPendingEdit => pendingWall != null;
        public bool CanEditBasicInfo => IsCreating || IsPendingEdit;
        private readonly PendingWallDocument? pendingWall;
        private readonly ManualWallConfig? importedConfig;

        public TaskWallForm()
        {
            IsCreating = true;
            editor = new BimWallEditorV000();
            source = string.Empty;
            ApplyConfig(new ManualWallConfig
            {
                WallId = $"MAN-{DateTime.Now:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..6]}",
                Thickness = 200, WallType = WallType.AacWall
            });
            ApplyCapabilities(editor.Capabilities);
        }
        private bool _isApplyingConfig;
        private readonly IBimWallEditor editor;
        private readonly string source;
        private readonly JObject? initialForm;
        public TaskWallForm(IBimWallEditor editor, string source, string? project = null, PendingWallDocument? pendingWall = null)
        {
            this.editor = editor;
            this.source = source;
            this.pendingWall = pendingWall;
            var originalConfig = editor.Read(source);
            if (pendingWall != null)
            {
                originalConfig.WallId = pendingWall.WallCode;
                originalConfig.WallName = pendingWall.WallName;
                originalConfig.Floor = pendingWall.Floor;
                importedConfig = originalConfig;
            }
            originalSnapshot = originalConfig;
            drawingSnapshot = converter.ToDrawing(originalConfig);
            ApplyConfig(drawingSnapshot);
            if(project != null) Project = project;
            IsDirty = false;
            ApplyCapabilities(editor.Capabilities);
            initialForm = JObject.Parse(editor.Write(source, ToConfig()));
            RefreshPreviewCore();
        }

        private readonly ManualWallCoordinateConverter converter = new();
        private ManualWallConfig originalSnapshot = new();
        private ManualWallConfig drawingSnapshot = new();
        private float minX, minZ;
        public CoordinateSystem Mode { get; private set; } = CoordinateSystem.Drawing;
        public IWallCoordinatePreview? PreviewService { get; set; }
        public bool IsOriginal => !IsDrawing;
        public void RefreshMode()
        {
            OnPropertyChanged(nameof(IsOriginal));
            OnPropertyChanged(nameof(IsDrawing));
        }
        public bool IsDrawing => Mode == CoordinateSystem.Drawing;

        public void SwitchMode(CoordinateSystem target)
        {
            if (Mode == target) return;
            var dirty = IsDirty;
            if (IsDrawing)
            {
                originalSnapshot = ToConfig();
                drawingSnapshot = ReadForm();
            }
            else
            {
                var original = ReadForm();
                drawingSnapshot = RestoreUnchanged(original, originalSnapshot, converter.ToDrawing(original), drawingSnapshot);
                originalSnapshot = original;
            }
            Mode = target;
            ApplyConfig(IsDrawing ? drawingSnapshot : originalSnapshot);
            IsDirty = dirty;
            OnPropertyChanged(nameof(Mode));
            RefreshMode();
        }

        // Recover exact original floats for unchanged coordinates, even after many mode switches.
        private ManualWallConfig RestoreUnchanged(ManualWallConfig current, ManualWallConfig previous,
            ManualWallConfig converted, ManualWallConfig exact)
        {
            if (current.Bounds != previous.Bounds) return converted;
            var result = JObject.FromObject(exact);
            ApplyChanges(result, JObject.FromObject(IsDrawing ? converter.ToOriginal(previous) : converter.ToDrawing(previous)),
                JObject.FromObject(converted));
            return result.ToObject<ManualWallConfig>()!;
        }

        partial void OnLengthChanged(double oldValue, double newValue) => ResizeDrawing((float)oldValue, (float)Height);
        partial void OnHeightChanged(double oldValue, double newValue) => ResizeDrawing((float)Length, (float)oldValue);

        private void ResizeDrawing(float oldLength, float oldHeight)
        {
            if (_isApplyingConfig || !IsPendingEdit || !IsDrawing) return;
            if (!float.IsFinite((float)Length) || !float.IsFinite((float)Height)) return;
            // Keep the BIM positions fixed and recalculate the displayed coordinates around the new centre.
            var previous = ReadForm();
            previous.Length = float.IsFinite(oldLength) ? oldLength : drawingSnapshot.Length;
            previous.Height = float.IsFinite(oldHeight) ? oldHeight : drawingSnapshot.Height;
            var edited = RestoreUnchanged(previous, drawingSnapshot, converter.ToOriginal(previous), originalSnapshot);
            edited.Length = (float)Length;
            edited.Height = (float)Height;
            originalSnapshot = JObject.FromObject(originalSnapshot).ToObject<ManualWallConfig>()!;
            originalSnapshot.Length = edited.Length;
            originalSnapshot.Height = edited.Height;
            drawingSnapshot = converter.ToDrawing(originalSnapshot);
            ApplyConfig(converter.ToDrawing(edited));
        }

        internal ManualWallConfig ToConfig()
        {
            var input = ReadForm();
            if (!IsDrawing) return input;
            var result = RestoreUnchanged(input, drawingSnapshot, converter.ToOriginal(input), originalSnapshot);
            if (editor.Version == "0.0.2" && result.MepDevices.Any(d => d.FrontFace != (d.Y >= result.Thickness / 2)))
                throw new InvalidOperationException(L("Coord_RearLocked"));
            if (!JToken.DeepEquals(ManualWallCoordinateConverter.RearFeatures(originalSnapshot),
                                   ManualWallCoordinateConverter.RearFeatures(result))
                || !JToken.DeepEquals(ManualWallCoordinateConverter.RearFeatures(input),
                                      ManualWallCoordinateConverter.RearFeatures(drawingSnapshot)))
                throw new InvalidOperationException(L("Coord_RearLocked"));
            return result;
        }

        public string Build()
        {
            if (IsCreating) return ProductionManager.Services.ManualWallCreationService.Preview(ToConfig());
            // Apply only the fields changed by this form; adapters can normalize untouched legacy fields.
            var original = JObject.Parse(source);
            if (initialForm == null) return source;
            var baseline = initialForm;
            var config = ToConfig();
            if (IsPendingEdit && (!float.IsFinite(config.Length) || !float.IsFinite(config.Height) || !float.IsFinite(config.Thickness)
                || config.Length <= 0 || config.Height <= 0 || config.Floor < 1 || config.WallName.Length > 256))
                throw new InvalidOperationException(L("Manual_CreateInvalid"));
            var errors = importedConfig == null ? editor.Validate(config)
                : ManualWallValidator.Validate(config, editor.Capabilities, importedConfig);
            if (IsDirty && errors.Count > 0) throw new InvalidOperationException(string.Join(" · ", errors));
            var edited = JObject.Parse(editor.Write(source,config));
            ApplyChanges(original, baseline, edited);
            if (pendingWall != null)
            {
                pendingWall.WriteBasicInfo(original, config.WallName, config.Floor);
                if (importedConfig!.Length != config.Length || importedConfig.Height != config.Height)
                {
                    // The generic adapters rebuild four corners. Keep the imported order, closing
                    // vertex, collinear points and any extra attributes of this rectangular outline.
                    var contour = (JArray)JObject.Parse(source)["aacWallElevation"]!["contour"]!;
                    foreach (var point in contour.Cast<JObject>())
                    {
                        if (config.Length != importedConfig.Length)
                            point["x"] = config.MinX + (point.Value<double>("x") - config.MinX) * config.Length / importedConfig.Length;
                        if (config.Height != importedConfig.Height)
                            point["y"] = config.MinZ + (point.Value<double>("y") - config.MinZ) * config.Height / importedConfig.Height;
                    }
                    original["aacWallElevation"]!["contour"] = contour;
                }
                if (importedConfig.Length != config.Length || importedConfig.Height != config.Height || importedConfig.Thickness != config.Thickness)
                    original["aacSlices"] = new JArray();
            }
            return original.ToString();
        }

        // Patch edited leaves only. Adapters may normalize untouched fields, including cable IDs.
        private static void ApplyChanges(JObject original, JObject baseline, JObject edited)
        {
            foreach (var key in baseline.Properties().Select(p => p.Name).Union(edited.Properties().Select(p => p.Name)))
            {
                if (JToken.DeepEquals(baseline[key], edited[key])) continue;
                if (original[key] is JObject source && baseline[key] is JObject before && edited[key] is JObject after)
                    ApplyChanges(source, before, after);
                else if (original[key] is JArray items && baseline[key] is JArray old && edited[key] is JArray changes
                    && items.Count == old.Count && old.Count == changes.Count)
                {
                    for (int i = 0; i < items.Count; i++)
                    {
                        if (JToken.DeepEquals(old[i], changes[i])) continue;
                        if (items[i] is JObject obj && old[i] is JObject a && changes[i] is JObject b)
                            ApplyChanges(obj, a, b);
                        else items[i] = changes[i].DeepClone();
                    }
                }
                else if (edited[key] is {} value) original[key] = value.DeepClone();
                else original.Remove(key);
            }
        }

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
                minX = config.MinX; minZ = config.MinZ;
                CurrentEntityId = config.EntityId;
                WallId = config.WallId;
                WallName = config.WallName;
                Floor = config.Floor <= 0 ? 1 : config.Floor;
                Length = config.Length;
                Height = config.Height;
                Thickness = config.Thickness;

                SelectedWallTypeOption = WallTypeOptions.FirstOrDefault(o => o.Value == config.WallType)
                                         ?? WallTypeOptions[0];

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
                StartX = Columns.Count == 0 ? minX : minX + (float)Length,
                StartZ = minZ,
                EndX = Columns.Count == 0 ? minX : minX + (float)Length,
                EndZ = minZ + Height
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
        [RelayCommand]
        private void RefreshPreview() => RefreshPreviewCore();
        private void RefreshPreviewCore()
        {
            try { JsonPreview=Build(); } catch(Exception ex) { JsonPreview=ex.Message; }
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
                column.SideText = column.StartX < minX + ManualWallDefaults.ColumnEdgeThreshold
                    ? L("Manual_Side_Left")
                    : column.StartX > minX + Length - ManualWallDefaults.ColumnEdgeThreshold
                        ? L("Manual_Side_Right")
                        : L("Manual_Side_Center");
            }
        }

        // ══════════════════════════════════════════════════════
        //  配置转换 / 脏标记
        // ══════════════════════════════════════════════════════

        private ManualWallConfig ReadForm() => new()
        {
            MinX = minX, MinZ = minZ,
            EntityId = CurrentEntityId,
            ProjectName = Project,
            WallId = WallId?.Trim() ?? string.Empty,
            WallName = WallName?.Trim() ?? string.Empty,
            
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
            RefreshPreviewCore();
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
            RefreshPreviewCore();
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
            nameof(Project)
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
                RefreshPreviewCore();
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
