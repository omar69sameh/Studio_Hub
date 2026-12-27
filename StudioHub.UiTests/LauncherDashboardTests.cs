using System.IO;
using System.Text.Json;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using Xunit;

namespace StudioHub.UiTests;

[Collection("Header")]
public class LauncherDashboardTests
{
    [Fact]
    public void DeveloperOpensDashboardAndReturnsToFullControls()
    {
        using var session=new StudioHubAppSession(true,path=>{
            var dev=new DemoAccount("dev@example.com","Developer",DemoRole.Developer,DemoAccount.DeveloperId);
            var staff=new DemoAccount("staff@example.com","Staff",DemoRole.Admin,"staff");
            File.WriteAllText(path+".accounts.json",JsonSerializer.Serialize(new TeamAccess(
                [DemoStore.CreateCredential(dev,TestAccounts.Password),DemoStore.CreateCredential(staff,TestAccounts.Password)],[])));
        });
        session.SignIn("dev@example.com");
        var window=session.WaitForWindow("Briefcase — Developer");
        AutomationElement Find(string name)=>Retry.WhileNull(()=>window.FindFirstDescendant(c=>c.ByName(name)),
            TimeSpan.FromSeconds(12)).Result??throw new TimeoutException(name);
        void Click(string name)=>Retry.WhileNull(()=>window.FindFirstDescendant(c=>c.ByName(name).And(c.ByControlType(FlaUI.Core.Definitions.ControlType.Button))),
            TimeSpan.FromSeconds(8)).Result!.AsButton().Invoke();
        Find("Studio overview");
        Click("System");
        Find("PC performance");
        Click("Activity");
        Find("Export to Excel");
        Click("Security");
        Find("Signed in");
        Click("People");
        Find("Team leaders");
        Click("Overview");
        Click("Studio tools");
        Click("Accounts & leaders");
        Find("Studio accounts");
        window.FindFirstDescendant(c=>c.ByAutomationId("OverviewNav")).Click();
        Find("Studio overview");
        Click("Developer profile");
        Click("Sign out");
        session.WaitForWindow("Briefcase — Sign in");
    }
}
