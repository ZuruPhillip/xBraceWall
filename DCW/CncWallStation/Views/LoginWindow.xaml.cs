using CncWallStation.Localization;
using CncWallStation.Security;
using Microsoft.Extensions.Logging;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace CncWallStation.Views;

public partial class LoginWindow : Window
{
    private readonly WorkstationAccounts _accounts;
    private readonly ILogger<LoginWindow> _logger;
    private WorkstationIdentity? _pending;
    private bool _bootstrap;
    private bool _closed;
    private string? _errorKey;

    private static readonly string RememberedUsernamePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CncWallStation", "remembered_username.txt");

    internal WorkstationIdentity? Identity { get; private set; }

    public LoginWindow(WorkstationAccounts accounts, ILogger<LoginWindow> logger)
    {
        _accounts = accounts;
        _logger = logger;
        InitializeComponent();
        LanguagePicker.SelectedValue = LocalizationService.Instance.CurrentLanguage;
        Loaded += (_, _) =>
        {
            if (!_bootstrap && TryReadRememberedUsername() is { } remembered)
            {
                Username.Text = remembered;
                RememberUsername.IsChecked = true;
                Password.Focus();
            }
            else
            {
                Username.Focus();
            }
        };
        KeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape && ConfirmationPanel.Visibility != Visibility.Visible)
            {
                args.Handled = true;
                Close();
            }
        };
        Closed += (_, _) => _closed = true;
    }

    internal void EnableBootstrap()
    {
        _bootstrap = true;
        ShowPasswordForm("Auth_Bootstrap");
    }

    private void ShowPasswordForm(string headingKey)
    {
        SetLocalizedText(this, TitleProperty, headingKey);
        SetLocalizedText(Heading, TextBlock.TextProperty, headingKey);
        SetLocalizedText(Subtitle, TextBlock.TextProperty,
            _bootstrap ? "Auth_BootstrapSubtitle" : "Auth_ChangePasswordSubtitle");
        SetLocalizedText(Submit, ContentControl.ContentProperty, "Auth_Save");
        SetLocalizedText(PasswordLabel, ContentControl.ContentProperty,
            _bootstrap ? "Auth_TemporaryPassword" : "Auth_NewPassword");
        ConfirmationPanel.Visibility = Visibility.Visible;
        CancelPasswordForm.Visibility = Visibility.Visible;
        if (_bootstrap) RememberUsername.Visibility = Visibility.Collapsed;
    }

    private static void SetLocalizedText(DependencyObject target, DependencyProperty property, string key) =>
        BindingOperations.SetBinding(target, property,
            new Binding($"[{key}]") { Source = LocalizationService.Instance, Mode = BindingMode.OneWay });

    private void LanguagePicker_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (LanguagePicker.SelectedValue is string culture)
        {
            LocalizationService.Instance.SetCulture(culture);
            SetError(_errorKey);
        }
    }

    private void PasswordInput_Changed(object sender, RoutedEventArgs e) => UpdatePasswordHint();

    private string CurrentPassword => RevealPassword.IsChecked == true ? VisiblePassword.Text : Password.Password;

    private void UpdatePasswordHint()
    {
        if (PasswordHint != null && RevealPassword != null && VisiblePassword != null && Password != null)
            PasswordHint.Visibility = CurrentPassword.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RevealPassword_Changed(object sender, RoutedEventArgs e)
    {
        if (RevealPassword.IsChecked == true)
        {
            VisiblePassword.Text = Password.Password;
            Password.Visibility = Visibility.Collapsed;
            VisiblePassword.Visibility = Visibility.Visible;
            VisiblePassword.Focus();
            VisiblePassword.CaretIndex = VisiblePassword.Text.Length;
        }
        else
        {
            Password.Password = VisiblePassword.Text;
            VisiblePassword.Clear();
            VisiblePassword.Visibility = Visibility.Collapsed;
            Password.Visibility = Visibility.Visible;
            Password.Focus();
        }
        var key = RevealPassword.IsChecked == true ? "Auth_HidePassword" : "Auth_ShowPassword";
        SetLocalizedText(RevealPassword, ToolTipProperty, key);
        SetLocalizedText(RevealPassword, System.Windows.Automation.AutomationProperties.NameProperty, key);
        UpdatePasswordHint();
    }

    private void SetError(string? key)
    {
        _errorKey = key;
        if (ErrorMessage == null) return;
        ErrorMessage.Text = key == null ? string.Empty : LocalizationService.Instance[key];
        ErrorMessage.Visibility = key == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private string? TryReadRememberedUsername()
    {
        try
        {
            if (!File.Exists(RememberedUsernamePath)) return null;
            var remembered = File.ReadAllText(RememberedUsernamePath).Trim();
            return remembered.Length is > 0 and <= 64 ? remembered : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "Could not read the remembered workstation username");
            return null;
        }
    }

    private void SaveRememberedUsername(string? username)
    {
        try
        {
            if (username == null)
            {
                if (File.Exists(RememberedUsernamePath)) File.Delete(RememberedUsernamePath);
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(RememberedUsernamePath)!);
            File.WriteAllText(RememberedUsernamePath, username);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "Could not update the remembered workstation username");
        }
    }

    private void RememberUsername_Unchecked(object sender, RoutedEventArgs e) => SaveRememberedUsername(null);

    private void FinishSignIn(WorkstationIdentity identity)
    {
        if (_closed) return;
        Identity = identity;
        if (RememberUsername.IsChecked == true) SaveRememberedUsername(identity.Username);
        DialogResult = true;
    }

    private async void Submit_Click(object sender, RoutedEventArgs e)
    {
        Submit.IsEnabled = false;
        SetError(null);
        try
        {
            var password = CurrentPassword;
            var confirmed = password == ConfirmPassword.Password;
            Password.Clear();
            VisiblePassword.Clear();
            RevealPassword.IsChecked = false;
            ConfirmPassword.Clear();

            if (_bootstrap || _pending != null)
            {
                if (!confirmed) throw new AccountInputException("Auth_PasswordMismatch");

                if (_bootstrap)
                {
                    await _accounts.BootstrapAsync(Username.Text, password);
                    if (!_closed) DialogResult = true;
                }
                else
                {
                    FinishSignIn(await _accounts.ChangePasswordAsync(_pending!, password));
                }
                return;
            }

            var identity = await _accounts.AuthenticateAsync(Username.Text, password);
            if (_closed) return;
            if (identity == null) throw new AccountInputException("Auth_InvalidCredentials");
            if (identity.MustChangePassword)
            {
                _pending = identity;
                Username.IsReadOnly = true;
                ShowPasswordForm("Auth_ChangePassword");
                Password.Focus();
                return;
            }

            FinishSignIn(identity);
        }
        catch (AccountInputException ex)
        {
            SetError(ex.Message);
            if (_pending != null && ex.Message == "Auth_AccountChanged" && !_closed)
                Dispatcher.BeginInvoke(() => Close());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Workstation login operation failed");
            SetError("Auth_ServiceUnavailable");
        }
        finally
        {
            Submit.IsEnabled = true;
        }
    }
}
