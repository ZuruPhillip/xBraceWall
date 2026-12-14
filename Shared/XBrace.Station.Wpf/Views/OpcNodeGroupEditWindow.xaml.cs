using System.Windows;
using XBrace.Station.Wpf.ViewModels;

namespace XBrace.Station.Wpf.Views
{
    /// <summary>
    /// 新建 / 重命名 OPC 节点分组弹窗
    /// </summary>
    public partial class OpcNodeGroupEditWindow : Window
    {
        public OpcNodeGroupEditWindow(OpcNodeGroupEditViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
        }
    }
}
