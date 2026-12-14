using System.Windows;
using System.Windows.Controls;

namespace StudioHub;

public partial class MainWindow
{
    private void SelectAdminClientFeedback(Project? project)
    {
        var rows = project is null ? [] : DemoStore.ClientFeedbackRows(project);
        ClientFeedbackGrid.ItemsSource = rows;
        ClientFeedbackGrid.SelectedIndex = rows.Length > 0 ? 0 : -1;
        ClientFeedbackGrid.Visibility = VisibleWhen(rows.Length > 0);
        ClientFeedbackEditor.Visibility = VisibleWhen(project is { Lead: not null });
        ClientFeedbackHelp.Text = project is { Lead: null } ? "Assign a designer before sending client feedback."
            : rows.Length == 0 ? "No client feedback recorded yet." : "Select an entry to see the comments already sent.";
        var team = DemoStore.AssignedDesignNames(project).ToArray();
        ClientFeedbackOwner.ItemsSource = team;
        ClientFeedbackOwner.SelectedItem = project?.Lead;
        ClientFeedbackTitle.Clear();
        ClientFeedbackComments.Clear();
    }

    private void ClientFeedbackSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var project = ProjectsGrid.SelectedItem as Project;
        var feedback = (ClientFeedbackGrid.SelectedItem as ClientFeedbackRow)?.Round;
        RecordedClientComments.Text = feedback?.Comments ?? "";
        RecordedClientComments.Visibility = VisibleWhen(feedback is not null);
        OpenClientRevisionButton.Visibility = VisibleWhen(project is not null && feedback is not null
            && DemoStore.LatestClientRevision(project, feedback.Id) is not null);
    }

    private void SendClientFeedback(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var project = ProjectsGrid.SelectedItem as Project ?? throw new ArgumentException("Select a project.");
        var feedback = store.SendClientFeedback(project.Id, ClientFeedbackTitle.Text,
            ClientFeedbackOwner.SelectedItem as string, ClientFeedbackComments.Text);
        RefreshAssignmentProjects(project.Id);
        ClientFeedbackGrid.SelectedItem = ClientFeedbackGrid.Items.OfType<ClientFeedbackRow>().First(item => item.Round.Id == feedback.Id);
        return $"Client feedback sent to {feedback.Designer}.";
    });

    private void OpenClientRevision(object sender, RoutedEventArgs e)
    {
        if (ProjectsGrid.SelectedItem is Project project && ClientFeedbackGrid.SelectedItem is ClientFeedbackRow row
            && DemoStore.LatestClientRevision(project, row.Round.Id) is ProjectCheckup revision)
        {
            AdminCheckupBox.SelectedItem = revision;
            AdminCheckupPanel.BringIntoView();
        }
    }
}
