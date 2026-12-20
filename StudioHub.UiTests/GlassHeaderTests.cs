using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using Xunit;

namespace StudioHub.UiTests;

[CollectionDefinition("Header", DisableParallelization = true)]
public class HeaderCollection { }

[Collection("Header")]
public class GlassHeaderTests
{
    [Fact]
    public void DragHomeToAgendaAndReturnByClick()
    {
        using var session = new StudioHubAppSession();
        session.SignIn("admin@studiohub.example");
        var main = session.WaitForWindow("Briefcase");
        AutomationElement Find(string id) => Retry.WhileNull(() => main.FindFirstDescendant(cf => cf.ByAutomationId(id)),
            TimeSpan.FromSeconds(5)).Result!;
        var agenda = Find("MyDayNav").AsRadioButton();
        var home = Find("HomeNav").AsRadioButton();
        main.Focus();
        Thread.Sleep(1100);
        Assert.True(home.IsChecked);
        Mouse.Drag(home.GetClickablePoint(), agenda.GetClickablePoint());
        Thread.Sleep(1100);
        Assert.True(agenda.IsChecked);
        home.Click();
        Thread.Sleep(1100);
        Assert.True(home.IsChecked);
    }
}
