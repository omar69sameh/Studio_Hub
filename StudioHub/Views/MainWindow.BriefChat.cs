using System.Collections.ObjectModel;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using Microsoft.Win32;

namespace StudioHub;

public partial class MainWindow
{
    private bool CreativeChat => account.Can(P.SubmitCreative) && CreativeNav.IsChecked == true;
    private Expander ChatPanel => CreativeChat ? CreativeBriefChatPanel : DesignerBriefChatPanel;
    private TextBox ChatQuestion => CreativeChat ? CreativeBriefChatQuestion : BriefChatQuestion;
    private TextBlock ChatStatus => CreativeChat ? CreativeBriefChatStatus : BriefChatStatus;
    private TextBlock ChatImageStatus => CreativeChat ? CreativeBriefChatImageStatus : BriefChatImageStatus;
    private Button ChatAskButton => CreativeChat ? CreativeAskBriefButton : AskBriefButton;
    private ItemsControl ChatMessages => CreativeChat ? CreativeBriefChatMessages : BriefChatMessages;
    private ScrollViewer ChatScroll => CreativeChat ? CreativeBriefChatScroll : BriefChatScroll;
    private readonly Dictionary<string, BriefAttachment[]> chatImages = [];

    private readonly Dictionary<string, ObservableCollection<BriefChatMessage>> briefChats = [];
    private CancellationTokenSource? briefChatRequest;
    private string? briefChatProjectId;

    private void SelectDesignerBriefChat(Project? project)
    {
        if (briefChatProjectId == project?.Id)
            return;

        briefChatRequest?.Cancel();
        briefChatRequest = null;
        briefChatProjectId = project?.Id;
        ChatQuestion.Clear();
        ChatStatus.Text = "";
        ShowChatImages();
        ChatAskButton.IsEnabled = true;
        bool available = project is not null && CanChat(project);
        ChatPanel.Visibility = VisibleWhen(available);
        ChatMessages.ItemsSource = available && project is not null ? GetBriefChat(project.Id) : null;
        if (!CreativeChat) RefreshStarters();
    }

    private ObservableCollection<BriefChatMessage> GetBriefChat(string projectId)
    {
        if (!briefChats.TryGetValue(projectId, out var messages))
        {
            messages = [];
            briefChats.Add(projectId, messages);
        }
        return messages;
    }

    private void ChatDraftChanged(object sender, TextChangedEventArgs e) => RefreshStarters();

    private void RefreshStarters()
    {
        if (ChatStarters != null && BriefChatQuestion != null)
            ChatStarters.Visibility = VisibleWhen(BriefChatQuestion.Text.Length == 0 && !BriefChatMessages.HasItems);
    }

    private void FocusBriefChat(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource != DesignerBriefChatPanel) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (BriefChatQuestion.IsVisible) BriefChatQuestion.Focus();
        }));
    }

    private async void AskStarter(object sender, RoutedEventArgs e)
    {
        if (CreativeChat || sender is not Button { Content: string prompt } ||
            briefChatRequest != null || BriefChatQuestion.Text.Length != 0) return;
        BriefChatQuestion.Text = prompt;
        BriefChatQuestion.Focus();
        await AskBriefAsync();
    }

    private async void AskBriefQuestion(object sender, RoutedEventArgs e) => await AskBriefAsync();

    private async void BriefChatKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await AskBriefAsync();
        }
    }

    private async Task AskBriefAsync()
    {
        if (briefChatRequest is not null
            || store.Projects.FirstOrDefault(project => project.Id == briefChatProjectId && CanChat(project)) is not Project project)
            return;

        string question = ChatQuestion.Text.Trim();
        if (question.Length == 0)
        {
            ChatStatus.Text = "Enter a question about the brief.";
            return;
        }

        var messages = GetBriefChat(project.Id);
        var recent = messages.TakeLast(6).ToArray();
        var pending = new BriefChatMessage("You", question, Arabic: DesignerBriefChat.AnswerInArabic(question));
        messages.Add(pending);
        ChatQuestion.Clear();
        ChatStatus.Text = "Searching the brief and posted updates…";
        ChatAskButton.IsEnabled = false;
        ScrollBriefChat();
        using var request = new CancellationTokenSource();
        briefChatRequest = request;
        try
        {
            var images = chatImages.GetValueOrDefault(project.Id) ?? [];
            var answer = await Task.Run(() => DesignerBriefChat.AnswerAsync(project, question, recent, request.Token, images), request.Token);
            if (ReferenceEquals(briefChatRequest, request) && !request.IsCancellationRequested)
            {
                messages.Add(answer);
                ChatStatus.Text = "";
                ScrollBriefChat();
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            messages.Remove(pending);
        }
        catch (HttpRequestException)
        {
            RestoreQuestion("Could not reach Ollama. Open it on this PC and try again.");
        }
        catch (Exception error) when (error is OperationCanceledException or InvalidOperationException or JsonException)
        {
            RestoreQuestion(error is InvalidOperationException ? error.Message : "Ollama could not answer. Try a shorter or more specific question.");
        }
        finally
        {
            if (ReferenceEquals(briefChatRequest, request))
            {
                briefChatRequest = null;
                ChatAskButton.IsEnabled = true;
                if (!CreativeChat) RefreshStarters();
            }
        }

        void RestoreQuestion(string message)
        {
            messages.Remove(pending);
            if (ReferenceEquals(briefChatRequest, request))
            {
                if (string.IsNullOrWhiteSpace(ChatQuestion.Text))
                    ChatQuestion.Text = question;
                ChatStatus.Text = message;
            }
        }
    }

    private void ScrollBriefChat() => Dispatcher.BeginInvoke(new Action(() => ChatScroll.ScrollToEnd()));

    private async void OpenChatSource(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: BriefChatSource source }
            || source.ProjectId != briefChatProjectId || store.Projects.FirstOrDefault(item =>
                item.Id == source.ProjectId && CanChat(item)) is not Project project)
            return;
        var update = project.Updates?.FirstOrDefault(item => item.Id == source.UpdateId);
        if (source.UpdateId.HasValue && update is null)
        {
            ChatStatus.Text = "This project update is no longer available.";
            return;
        }

        ChatStatus.Text = "Opening the source…";
        try
        {
            await BriefSourcePreview.OpenAsync(this, source.Label,
                update?.Details ?? (source.Summary ? project.BriefSummary ?? "" : project.Brief),
                source.ChatImage is BriefAttachment image ? [image] : update?.Attachments ?? project.Attachments, source.Location);
            if (briefChatProjectId == source.ProjectId)
                ChatStatus.Text = "";
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (briefChatProjectId == source.ProjectId)
                ChatStatus.Text = $"This source could not be opened. {error.Message}";
        }
    }

    private bool CanChat(Project project) => account.Can(P.Work) && project.IsDesignAvailableTo(account.Name)
        || CreativeChat && DemoStore.CanOpenCreative(project, account);

    private void AttachChatImages(object sender, RoutedEventArgs e)
    {
        if (briefChatProjectId is not string projectId)
            return;
        var picker = new OpenFileDialog { Title = "Attach reference images to the chat",
            Filter = "Images|*.png;*.jpg;*.jpeg;*.webp;*.bmp", Multiselect = true };
        if (picker.ShowDialog(this) == true)
            TryAction(() =>
            {
                if (picker.FileNames.Length > 3)
                    throw new ArgumentException("Choose up to three images.");
                var attachments = new ObservableCollection<BriefAttachment>();
                AttachFiles(attachments, picker.FileNames);
                chatImages[projectId] = attachments.ToArray();
                ShowChatImages();
                return "";
            });
    }

    private void ClearChatImages(object sender, RoutedEventArgs e)
    {
        if (briefChatProjectId is string id)
            chatImages.Remove(id);
        ShowChatImages();
    }

    private void ShowChatImages()
    {
        var images = briefChatProjectId is string id ? chatImages.GetValueOrDefault(id) : null;
        if (!CreativeChat) ChatAttachments.Visibility = VisibleWhen(images is { Length: > 0 });
        ChatImageStatus.Text = images is { Length: > 0 } ? string.Join(" · ", images.Select(image => image.Name))
            : "Optional · up to 3 reference images";
    }

    private void CopyChatReply(object sender, RoutedEventArgs e)
    {
        if (briefChatProjectId is not string id) return;
        var chat = GetBriefChat(id);
        var reply = sender is Button { DataContext: BriefChatMessage selected } && chat.Contains(selected)
            ? selected : chat.LastOrDefault(message => message.Role == "Brief assistant");
        if (reply != null)
        {
            try { Clipboard.SetText(reply.Text); ChatStatus.Text = "Reply copied."; }
            catch (System.Runtime.InteropServices.COMException) { ChatStatus.Text = "The clipboard is busy."; }
        }
    }
}
