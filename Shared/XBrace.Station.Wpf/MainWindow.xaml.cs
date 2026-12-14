using XBrace.Station.Localization;
using XBrace.Station.Security;
using XBrace.Station.Wpf.ViewModels;
using XBrace.Station.Wpf.Views;
using SideMenuItem = HandyControl.Controls.SideMenuItem;
using System.Globalization;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Data;

namespace XBrace.Station.Wpf;

public partial class MainWindow : Window
{
    private readonly WorkstationSession _session;
    public bool ReturnToLogin { get; private set; }

    public MainWindow(MainViewModel mainViewModel, MainPage mainPage, WorkstationSession session)
    {
        _session = session;
        InitializeComponent();
        AccountMenu.PlacementTarget = AccountTrigger;
        AccountMenu.CustomPopupPlacementCallback = PlaceAccountMenu;
        AccountMenu.SetBinding(Popup.IsOpenProperty, new Binding(nameof(ToggleButton.IsChecked))
        {
            Source = AccountTrigger,
            Mode = BindingMode.TwoWay
        });
        DataContext = mainViewModel;
        WindowLayout.Children.Remove(AccountMenuPanel);
        mainPage.HeaderActions = AccountMenuPanel;
        MainPageHost.Content = mainPage;

        foreach (var page in mainViewModel.Pages)
        {
            var menu = new SideMenuItem { Command = mainViewModel.NavigateCommand, CommandParameter = page.Key };
            menu.SetBinding(SideMenuItem.HeaderProperty, Localized(page.MenuKey));
            NavigationMenu.Items.Add(menu);
        }

        if (_session.Current is { } user)
        {
            var name = string.IsNullOrWhiteSpace(user.DisplayName) ? user.Username : user.DisplayName.Trim();
            AccountInitial.Text = StringInfo.GetNextTextElement(name).ToUpperInvariant();
            MenuAccountInitial.Text = AccountInitial.Text;
            CurrentAccount.Text = name;
            CurrentAccount.ToolTip = $"{name} ({user.Username})";
            CurrentRole.SetBinding(System.Windows.Controls.TextBlock.TextProperty, Localized($"Auth_Role_{user.Role}"));
        }

        _session.Invalidated += OnSessionInvalidated;
        Closed += (_, _) => _session.Invalidated -= OnSessionInvalidated;
        mainViewModel.Initialize();
    }

    private static Binding Localized(string key) => new($"[{key}]") { Source = LocalizationService.Instance };

    private CustomPopupPlacement[] PlaceAccountMenu(Size popupSize, Size targetSize, Point offset)
    {
        // WPF supplies the custom placement bounds in device pixels, excluding the card's shadow margin.
        var dpi = VisualTreeHelper.GetDpi(AccountTrigger);
        var margin = AccountMenuCard.Margin;
        var rightAligned = targetSize.Width - popupSize.Width - margin.Left * dpi.DpiScaleX;
        var above = -popupSize.Height - (margin.Top + margin.Bottom) * dpi.DpiScaleY;
        return
        [
            new(new Point(rightAligned, targetSize.Height), PopupPrimaryAxis.Horizontal),
            new(new Point(rightAligned, above), PopupPrimaryAxis.Horizontal)
        ];
    }

    private void AccountMenu_Opened(object? sender, EventArgs e)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (AccountMenu.IsOpen) AccountSignOut.Focus();
        }, DispatcherPriority.Input);
    }

    private void AccountMenu_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        AccountTrigger.IsChecked = false;
        AccountTrigger.Focus();
    }

    private void SignOut_Click(object sender, RoutedEventArgs e)
    {
        AccountTrigger.IsChecked = false;
        _session.End();
        ReturnToLogin = true;
        Close();
    }

    private void OnSessionInvalidated(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(() =>
        {
            if (!IsLoaded) return;
            ReturnToLogin = true;
            Close();
        });
}
