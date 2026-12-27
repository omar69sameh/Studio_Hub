using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using Microsoft.Win32;

namespace StudioHub;

public partial class MainWindow
{
    private readonly ConditionalWeakTable<BriefAttachment, Lazy<string>> sourceTexts = new();
    private string ReadText(BriefAttachment file) => sourceTexts.GetValue(file, f => new(() => IntakeFacts.Text(f))).Value;
    private string? briefFolder;
    private int factsGeneration;
    private string suggestedTitle = "", suggestedFacts = "";
    private string? suggestedAgency, suggestedRegion;
    private DateOnly? quickDate;

    private string[] ChooseBriefFiles(string title)
    {
        var picker = new OpenFileDialog { Title = title, Multiselect = true, RestoreDirectory = true };
        var folder = briefFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Brief");
        if (Directory.Exists(folder)) picker.InitialDirectory = folder;
        if (picker.ShowDialog(this) != true) return [];
        briefFolder = Path.GetDirectoryName(picker.FileNames[0]);
        return picker.FileNames;
    }

    private void DragBrief(object sender, DragEventArgs e)
    {
        e.Effects = account.Can(P.Intake) && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void DropBrief(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (account.Can(P.Intake) && e.Data.GetData(DataFormats.FileDrop) is string[] paths) AddBriefPaths(paths);
    }

    private async void AddBriefPaths(string[] paths)
    {
        if (paths.Length == 0) return;
        var original=intakeAttachments.ToArray();
        BriefAttachment[] Stage()
        {
            var staged = new ObservableCollection<BriefAttachment>(original);
            foreach (var path in paths)
            {
                if (Directory.Exists(path)) AddArchive(staged, path);
                else AttachFiles(staged, [path],store.Connected);
            }
            return staged.Skip(original.Length).Where((file,i)=>!staged.Take(original.Length+i)
                .Any(old=>old.Name==file.Name && old.Length==file.Length && old.Digest()==file.Digest())).ToArray();
        }
        string Add(BriefAttachment[] added)
        {
            if(added.Length==0)return "Already attached.";
            foreach(var file in added)intakeAttachments.Add(file);
            briefFolder = Path.GetDirectoryName(paths[0]);
            UpdateIntakeFiles();
            return "Brief attached. You can assign while it’s being read.";
        }
        if(store.Connected)await RunPackageOperation("Preparing brief…",Stage,files=>TryAction(()=>Add(files)));
        else TryAction(()=>Add(Stage()));
    }

    private void SetupQuickTeam()
    {
        if (!account.Can(P.Assign)) return;
        QuickTeam.Visibility = CreateAssign.Visibility = Visibility.Visible;
        QuickLead.SelectedIndex = -1;
        QuickLead.ItemsSource = store.DesignChoices([]);
        if (IntakeStatus.SelectedItem == null) CreateProjectButton.Content = "Save without assigning";
    }

    private void OfferDate(DateOnly? date)
    {
        quickDate = date;
        QuickSuggestion.Visibility = VisibleWhen(date != null && QuickDue.Date == null);
        if (date is DateOnly day) QuickSuggestion.Content = "Use suggested date · " + Project.FormatDate(day);
    }

    private void UseQuickDate(object sender, RoutedEventArgs e) => QuickDue.Date = quickDate;

    private void ShowMissing()
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(ProjectTitle.Text)) missing.Add("project name");
        if (ClientName.SelectedItem is not IntakeClientChoice client ||
            client.IsOther && string.IsNullOrWhiteSpace(IntakeOtherClientName.Text)) missing.Add("client or agency");
        if (RegionBox.SelectedItem == null) missing.Add("region");
        if (IntakeStatus.SelectedItem is string lane && lane != DemoStore.HoldLane && QuickLead.SelectedItem == null)
            missing.Add("designer");
        IntakeHint.Text = missing.Count == 0 ? "Check the details before saving." : "* Required · " + string.Join(", ", missing);
    }

    private async void ReadIntakeFacts()
    {
        int generation = ++factsGeneration;
        var files = intakeAttachments.ToArray();
        var text = BriefText.Text;
        if (ProjectTitle.Text == suggestedTitle) ProjectTitle.Clear();
        if (ClientName.SelectedItem is IntakeClientChoice c && c.Agency == suggestedAgency) ClientName.SelectedIndex = -1;
        if (RegionBox.SelectedItem is string r && r == suggestedRegion) RegionBox.SelectedIndex = -1;
        suggestedTitle = suggestedFacts = "";
        suggestedAgency = suggestedRegion = null;
        OfferDate(null);
        BriefFacts.Visibility = IntakeCover.Visibility = Visibility.Collapsed;
        IntakeCover.Source = null;
        ShowMissing();
        if (files.Length == 0 && string.IsNullOrWhiteSpace(text)) return;
        var agencies = ClientName.Items.OfType<IntakeClientChoice>().Select(a => a.Agency).ToArray();
        try
        {
            await Task.Delay(150);
            if (generation != factsGeneration) return;
            var facts = await Task.Run(() => IntakeFacts.Parse(string.Join("\n", files.Select(ReadText).Prepend(text)),
                files.FirstOrDefault()?.Name ?? "", agencies));
            if (generation != factsGeneration || !IsLoaded) return;
            if (string.IsNullOrWhiteSpace(ProjectTitle.Text)) ProjectTitle.Text = suggestedTitle = facts.Title;
            if (ClientName.SelectedIndex < 0 && facts.Agency != null)
            {
                suggestedAgency = facts.Agency;
                ClientName.SelectedItem = ClientName.Items.OfType<IntakeClientChoice>().FirstOrDefault(a => a.Agency == facts.Agency);
            }
            if (RegionBox.SelectedIndex < 0 && facts.Region != null) RegionBox.SelectedItem = suggestedRegion = facts.Region;
            if (facts.Deadline != null) OfferDate(facts.Deadline);
            suggestedFacts = facts.Facts;
            BriefFacts.Text = facts.Facts;
            BriefFacts.Visibility = VisibleWhen(facts.Facts.Length > 0);
            ShowMissing();
            if (files.Length == 0) return;
            var picture = await Task.Run(() => BriefCover.Extract(files, null) is { } cover
                ? BriefSourcePreview.LoadPicture(cover.Bytes, 176) : null);
            if (generation != factsGeneration || picture == null) return;
            IntakeCover.Source = picture;
            IntakeCover.Visibility = Visibility.Visible;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (generation == factsGeneration) IntakeHint.Text = "Check details manually. Some sources could not be read.";
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    private bool CanUpdateBrief => account.Can(P.Projects) && account.Can(P.Brief);
    private void UpdateAssignmentBrief(object sender, RoutedEventArgs e)
    {
        if (AssignmentProject.SelectedItem is Project project) UpdateBrief(project);
    }

    private void UpdateBrief(Project project)
    {
        if (!CanUpdateBrief) return;
        OpenHomeProject(project.Id);
        if (ProjectsGrid.SelectedItem is Project selected && selected.Id == project.Id)
            OpenRevision(this, new RoutedEventArgs());
    }
}
