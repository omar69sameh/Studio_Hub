using static StudioHub.WorkspaceDialogs;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace StudioHub;

public partial class MainWindow
{
    private void PreviewSubmission(object sender, RoutedEventArgs e)
    {
        if (ProjectsGrid.SelectedItem is Project p && AdminVersionBox.SelectedItem is FinalSubmission v)
            ShowSubmission(p, v.Version, AdminFinalFiles.SelectedIndex);
    }

    private void ShowSubmission(Project project, int number, int index = 0)
    {
        project = store.Projects.Single(p => p.Id == project.Id);
        bool assigned = store.CanDecideFinal(account, project);
        if (!account.Can(P.Projects) && !assigned) return;
        var versions = project.FinalSubmissions ?? [];
        if (versions.Length == 0) return;
        var dialog = DialogWindow(this, $"Final review · {project.Title}", 930, 690);
        var root = new DockPanel { Margin = new Thickness(18) };
        dialog.Content = root;
        var side = new StackPanel { Width = 280, Margin = new Thickness(16, 0, 0, 0) };
        var scroll = new ScrollViewer { Content = side, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        DockPanel.SetDock(scroll, Dock.Right);
        root.Children.Add(scroll);
        var viewer = new DockPanel();
        root.Children.Add(viewer);
        var version = FormField(side, "Submission", new ComboBox { ItemsSource = versions.Reverse(), DisplayMemberPath = "Label" });
        var context = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
        side.Children.Add(context);
        var files = FormField(side, "Files", new ComboBox { DisplayMemberPath = "Name" });
        var save = WorkspaceButton("Save a copy…");
        side.Children.Add(save);
        save.Click += (_, _) => { if (files.SelectedItem is BriefAttachment file) SaveAttachment(file, "Save submission"); };
        var controls = new StackPanel();
        side.Children.Add(controls);
        var note = FormField(controls, "Review comment", new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 82 });
        var accept = WorkspaceButton("Approve");
        accept.Style = (Style)FindResource("Primary");
        controls.Children.Add(accept);
        var change = WorkspaceButton("Request changes");
        controls.Children.Add(change);
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap };
        controls.Children.Add(feedback);
        ConnectPreview(dialog, viewer, files);
        version.SelectionChanged += (_, _) =>
        {
            if (version.SelectedItem is not FinalSubmission item) return;
            files.ItemsSource = item.Files;
            files.SelectedIndex = item.Version == number && index >= 0 && index < item.Files.Length ? index : 0;
            var prior = versions.LastOrDefault(v => v.Version < item.Version && v.ReviewComment != null);
            context.Text = $"{item.Designer} · {item.BriefVersionLabel} · {item.Status}\n{project.CurrentBriefTitle} · {store.ReviewerName(project)}"
                + (prior == null ? "" : $"\n\nFeedback on v{prior.Version}\n{prior.ReviewComment}")
                + (item.ReviewComment == null ? "" : $"\n\nDecision on v{item.Version}\n{item.ReviewComment}");
            if (store.CanReviewSubmission(account, project, item))
                context.Text += "\n\n" + (item.BriefVersion == project.LatestConfirmedBriefVersion?.Version
                    ? SubmissionPreflight.Check(project, item.Files)
                    : "Brief changed since submission. Compare the latest revision before approving.");
            controls.Visibility = VisibleWhen(store.CanReviewSubmission(account, project, item));
        };
        version.SelectedItem = versions.FirstOrDefault(v => v.Version == number) ?? versions[^1];
        void Decide(ReviewDecision decision)
        {
            if (version.SelectedItem is not FinalSubmission selected || !store.CanReviewSubmission(account, project, selected)) return;
            try { store.DecideFinal(project.Id, selected.Version, decision, note.Text); dialog.DialogResult = true; }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { feedback.Text = ex.Message; }
        }
        accept.Click += (_, _) => Decide(ReviewDecision.Approved);
        change.Click += (_, _) => Decide(ReviewDecision.ChangesRequested);
        if (dialog.ShowDialog() != true) return;
        RefreshAfterFinalReview(project);
        StatusText.Text = $"Review saved for {project.Title}.";
    }

    private void RefreshAfterFinalReview(Project project)
    {
        if (account.Can(P.Projects)) RefreshAssignmentProjects(project.Id);
        if (HomeNav.IsChecked == true) LoadHome();
        if (account.Can(P.Notifications)) LoadNotifications();
    }

    private void PreviewBriefFile(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: System.Windows.Controls.Primitives.Selector list } ||
            list.SelectedItem is not BriefAttachment selected) return;
        var dialog = DialogWindow(this, "Brief preview", 850, 650);
        var viewer = new DockPanel { Margin = new Thickness(16) };
        dialog.Content = viewer;
        var files = new ComboBox { DisplayMemberPath = "Name", ItemsSource = list.ItemsSource, Margin = new Thickness(0,0,0,10) };
        DockPanel.SetDock(files, Dock.Top);
        viewer.Children.Add(files);
        ConnectPreview(dialog, viewer, files);
        files.SelectedItem = selected;
        dialog.ShowDialog();
    }

    private static async void ShowTextExcerpt(BriefAttachment? file, TextBlock target)
    {
        target.Tag=file;
        target.Text="";
        target.Visibility=Visibility.Collapsed;
        if(file==null || !file.Previewable || Path.GetExtension(file.Name).ToLowerInvariant() is not (".txt" or ".csv"))return;
        string text;
        try
        {
            text=await Task.Run(()=>{
                using var input=file.Open();
                var bytes=new byte[(int)Math.Min(600,input.Length)];
                input.ReadExactly(bytes);
                return System.Text.Encoding.UTF8.GetString(bytes).Trim();
            });
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {text="Preview unavailable. Check your connection and reopen the file.";}
        if(!ReferenceEquals(target.Tag,file))return;
        target.Text=text;
        target.Visibility=VisibleWhen(text.Length>0);
    }

    private void ConnectPreview(Window dialog, DockPanel viewer, ComboBox files)
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(bar, Dock.Bottom);
        viewer.Children.Add(bar);
        var prev = WorkspaceButton("Previous page");
        var next = WorkspaceButton("Next page");
        var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8) };
        bar.Children.Add(prev);
        bar.Children.Add(label);
        bar.Children.Add(next);
        var content = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        viewer.Children.Add(content);
        int request = 0, page = 1;
        async void Preview()
        {
            int ticket = ++request;
            bar.Visibility = Visibility.Collapsed;
            content.Content = null;
            if (files.SelectedItem is not BriefAttachment file) return;
            content.Content = "Loading preview…";
            int current = page;
            try
            {
                var result = await Task.Run(() =>
                {
                    string ext = Path.GetExtension(file.Name).ToLowerInvariant();
                    if (!file.Previewable || ext is not (".pdf" or ".png" or ".jpg" or ".jpeg" or ".webp" or ".txt" or ".csv"))
                        throw new InvalidDataException();
                    int count = 1;
                    if (ext == ".pdf")
                    {
                        using var stream = new MemoryStream(file.Content);
                        count = PDFtoImage.Conversion.GetPageSizes(stream).Count();
                    }
                    if (ext is ".txt" or ".csv")
                        return (Text: System.Text.Encoding.UTF8.GetString(file.Content), Picture: (byte[]?)null, Count: count);
                    var source = BriefSourceReader.Preview("", [file], new(0, Page: ext == ".pdf" ? current : null));
                    return (source.Text, source.Picture, Count: count);
                });
                if (ticket != request) return;
                if (result.Picture is byte[] bytes)
                    content.Content = new Image { Source = BriefSourcePreview.LoadPicture(bytes) };
                else content.Content = new TextBox { Text = result.Text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                bar.Visibility = VisibleWhen(result.Count > 1);
                label.Text = $"{page} of {result.Count}";
                prev.IsEnabled = page > 1;
                next.IsEnabled = page < result.Count;
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                if (ticket == request) content.Content = new TextBlock { Text = "Preview unavailable. Save a copy to open this file.", TextWrapping = TextWrapping.Wrap };
            }
        }
        prev.Click += (_, _) => { page--; Preview(); };
        next.Click += (_, _) => { page++; Preview(); };
        files.SelectionChanged += (_, _) => { page = 1; Preview(); };
        dialog.Closed += (_, _) => request++;
    }
}
