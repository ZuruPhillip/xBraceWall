using System.Windows.Controls;
using CncStation.ViewModels;

namespace CncStation.Views;

public partial class JsonEditPage : Page
{
    public JsonEditPage(JsonEditPageViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
    }
}
