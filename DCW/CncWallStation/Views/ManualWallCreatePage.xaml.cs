using System.Windows.Controls;
using CncWallStation.ViewModels;

namespace CncWallStation.Views;

/// <summary>
/// 「手动创建」页面 Code-behind
/// </summary>
public partial class ManualWallCreatePage : Page
{
    private ManualWallCreateViewModel ViewModel => (ManualWallCreateViewModel)DataContext;

    public ManualWallCreatePage(ManualWallCreateViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
    }
}
