using System.Windows;
using Station.Wpf.ViewModels;

namespace Station.Wpf.Views
{
    /// <summary>
    /// 新建 / 编辑 OPC 节点弹窗
    /// </summary>
    public partial class OpcNodeEditWindow : Window
    {
        public OpcNodeEditWindow(OpcNodeEditViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
        }
    }
}
