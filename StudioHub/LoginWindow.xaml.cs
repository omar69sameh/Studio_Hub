using System.Windows;
using System.Windows.Controls;
using System.Net.Mail;

namespace StudioHub;

public partial class LoginWindow : Window
{
    private readonly Action<DemoAccount> openWorkspace;

    internal LoginWindow(Action<DemoAccount> openWorkspace)
    {
        this.openWorkspace = openWorkspace;
        InitializeComponent();
        SampleAccounts.ItemsSource = DemoAccount.Examples;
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

        var account = DemoAccount.Find(email);
        if (account is null)
        {
            LoginStatus.Text = "Choose one of the sample email addresses below.";
            EmailBox.Focus();
            return;
        }
        openWorkspace(account);
    }

    private void ChooseSampleEmail(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: DemoAccount account })
        {
            EmailBox.Text = account.Email;
            SignInButton.Focus();
        }
    }

    private void EmailChanged(object sender, TextChangedEventArgs e)
    {
        if (LoginStatus is not null)
            LoginStatus.Text = "";
    }

}
