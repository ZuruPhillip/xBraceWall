using CommunityToolkit.Mvvm.ComponentModel;
using CncWallStation.Services.ManualWall;
using System.Collections.ObjectModel;

namespace CncWallStation.ViewModels
{
    /// <summary>
    /// 可勾选行的基类（表格复选框 + 多选删除）
    /// </summary>
    public partial class SelectableRow : ObservableObject
    {
        /// <summary>是否勾选（用于多选删除）</summary>
        [ObservableProperty]
        private bool _isSelected;
    }

    /// <summary>
    /// 钢柱录入行（只录入 X/Z，Y 由生成器取默认值）
    /// </summary>
    public partial class ManualColumnRow : SelectableRow
    {
        [ObservableProperty]
        private double _startX;

        [ObservableProperty]
        private double _startZ;

        [ObservableProperty]
        private double _endX;

        [ObservableProperty]
        private double _endZ;

        /// <summary>左右侧显示（由 X 自动判定，只读展示）</summary>
        [ObservableProperty]
        private string _sideText = "-";

        /// <summary>防止起点/终点 X 联动时递归</summary>
        private bool _isSyncingX;

        /// <summary>中心线竖直，起点与终点 X 始终一致</summary>
        partial void OnStartXChanged(double value)
        {
            if (_isSyncingX) return;

            _isSyncingX = true;
            EndX = value;
            _isSyncingX = false;
        }

        /// <summary>中心线竖直，终点与起点 X 始终一致</summary>
        partial void OnEndXChanged(double value)
        {
            if (_isSyncingX) return;

            _isSyncingX = true;
            StartX = value;
            _isSyncingX = false;
        }
    }

    /// <summary>
    /// BendingKey / 斜撑的单个 X 坐标行
    /// </summary>
    public partial class KeyXRow : SelectableRow
    {
        [ObservableProperty]
        private double _x;
    }

    /// <summary>
    /// 一组钢筋的录入行
    /// </summary>
    public partial class RebarGroupRow : SelectableRow
    {
        /// <summary>钢筋方向（横向/纵向）</summary>
        [ObservableProperty]
        private RebarDirection _direction = RebarDirection.Horizontal;

        /// <summary>加工面（顶面/底面）</summary>
        [ObservableProperty]
        private RebarFace _face = RebarFace.Top;

        /// <summary>横向钢筋起点 X</summary>
        [ObservableProperty]
        private double _x1;

        /// <summary>横向钢筋终点 X</summary>
        [ObservableProperty]
        private double _x2;

        /// <summary>横向钢筋所在高度 Z</summary>
        [ObservableProperty]
        private double _fixedZ;

        /// <summary>纵向钢筋起点 Z</summary>
        [ObservableProperty]
        private double _z1;

        /// <summary>纵向钢筋终点 Z</summary>
        [ObservableProperty]
        private double _z2;

        /// <summary>纵向钢筋所在位置 X</summary>
        [ObservableProperty]
        private double _fixedX;

        /// <summary>阵列方向</summary>
        [ObservableProperty]
        private RebarArrayDirection _arrayDirection = RebarArrayDirection.None;

        /// <summary>阵列间距（mm）</summary>
        [ObservableProperty]
        private double _arraySpacing;

        /// <summary>阵列数量</summary>
        [ObservableProperty]
        private int _arrayCount = 1;

        /// <summary>横向钢筋是否可编辑（纵向时 X 输入区禁用）</summary>
        public bool IsHorizontal => Direction == RebarDirection.Horizontal;

        /// <summary>纵向钢筋是否可编辑</summary>
        public bool IsVertical => Direction == RebarDirection.Vertical;

        partial void OnDirectionChanged(RebarDirection value)
        {
            OnPropertyChanged(nameof(IsHorizontal));
            OnPropertyChanged(nameof(IsVertical));
        }
    }

    /// <summary>
    /// 单个定位孔的录入行（X/Y，Z 固定写 0）
    /// </summary>
    public partial class PositioningHoleRow : SelectableRow
    {
        /// <summary>X 坐标（沿墙长）</summary>
        [ObservableProperty]
        private double _x;

        /// <summary>Y 坐标（沿墙厚方向）</summary>
        [ObservableProperty]
        private double _y;
    }

    /// <summary>
    /// MEP 设备录入行（PN 固定取默认值，不在界面维护）
    /// </summary>
    public partial class MepDeviceRow : SelectableRow
    {
        /// <summary>加工面：true=正面（Top），false=背面（Bottom）</summary>
        [ObservableProperty]
        private bool _frontFace = true;

        /// <summary>X 坐标（沿墙长）</summary>
        [ObservableProperty]
        private double _x;

        /// <summary>Y 坐标（沿墙高）</summary>
        [ObservableProperty]
        private double _y;
    }

    /// <summary>
    /// MEP 电缆路径节点录入行
    /// </summary>
    public partial class MepCablePointRow : SelectableRow
    {
        /// <summary>加工面：true=正面（Top），false=背面（Bottom）</summary>
        [ObservableProperty]
        private bool _frontFace = true;

        /// <summary>X 坐标（沿墙长）</summary>
        [ObservableProperty]
        private double _x;

        /// <summary>Y 坐标（沿墙高）</summary>
        [ObservableProperty]
        private double _y;

        /// <summary>节点类型（空=普通，corner/waffleBox/device/piercing）</summary>
        [ObservableProperty]
        private string _type = ManualWallDefaults.MepPointTypeNormal;
    }

    /// <summary>
    /// 一条 MEP 电缆的录入行（PN 固定取默认值，不在界面维护）
    /// </summary>
    public partial class MepCableRow : SelectableRow
    {
        /// <summary>路径节点（至少 2 个）</summary>
        public ObservableCollection<MepCablePointRow> Points { get; } = new();
    }
}
