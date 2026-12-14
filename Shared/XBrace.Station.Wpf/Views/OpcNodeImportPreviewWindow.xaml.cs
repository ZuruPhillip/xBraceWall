using System.Windows;
using XBrace.Station.Wpf.ViewModels;

namespace XBrace.Station.Wpf.Views
{
    /// <summary>
    /// Excel 导入预览弹窗
    /// </summary>
    public partial class OpcNodeImportPreviewWindow : Window
    {
        public OpcNodeImportPreviewWindow(OpcNodeImportPreviewViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
        }
    }
}
