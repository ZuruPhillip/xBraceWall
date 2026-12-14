using XBrace.Station.Wpf.ViewModels;
using System.Windows;
using System.Windows.Controls;

namespace XBrace.Station.Wpf.Views
{
    public partial class MainPage : UserControl
    {
        public static readonly DependencyProperty HeaderActionsProperty =
            DependencyProperty.Register(nameof(HeaderActions), typeof(UIElement), typeof(MainPage));

        public UIElement? HeaderActions
        {
            get => (UIElement?)GetValue(HeaderActionsProperty);
            set => SetValue(HeaderActionsProperty, value);
        }

        public MainPage(MainPageViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
        }
    }
}
