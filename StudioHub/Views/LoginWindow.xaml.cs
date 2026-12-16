using System.Net.Mail;
using System.Windows;
using System.Windows.Controls;

namespace StudioHub;

public partial class LoginWindow : Window
{
    private readonly DemoStore store;
    private readonly Action<DemoAccount> openWorkspace;

    internal LoginWindow(DemoStore store, Action<DemoAccount> openWorkspace)
    {
        this.store = store;
        this.openWorkspace = openWorkspace;
        InitializeComponent();
    }

    private void SignIn(object sender, RoutedEventArgs e)
    {
        string email = EmailBox.Text.Trim();
        if (!MailAddress.TryCreate(email, out var address) || address.Address != email)
        {
            LoginStatus.Text = "Enter a valid email address.";
            EmailBox.Focus();
            return;
        }

        var account = store.Authenticate(email, PasswordBox.Password);
        if (account is null)
        {
            PasswordBox.Clear();
            LoginStatus.Text = "The email or password is incorrect.";
            PasswordBox.Focus();
            return;
        }
        PasswordBox.Clear();
        openWorkspace(account);
    }

    private void EmailChanged(object sender, TextChangedEventArgs e) => ClearStatus();
    private void PasswordChanged(object sender, RoutedEventArgs e) => ClearStatus();

    private void ClearStatus()
    {
        if (LoginStatus is not null)
            LoginStatus.Text = "";
    }
}
