using System.Diagnostics;
using System.IO;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using FlaUI.Core.Input;
using FlaUI.UIA3;

namespace StudioHub.UiTests;

public sealed class StudioHubAppSession : IDisposable
{
    private readonly string tempDir;
    public Application App { get; }
    public UIA3Automation Automation { get; }

    public StudioHubAppSession(bool useStudioAccounts = false, Action<string>? prepare = null, bool practice = false, bool central = false)
    {
        tempDir = Path.Combine(Path.GetTempPath(), $"studiohub-ui-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dataFile = Path.Combine(tempDir, "projects.json");
        if (!useStudioAccounts && !central) TestAccounts.Seed(dataFile);
        prepare?.Invoke(dataFile);

        string exePath = Path.Combine(AppContext.BaseDirectory, "StudioHub.exe");
        if (!File.Exists(exePath))
            throw new FileNotFoundException($"Could not locate StudioHub.exe at {exePath}");

        var startInfo = new ProcessStartInfo(exePath)
        {
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false
        };
        startInfo.Environment["STUDIO_HUB_DEMO_DATA"] = dataFile;
        startInfo.Environment.Remove("BRIEFCASE_LOCAL_PASSWORD");
        startInfo.Environment.Remove("BRIEFCASE_LOCAL_PORT");
        if(!startInfo.Environment.ContainsKey("BRIEFCASE_UI_PROFILE"))
            startInfo.Environment["BRIEFCASE_UI_PROFILE"]=Guid.NewGuid().ToString();

        if (practice) startInfo.ArgumentList.Add("--practice");
        if (central)
        {
            startInfo.ArgumentList.Add("--central-local");
        }
        App = Application.Launch(startInfo);
        Automation = new UIA3Automation();
    }

    public Window WaitForWindow(string titlePrefix, int timeoutSeconds = 15)
    {
        var result = Retry.WhileNull(
            () => App.GetAllTopLevelWindows(Automation)
                .FirstOrDefault(w => w.Title.StartsWith(titlePrefix, StringComparison.Ordinal)),
            TimeSpan.FromSeconds(timeoutSeconds),
            TimeSpan.FromMilliseconds(100), ignoreException: true);

        return result.Result ?? throw new TimeoutException($"Window starting with '{titlePrefix}' did not appear.");
    }

    public void SignIn(string email, string? password = null)
    {
        var login = WaitForWindow("Briefcase — Sign in");
        var emailBox = login.FindFirstDescendant(cf => cf.ByAutomationId("EmailBox"))!.AsTextBox();
        emailBox.Text = email;
        var passwordBox = login.FindFirstDescendant(cf => cf.ByAutomationId("PasswordBox"))!;
        passwordBox.Focus();
        Keyboard.Type(password ?? TestAccounts.Password);
        var signInButton = login.FindFirstDescendant(cf => cf.ByAutomationId("SignInButton"))!.AsButton();
        signInButton.Invoke();
    }

    public void Dispose()
    {
        try
        {
            if (!App.HasExited)
                App.Close();
        }
        catch
        {
            // Ignore close errors during teardown
        }

        try
        {
            if (!App.HasExited)
                App.Kill();
        }
        catch
        {
            // Ignore kill errors during teardown
        }

        Automation.Dispose();
        App.Dispose();

        if (Directory.Exists(tempDir))
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
