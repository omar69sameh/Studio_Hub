using System.Windows;

namespace StudioHub;

public partial class CentralWindow
{
    void PasswordPage(object sender,RoutedEventArgs e)
    {
        Shell.Visibility=Visibility.Visible;
        Board.Visibility=Management.Visibility=PasswordButton.Visibility=Visibility.Collapsed;
        PasswordBoxPage.Visibility=Visibility.Visible;
        CurrentPassword.Clear();
        Repeat.Clear();
        Replacement.Clear();
    }

    void ReturnToLogin()
    {
        ClearStudio();
        CurrentPassword.Clear();
        Repeat.Clear();
        Replacement.Clear();
        DisposeDashboard();
        Shell.Visibility=Visibility.Visible;
        Rows.ItemsSource=null;
        History.Children.Clear();
        Actions.Children.Clear();
        selected=null;
        session=null;
        if(fromLauncher){Close();return;}
        Account.Text="";
        Board.Visibility=PasswordBoxPage.Visibility=Management.Visibility=PasswordButton.Visibility=Visibility.Collapsed;
        LoginBox.Visibility=Visibility.Visible;
    }

    async void SavePassword(object sender,RoutedEventArgs e) => await Run(async () =>
    {
        if (Replacement.Password!=Repeat.Password) throw new ArgumentException("Both new passwords must match.");
        await client.ChangePassword(CurrentPassword.Password,Replacement.Password);
        ReturnToLogin();
    });

    async void CancelPassword(object sender,RoutedEventArgs e) => await Run(async () =>
    {
        if (session!.MustChange) { await client.Logout(); ReturnToLogin(); return; }
        PasswordBoxPage.Visibility=Visibility.Collapsed;
        PasswordButton.Visibility=Visibility.Visible;
        CurrentPassword.Clear();
        Repeat.Clear();
        Replacement.Clear();
        if (session.Role=="Developer") ShowDashboard();
        else Board.Visibility=Visibility.Visible;
    });
}
