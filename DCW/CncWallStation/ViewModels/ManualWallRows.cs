using CommunityToolkit.Mvvm.ComponentModel;
using CncWallStation.Services.ManualWall;

namespace CncWallStation.ViewModels
{
    /// <summary>
    /// 钢柱录入行（只录入 X/Z，Y 由生成器取默认值）
    /// </summary>
    public partial class ManualColumnRow : ObservableObject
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
    public partial class KeyXRow : ObservableObject
    {
        [ObservableProperty]
        private double _x;
    }

    /// <summary>
    /// 一组钢筋的录入行
    /// </summary>
    public partial class RebarGroupRow : ObservableObject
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
}
