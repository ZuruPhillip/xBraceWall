using CncStation.ViewModels;

namespace CncStation.Views
{
    public partial class ExceptionDetailWindow : System.Windows.Window
    {
        public ExceptionDetailWindow(ExceptionDetailViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
        }
    }
}
