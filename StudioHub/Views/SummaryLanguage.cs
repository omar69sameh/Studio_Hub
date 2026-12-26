using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace StudioHub;

// Keep the original editor and all of its save/revision handlers independent of the translation.
internal sealed class SummaryLanguage : StackPanel
{
    private readonly FrameworkElement source;
    private readonly Button original = new() { Content="Original" };
    private readonly Button arabic = new() { Content="العربية", FontFamily=new FontFamily("Segoe UI"), FontSize=16 };
    private readonly TextBlock status = new() { TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,3,0,6) };
    private readonly TextBox translated = new()
    {
        FlowDirection=FlowDirection.RightToLeft, TextAlignment=TextAlignment.Right,
        FontFamily=new FontFamily("Segoe UI"), FontSize=18, IsReadOnly=true,
        MaxHeight=360, VerticalScrollBarVisibility=ScrollBarVisibility.Auto, TextWrapping=TextWrapping.Wrap
    };
    private CancellationTokenSource? request;
    private readonly ArabicPreparation preparation;
    private string SourceText => source is TextBox box ? box.Text : ((TextBlock)source).Text;

    internal SummaryLanguage(FrameworkElement source,ArabicPreparation preparation)
    {
        this.preparation=preparation;
        this.source=source;
        var parent=(StackPanel)source.Parent;
        parent.Children.Insert(parent.Children.IndexOf(source),this);
        var options = new WrapPanel();
        Children.Add(options);
        foreach (var button in new[] {original,arabic})
        {
            button.Padding=new Thickness(15,4,15,4);
            button.Margin=new Thickness(0,0,6,4);
            options.Children.Add(button);
        }
        Children.Add(status);
        Children.Add(translated);
        AutomationProperties.SetAutomationId(arabic,source.Name+"Arabic");
        AutomationProperties.SetAutomationId(original,source.Name+"Original");
        AutomationProperties.SetAutomationId(translated,source.Name+"Translation");
        original.Click+=(_,_)=>Reset();
        arabic.Click+=async (_,_)=>await ShowArabic();
        preparation.Started+=(key,job)=>{
            if (request==null && key==ArabicPreparation.Key(SourceText)) ShowPreparation(job);
        };
        if (source is TextBox editor) editor.TextChanged+=(_,_)=>Reset();
        else SetBinding(ObservedTextProperty,new System.Windows.Data.Binding("Text") { Source=source });
        IsVisibleChanged+=(_,_)=> { if (!IsVisible && request!=null) Reset(); };
        Reset();
    }

    private static readonly DependencyProperty ObservedTextProperty = DependencyProperty.Register(
        "ObservedText",typeof(string),typeof(SummaryLanguage),
        new PropertyMetadata("",(sender,_)=>((SummaryLanguage)sender).Reset()));

    private void Reset(string message="")
    {
        request?.Cancel();
        request=null;
        source.Visibility=Visibility.Visible;
        Visibility=string.IsNullOrWhiteSpace(SourceText)?Visibility.Collapsed:Visibility.Visible;
        translated.Visibility=Visibility.Collapsed;
        translated.Clear();
        status.TextAlignment=TextAlignment.Left;
        status.Text=message;
        status.Visibility=message.Length==0?Visibility.Collapsed:Visibility.Visible;
        original.SetResourceReference(StyleProperty,"Primary");
        arabic.SetResourceReference(StyleProperty,"Mint");
        arabic.IsEnabled=true;
        if (message.Length==0 && SourceText.Length>0 && preparation.Existing(SourceText) is {} job)
            ShowPreparation(job);
    }

    private async void ShowPreparation(Task<string> job)
    {
        if (!job.IsCompleted)
        {
            status.Text="Preparing Arabic locally…";
            status.Visibility=Visibility.Visible;
            await Task.WhenAny(job);
        }
        if (request!=null || translated.IsVisible || preparation.Existing(SourceText)!=job) return;
        status.Text=job.IsCompletedSuccessfully ? "" : "Arabic unavailable. Select العربية to retry.";
        status.Visibility=job.IsCompletedSuccessfully ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task ShowArabic()
    {
        if (request!=null || translated.IsVisible) return;
        string text=SourceText;
        using var active=new CancellationTokenSource(TimeSpan.FromMinutes(5));
        request=active;
        arabic.IsEnabled=false;
        status.Text="Preparing Arabic locally… You can keep reading the original.";
        status.Visibility=Visibility.Visible;
        try
        {
            var result=await preparation.Get(text).WaitAsync(active.Token);
            if (request!=active || SourceText!=text) return;
            translated.Text=result;
            translated.Visibility=Visibility.Visible;
            translated.ScrollToHome();
            source.Visibility=Visibility.Collapsed;
            original.SetResourceReference(StyleProperty,"Mint");
            arabic.SetResourceReference(StyleProperty,"Primary");
            status.Text="ترجمة آلية للقراءة فقط. راجع الملخص الأصلي للتأكد من التفاصيل.";
            status.FontFamily=new FontFamily("Segoe UI");
            status.TextAlignment=TextAlignment.Right;
        }
        catch (Exception e) when (e is OperationCanceledException or HttpRequestException or InvalidOperationException or JsonException or KeyNotFoundException)
        {
            if (request==active) Reset(e switch
            {
                HttpRequestException => "Start Ollama on this PC, then select العربية again.",
                OperationCanceledException => "Translation timed out. Select العربية to retry.",
                InvalidOperationException => e.Message,
                _ => "Translation unavailable. Select العربية to retry."
            });
        }
        finally
        {
            if (request==active) { request=null; arabic.IsEnabled=true; }
        }
    }
}
