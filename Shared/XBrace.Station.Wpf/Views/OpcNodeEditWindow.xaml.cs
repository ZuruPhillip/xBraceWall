using System.Windows;
using XBrace.Station.Wpf.ViewModels;

namespace XBrace.Station.Wpf.Views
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
