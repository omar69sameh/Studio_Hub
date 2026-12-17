using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace StudioHub;

public partial class MainWindow
{
    private sealed class ProjectUpdateDraft
    {
        public string Title { get; set; } = "";
        public string Details { get; set; } = "";
        public ObservableCollection<BriefAttachment> Attachments { get; } = [];
    }

    private sealed record ProjectUpdateFeed(ProjectUpdate[] Notes, ProjectUpdate? Selected);

    private readonly Dictionary<string, ProjectUpdateDraft> updateDrafts = [];

    private void LoadAdminUpdates(Project? selected, Guid? updateId = null)
    {
        var project = store.Projects.FirstOrDefault(item => item.Id == selected?.Id);
        if (project is null)
        {
            UpdateEditor.DataContext = null;
            AdminUpdateFeed.Content = null;
            return;
        }

        if (!updateDrafts.TryGetValue(project.Id, out var draft))
        {
            draft = new ProjectUpdateDraft();
            updateDrafts.Add(project.Id, draft);
        }
        UpdateEditor.DataContext = draft;
        ShowProjectUpdates(AdminUpdatesPanel, AdminUpdateFeed, project, updateId, showWhenEmpty: true);
    }

    private void ShowProjectUpdates(HeaderedContentControl panel, ContentControl feed, Project? project, Guid? updateId = null,
        bool showWhenEmpty = false)
    {
        var notes = project?.Updates?.Reverse().ToArray() ?? [];
        panel.Header = showWhenEmpty ? notes.Length == 0 ? "_Updates" : $"_Updates ({notes.Length})"
            : notes.Length == 0 ? "Project updates"
            : $"Project updates ({notes.Length}) · Latest: {notes[0].Title}";
        panel.Visibility = VisibleWhen(showWhenEmpty || notes.Length > 0);
        feed.Visibility = VisibleWhen(notes.Length > 0);
        feed.Content = notes.Length == 0 ? null : new ProjectUpdateFeed(notes,
            notes.FirstOrDefault(note => note.Id == updateId) ?? notes[0]);
    }

    private void PickProjectUpdateFiles(object sender, RoutedEventArgs e)
    {
        if (UpdateEditor.DataContext is not ProjectUpdateDraft draft)
            return;
        var picker = new OpenFileDialog { Title = "Attach updated drawings or references", Multiselect = true };
        if (picker.ShowDialog(this) == true)
            TryAction(() =>
            {
                AttachFiles(draft.Attachments, picker.FileNames);
                return "";
            });
    }

    private void PickProjectUpdateFolder(object sender, RoutedEventArgs e)
    {
        if (UpdateEditor.DataContext is not ProjectUpdateDraft draft)
            return;
        var picker = new OpenFolderDialog { Title = "Attach an updated reference folder" };
        if (picker.ShowDialog(this) == true)
            TryAction(() =>
            {
                draft.Attachments.Add(BriefFolder.Archive(picker.FolderName, RemainingAttachmentBytes(draft.Attachments)));
                return "";
            });
    }

    private void RemoveProjectUpdateFile(object sender, RoutedEventArgs e)
    {
        if (UpdateEditor.DataContext is ProjectUpdateDraft draft && UpdateFiles.SelectedItem is BriefAttachment file)
            draft.Attachments.Remove(file);
    }

    private void PostProjectUpdate(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        if (ProjectsGrid.SelectedItem is not Project project || UpdateEditor.DataContext is not ProjectUpdateDraft draft)
            return "";
        var note = store.PostProjectUpdate(project.Id, draft.Title, draft.Details, draft.Attachments, account);
        updateDrafts.Remove(project.Id);
        LoadAdminUpdates(project, note.Id);
        PostUpdatePanel.IsExpanded = false;
        return "Project update posted.";
    });

    private void SaveProjectUpdateAttachment(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: BriefAttachment attachment })
            SaveAttachment(attachment, "Save the updated project file");
    }

    private string OpenProjectUpdate(ReviewNotification notice)
    {
        var project = store.Projects.FirstOrDefault(item => item.Id == notice.ProjectId);
        if (project is null || project.Updates?.Any(note => note.Id == notice.ProjectUpdateId) != true)
            return "This project update is unavailable.";

        if (account.Can(P.Work) && project.IsDesignAvailableTo(account.Name))
        {
            var status = OpenDesignerProject(project.Id, null, null, false);
            if (status.Length > 0)
                return status;
            ShowProjectUpdates(DesignerUpdatesPanel, DesignerUpdateFeed, project, notice.ProjectUpdateId);
            OpenProjectSection(DesignerUpdatesPanel);
        }
        else if (DemoStore.CanOpenCreative(project, account))
        {
            CreativeNav.IsChecked = true;
            LoadCreativeWorkspace(project.Id);
            ShowProjectUpdates(CreativeUpdatesPanel, CreativeUpdateFeed, project, notice.ProjectUpdateId);
            OpenProjectSection(CreativeUpdatesPanel);
        }
        else
            return "This project update is unavailable for your role.";

        return "";
    }
}
