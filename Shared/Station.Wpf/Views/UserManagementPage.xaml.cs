using Station.Localization;
using Station.Security;
using Microsoft.Extensions.Logging;
using System.Windows;
using System.Windows.Controls;

namespace Station.Wpf.Views;

public partial class UserManagementPage : Page
{
    private readonly WorkstationAuthorization _authorization;
    private readonly WorkstationAccounts _accounts;
    private readonly WorkstationSession _session;
    private readonly ILogger<UserManagementPage> _logger;
    private bool _busy;

    public UserManagementPage(WorkstationAuthorization authorization, WorkstationAccounts accounts,
        WorkstationSession session, ILogger<UserManagementPage> logger)
    {
        _authorization = authorization;
        _accounts = accounts;
        _session = session;
        _logger = logger;
        InitializeComponent();
        Roles.ItemsSource = Enum.GetValues<WorkstationRole>().Select(role => new RoleOption(role, RoleLabel(role))).ToList();
        SetEditor(null);
        Loaded += Refresh_Click;
    }

    private sealed record RoleOption(WorkstationRole Role, string Label);
    private sealed record UserRow(AccountSummary Account, string RoleLabel);
    private AccountSummary? SelectedAccount => (Users.SelectedItem as UserRow)?.Account;
    private WorkstationRole SelectedRole => (WorkstationRole)(Roles.SelectedValue ?? WorkstationRole.ReadOnly);

    private static string RoleLabel(WorkstationRole role) => LocalizationService.Instance[$"Auth_Role_{role}"];

    private async void Refresh_Click(object sender, RoutedEventArgs e) =>
        await RunAsync(async actor => await RefreshAsync(actor));

    private void New_Click(object sender, RoutedEventArgs e)
    {
        Users.SelectedItem = null;
        SetEditor(null);
        Username.Focus();
    }

    private async void Create_Click(object sender, RoutedEventArgs e) =>
        await RunAsync(async actor =>
        {
            var password = TakePassword();
            await _accounts.CreateAsync(actor, Username.Text, DisplayName.Text, SelectedRole, password);
            await RefreshAsync(actor);
            Status.Text = LocalizationService.Instance["Auth_Saved"];
        });

    private async void Update_Click(object sender, RoutedEventArgs e) =>
        await RunAsync(async actor =>
        {
            if (SelectedAccount is not { } target) return;
            var role = SelectedRole;
            var enabled = Enabled.IsChecked == true;
            await _accounts.UpdateAsync(actor, target.Id, role, enabled);
            if (actor.Id == target.Id && (actor.Role != role || !enabled))
                _session.Invalidate();
            else
                await RefreshAsync(actor);
            Status.Text = LocalizationService.Instance["Auth_Saved"];
        });

    private async void Grant_Click(object sender, RoutedEventArgs e) => await ChangeGrantAsync(SelectedRole);
    private async void Revoke_Click(object sender, RoutedEventArgs e) => await ChangeGrantAsync(null);

    private Task ChangeGrantAsync(WorkstationRole? role) => RunAsync(async actor =>
    {
        if (SelectedAccount is not { } target) return;
        await _accounts.SetStationRoleAsync(actor, target.Id, StationCode.Text.Trim(), role);
        if (actor.Id == target.Id) _session.Invalidate();
        else await RefreshAsync(actor);
        Status.Text = LocalizationService.Instance["Auth_Saved"];
    });

    private async void Reset_Click(object sender, RoutedEventArgs e) =>
        await RunAsync(async actor =>
        {
            if (SelectedAccount is not { } target) return;
            await _accounts.ResetAsync(actor, target.Id, TakePassword());
            if (actor.Id == target.Id) _session.Invalidate();
            Status.Text = LocalizationService.Instance["Auth_Saved"];
        });

    private async Task RefreshAsync(WorkstationIdentity actor)
    {
        Users.ItemsSource = (await _accounts.ListAsync(actor))
            .Select(account => new UserRow(account, RoleLabel(account.Role))).ToList();
        SetEditor(null);
    }

    private void Users_SelectionChanged(object sender, SelectionChangedEventArgs e) => SetEditor(SelectedAccount);

    private void SetEditor(AccountSummary? account)
    {
        Username.Text = account?.Username ?? string.Empty;
        DisplayName.Text = account?.DisplayName ?? string.Empty;
        Roles.SelectedValue = account?.Role ?? WorkstationRole.ReadOnly;
        Enabled.IsChecked = account?.Enabled ?? true;
        Password.Clear();
        Username.IsReadOnly = DisplayName.IsReadOnly = account != null;
        Enabled.IsEnabled = Update.IsEnabled = Reset.IsEnabled = account != null;
        Create.IsEnabled = account == null;
    }

    private string TakePassword()
    {
        var password = Password.Password;
        Password.Clear();
        return password;
    }

    private async Task RunAsync(Func<WorkstationIdentity, Task> operation)
    {
        if (_busy) return;
        _busy = true;
        Editor.IsEnabled = Users.IsEnabled = false;
        Status.Text = string.Empty;
        try
        {
            await operation(await _authorization.RequireAsync(Permission.ManageUsers));
        }
        catch (AccountInputException ex)
        {
            Status.Text = LocalizationService.Instance[ex.Message];
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Workstation account operation failed");
            Status.Text = LocalizationService.Instance["Auth_ServiceUnavailable"];
        }
        finally
        {
            _busy = false;
            Editor.IsEnabled = Users.IsEnabled = true;
        }
    }
}
