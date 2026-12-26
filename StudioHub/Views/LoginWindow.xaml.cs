using System.Net.Mail;
using System.Windows;
using System.Windows.Controls;

namespace StudioHub;

public partial class LoginWindow : Window
{
    private readonly DemoStore store;
    private readonly Action<DemoAccount> openWorkspace;

    internal LoginWindow(DemoStore store, Action<DemoAccount> openWorkspace, PracticeSession? practice = null)
    {
        this.store = store;
        this.openWorkspace = openWorkspace;
        InitializeComponent();
        if (practice == null) return;
        Welcome.Text = "Test session";
        Intro.Text = "Choose an account and sign in. Sign out to switch roles. Closing Briefcase clears this session. Use sample images only. App activity is simulated. No real apps or folders are monitored.";
        TestRole.Visibility = Visibility.Visible;
        TestRole.ItemsSource = practice.Users.Select(a => $"{a.Role} · {a.Name}").ToArray();
        TestRole.SelectionChanged += (_,_) =>
        {
            if (TestRole.SelectedIndex < 0) return;
            EmailBox.Text = practice.Users[TestRole.SelectedIndex].Email;
            PasswordBox.Password = practice.Password;
        };
        TestRole.SelectedIndex = 0;
        System.Windows.Input.FocusManager.SetFocusedElement(this,TestRole);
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
        if (store.NeedsPasswordChange(account))
        {
            var current = PasswordBox.Password;
            PasswordBox.Clear();
            var prompt = new Window { FontFamily = FontFamily, Background = Background, Title = "Secure your account", Owner = this, Width = 420,
                SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var panel = new StackPanel { Margin = new Thickness(24) };
            prompt.Content = panel;
            var password = new PasswordBox { MaxLength = 128 };
            var confirmation = new PasswordBox { MaxLength = 128 };
            System.Windows.Automation.AutomationProperties.SetAutomationId(password, "OwnerPassword");
            System.Windows.Automation.AutomationProperties.SetAutomationId(confirmation, "OwnerConfirmation");
            panel.Children.Add(new Label { Content = "New password (at least 12 characters)", Target = password });
            panel.Children.Add(password);
            panel.Children.Add(new Label { Content = "Repeat password", Target = confirmation });
            panel.Children.Add(confirmation);
            var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 10) };
            panel.Children.Add(feedback);
            var save = new Button { Content = "Save and sign in", IsDefault = true };
            panel.Children.Add(save);
            save.Click += (_, _) =>
            {
                try
                {
                    if (password.Password != confirmation.Password) throw new ArgumentException("Passwords must match.");
                    store.ChangePassword(account, current, password.Password);
                    prompt.DialogResult = true;
                }
                catch (Exception error) when (error is ArgumentException or System.IO.IOException or UnauthorizedAccessException)
                { feedback.Text = error.Message; }
            };
            if (prompt.ShowDialog() != true) return;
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
