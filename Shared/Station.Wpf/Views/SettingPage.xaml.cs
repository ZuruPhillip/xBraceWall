using System.Windows.Controls;
using System.Windows.Input;
using Station.Wpf.ViewModels;

namespace Station.Wpf.Views;

public partial class SettingPage : Page
{
    private readonly SettingPageViewModel _viewModel;

    public SettingPage(SettingPageViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;

        Loaded += OnPageLoaded;
    }

    private readonly HashSet<ValidationError> _inputErrors = new();

    private void OnOpcValidationError(object sender, ValidationErrorEventArgs e)
    {
        if (e.Action == ValidationErrorEventAction.Added) _inputErrors.Add(e.Error);
        else _inputErrors.Remove(e.Error);
        SaveOpcSettings.IsEnabled = _inputErrors.Count == 0;
    }

    private void OnPageLoaded(object sender, System.Windows.RoutedEventArgs e)
    {
        _viewModel.LoadConfig();
    }

    private void OnChineseClicked(object sender, MouseButtonEventArgs e)
    {
        _viewModel.SwitchToChineseCommand.Execute(null);
    }

    private void OnEnglishClicked(object sender, MouseButtonEventArgs e)
    {
        _viewModel.SwitchToEnglishCommand.Execute(null);
    }
}
