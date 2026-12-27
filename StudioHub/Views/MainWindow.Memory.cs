using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace StudioHub;

public partial class MainWindow
{
    private readonly ObservableCollection<BriefAttachment> revisedFiles = [];
    private string? revisionProject;
    private string revisionBase = "", generatedSummary = "";

    private static string CurrentSourceLabel(Project project)
    {
        var version = project.LatestConfirmedBriefVersion;
        if (version is not { Version: > 1 }) return project.CurrentBriefTitle;
        var source = string.IsNullOrWhiteSpace(version.CitedSource) ? "" : $" · {version.CitedSource}";
        var included = project.BriefSummary?.StartsWith(version.ChangeSummary, StringComparison.Ordinal) == true;
        return $"{project.CurrentBriefTitle}{source}" + (included ? "" : $"\n{version.ChangeSummary}");
    }

    private static int CurrentSourceIndex(Project project)
    {
        var version = project.LatestConfirmedBriefVersion;
        int index = Array.FindIndex(project.Attachments, f => f.Name == version?.CitedSource);
        if (index >= 0 || project.Attachments.Length == 0) return index;
        return version is { Version: > 1 } ? project.Attachments.Length - 1 : 0;
    }

    private void RevisedFileChanged(object sender, SelectionChangedEventArgs e) =>
        ShowTextExcerpt(RevisionNames.SelectedItem as BriefAttachment, RevisionExcerpt);

    private void CurrentFileChanged(object sender, SelectionChangedEventArgs e) =>
        ShowTextExcerpt(OriginalFiles.SelectedItem as BriefAttachment, CurrentExcerpt);

    private void UpdateRevisionSummary(object sender, TextChangedEventArgs e)
    {
        if (BriefRevisedSummaryBox == null || BriefRevisedSummaryBox.Text != generatedSummary) return;
        var change = BriefChangeSummaryBox.Text.Trim();
        generatedSummary = change.Length == 0 ? revisionBase : revisionBase.Length == 0 ? change :
            $"{change}\r\n\r\nEarlier instructions (unless changed above)\r\n{revisionBase}";
        if (revisedFiles.Count == 0)
        {
            var size = FootprintRevision.Compare(revisionBase, change);
            areaConflict = size?.ConflictingArea(change) == true;
            ChangePreview.Visibility = VisibleWhen(size != null);
            ChangePreview.Text = areaConflict ? $"{size!.AreaChange}. Check the stated area before drafting." : size?.AreaChange ?? "";
            if (size != null && !areaConflict)
                generatedSummary = $"{change}\r\n\r\n{size.Apply(revisionBase)}";
        }
        BriefRevisedSummaryBox.Text = generatedSummary;
        generatedSummary = BriefRevisedSummaryBox.Text;
    }

    private void AttachRevision(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var paths = ChooseBriefFiles("Choose revised files");
        if (paths.Length == 0) return "";
        var incoming = new ObservableCollection<BriefAttachment>();
        AttachFiles(incoming, paths,store.Connected);
        revisedFiles.Clear();
        foreach (var file in incoming) revisedFiles.Add(file);
        RevisionNames.ItemsSource = revisedFiles;
        RevisionNames.SelectedIndex = 0;
        RevisionRow.Visibility = VisibleWhen(revisedFiles.Count > 0);
        var sameName = revisedFiles.Select(f => ReplaceSource.Items.IndexOf(f.Name)).FirstOrDefault(i => i > 0);
        ReplaceSource.SelectedIndex = Math.Max(0, sameName);
        CompareRevision();
        return "";
    });

    private void RevisionSourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ReplaceSource.IsDropDownOpen || ReplaceSource.IsKeyboardFocusWithin) CompareRevision();
    }

    private int comparisonGeneration;
    private string? drawingChange;
    private bool comparingFiles, areaConflict;
    private IntakeFacts.Change[] changes = [];
    private FootprintRevision? footprint;

    private async void CompareRevision()
    {
        if (ProjectsGrid.SelectedItem is not Project project || revisedFiles.Count == 0) return;
        int generation = ++comparisonGeneration;
        drawingChange = null;
        var incoming = revisedFiles.ToArray();
        var summary = revisionBase;
        var selectedSource = ReplaceSource.SelectedIndex - 1;
        bool visual = IntakeFacts.NeedsVisualReview(incoming);
        RevisionReviewed.IsChecked = false;
        RevisionReviewed.Visibility = Visibility.Collapsed;
        ChangePreview.Visibility = Visibility.Visible;
        ChangePreview.Text = "Comparing with the current brief...";
        comparingFiles = true;
        areaConflict = false;
        ApplyChanges.Visibility = Visibility.Collapsed;
        changes = [];
        footprint = null;
        try
        {
            var result = await Task.Run(() =>
            {
                var revised = string.Join("\n", incoming.Select(ReadText));
                var baseline = IntakeFacts.Compare(summary, revised);
                var sources = selectedSource >= 0 && selectedSource < project.Attachments.Length
                    ? ReadText(project.Attachments[selectedSource])
                    : string.Join("\n", project.Attachments.Select(ReadText).Prepend(project.Brief));
                var original = IntakeFacts.Compare(sources, revised);
                var size = FootprintRevision.Compare(summary, revised, sources);
                var fields = baseline.Concat(original.Where(c => !baseline.Any(b => b.Field == c.Field)))
                    .Where(c => size == null || c.Field is not ("dimensions" or "width" or "depth")).ToArray();
                var additional = IntakeFacts.AdditionalFields(summary + "\n" + sources, revised);
                var drawings = new List<string>();
                if (visual)
                {
                    foreach (var file in incoming.Where(f => IntakeFacts.NeedsVisualReview([f])))
                    {
                        var prior = project.Attachments.FirstOrDefault(f => f.Name.Equals(file.Name, StringComparison.OrdinalIgnoreCase));
                        if (incoming.Length == 1 && selectedSource >= 0 && selectedSource < project.Attachments.Length)
                            prior = project.Attachments[selectedSource];
                        if (prior == null) drawings.Add($"{file.Name} · New file. Choose the file it replaces to compare drawings.");
                        else drawings.AddRange(DrawingComparison.Compare(prior, file).Select(line => $"{file.Name} · {line}"));
                    }
                }
                return (fields, size, additional, drawings, conflict: size?.ConflictingArea(revised) == true);
            });
            if (generation != comparisonGeneration || revisionProject != project.Id) return;
            changes = result.fields;
            footprint = result.size;
            areaConflict = result.conflict;
            var lines = changes.Select(c => $"{c.Field}: {c.Before} → {c.After}").ToList();
            if (footprint != null)
            {
                if (areaConflict) lines.Insert(0, "The stated area differs from the calculated area. Check the plan before applying.");
                lines.Insert(0, footprint.AreaChange);
                lines.Insert(0, footprint.SizeChange);
            }
            ApplyChanges.Visibility = VisibleWhen(lines.Count > 0);
            bool manual = visual || lines.Count == 0 || result.additional.Length > 0;
            RevisionReviewed.Visibility = VisibleWhen(manual);
            if (lines.Count == 0 && !visual) lines.Add("No matching text changes found. Verify the originals.");
            lines.AddRange(result.drawings);
            drawingChange = result.drawings.FirstOrDefault(s => s.Contains(" · Page ", StringComparison.Ordinal));
            if (visual) lines.Add("Compare originals in Preview. Check dimensions, removed items and page order.");
            lines.AddRange(result.additional);
            ChangePreview.Text = $"Current → {string.Join(", ", incoming.Select(f => f.Name))}\n" + string.Join("\n", lines);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (generation == comparisonGeneration)
            {
                RevisionReviewed.Visibility = Visibility.Visible;
                ChangePreview.Text = "Compare the files manually. Some text could not be read.";
            }
            System.Diagnostics.Debug.WriteLine(error);
        }
        finally
        {
            if (generation == comparisonGeneration) comparingFiles = false;
        }
    }

    private void UseChanges(object sender, RoutedEventArgs e)
    {
        var summary = BriefRevisedSummaryBox.Text;
        foreach (var change in changes)
        {
            int index = summary.IndexOf(change.Before, StringComparison.Ordinal);
            if (index >= 0 && summary.LastIndexOf(change.Before, StringComparison.Ordinal) == index &&
                (index == 0 || !char.IsLetterOrDigit(summary[index - 1])) &&
                (index + change.Before.Length == summary.Length || !char.IsLetterOrDigit(summary[index + change.Before.Length])))
                summary = summary.Remove(index, change.Before.Length).Insert(index, change.After);
            else
                summary = $"{change.Field}: {change.After}\r\n{summary}";
        }
        if (footprint != null) summary = footprint.Apply(summary);
        BriefRevisedSummaryBox.Text = summary;
        if (string.IsNullOrWhiteSpace(BriefChangeSummaryBox.Text))
        {
            var note = string.Join(", ", changes.Select(c => $"{c.Field}: {c.Before} → {c.After}"));
            if (footprint != null) note = $"{footprint.SizeChange}, {footprint.AreaChange}, {note}".TrimEnd(' ', ',');
            BriefChangeSummaryBox.Text = note[..Math.Min(200, note.Length)];
        }
        ApplyChanges.Visibility = Visibility.Collapsed;
        BriefRevisedSummaryBox.Focus();
    }

    private void ClearRevision(object sender, RoutedEventArgs e)
    {
        ++comparisonGeneration;
        drawingChange = null;
        comparingFiles = areaConflict = false;
        RevisionReviewed.IsChecked = false;
        RevisionReviewed.Visibility = Visibility.Collapsed;
        ChangePreview.Visibility = ApplyChanges.Visibility = Visibility.Collapsed;
        changes = [];
        footprint = null;
        revisedFiles.Clear();
        RevisionRow.Visibility = Visibility.Collapsed;
        ReplaceSource.SelectedIndex = 0;
    }

    private void OpenRevision(object sender, RoutedEventArgs e)
    {
        OpenAdminProjectTab(BriefHistoryPanel);
        ProposeBriefChangeExpander.IsExpanded = true;
        Dispatcher.InvokeAsync(() => ProposeBriefChangeExpander.BringIntoView());
    }

    private void ShowArchivedAnalysis(object sender, RoutedEventArgs e)
    {
        if (BriefHistoryList.SelectedItem is BriefVersion { ArchivedAnalysis: { } analysis } version)
            new BriefAnalysisWindow(analysis, version.SourceText ?? version.Summary, version.Attachments ?? [], null)
                { Owner = this }.ShowDialog();
    }

    private void SaveHistoryFile(object sender, RoutedEventArgs e)
    {
        if (VersionFiles.SelectedItem is BriefAttachment file) SaveAttachment(file, "Save version file");
    }

    private void LoadAdminMemory(Project? selected, Guid? selectVersionId = null)
    {
        var project = store.Projects.FirstOrDefault(item => item.Id == selected?.Id);
        if (MemoryKindBox.ItemsSource is null)
        {
            MemoryKindBox.ItemsSource = Enum.GetValues<MemoryItemKind>();
            MemoryKindBox.SelectedItem = MemoryItemKind.ClientInstruction;
        }
        if (MemoryStateBox.ItemsSource is null)
        {
            MemoryStateBox.ItemsSource = Enum.GetValues<MemoryItemState>();
            MemoryStateBox.SelectedItem = MemoryItemState.Confirmed;
        }

        if (revisionProject != project?.Id)
        {
            revisionProject = project?.Id;
            ClearRevision(this, new RoutedEventArgs());
            BriefChangeSummaryBox.Clear();
            BriefCitedSourceBox.Clear();
            BriefAffectedOutputsBox.Clear();
        }
        if (project is null)
        {
            ScopeChangeReviewBanner.Visibility = Visibility.Collapsed;
            BriefHistoryList.ItemsSource = null;
            BriefDiffBox.Text = "";
            ConfirmBriefVersionButton.IsEnabled = false;
            MemoryItemsList.ItemsSource = null;
            return;
        }

        ScopeChangeReviewBanner.Visibility = VisibleWhen(project.ReviewFlaggedForScopeChange);
        ScopeChangeReviewBanner.Text = project.ReviewFlaggedForScopeChange
            ? $"Flagged for review: {project.ScopeChangeReviewReason ?? "Scope changed after prior final approval."}"
            : "";

        var previousChoice = ReplaceSource.SelectedItem;
        ReplaceSource.ItemsSource = new[] { "Add alongside current files" }.Concat(project.Attachments.Select(f => f.Name)).ToArray();
        ReplaceSource.SelectedIndex = previousChoice == null ? 0 : Math.Max(0, ReplaceSource.Items.IndexOf(previousChoice));
        CurrentVersionLabel.Text = project.CurrentBriefTitle;
        var versions = (project.BriefVersions ?? []).OrderByDescending(v => v.Version).ToArray();
        BriefHistoryList.ItemsSource = versions;
        BriefHistoryList.SelectedItem = selectVersionId.HasValue
            ? versions.FirstOrDefault(v => v.Id == selectVersionId.Value) ?? versions.FirstOrDefault()
            : versions.FirstOrDefault();

        if (revisedFiles.Count == 0 && string.IsNullOrWhiteSpace(BriefChangeSummaryBox.Text))
        {
            BriefRevisedSummaryBox.Text = string.IsNullOrWhiteSpace(project.BriefSummary) ? project.Brief : project.BriefSummary;
            revisionBase = generatedSummary = BriefRevisedSummaryBox.Text;
        }
        MemoryItemsList.ItemsSource = (project.MemoryItems ?? []).OrderByDescending(i => i.UpdatedAt).ToArray();
    }

    private void BriefHistorySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ArchivedAnalysisButton.Visibility = VersionFileRow.Visibility = Visibility.Collapsed;
        if (ProjectsGrid.SelectedItem is not Project selected || BriefHistoryList.SelectedItem is not BriefVersion current)
        {
            BriefDiffBox.Text = "";
            ConfirmBriefVersionButton.IsEnabled = false;
            return;
        }

        var project = store.Projects.FirstOrDefault(item => item.Id == selected.Id);
        var previous = project?.BriefVersions?
            .Where(v => current.BasedOnVersion is int basis ? v.Version == basis :
                v.Version < current.Version && v.Status != BriefVersionStatus.Proposed)
            .OrderByDescending(v => v.Version)
            .FirstOrDefault();

        VersionFiles.ItemsSource = current.Attachments;
        VersionFiles.SelectedIndex = 0;
        VersionFileRow.Visibility = VisibleWhen(current.Attachments?.Length > 0);
        BriefDiffBox.Text = DemoStore.CompareBriefVersions(previous, current);
        ArchivedAnalysisButton.Visibility = VisibleWhen(current.ArchivedAnalysis != null);
        if (!string.IsNullOrWhiteSpace(current.SourceText) && current.SourceText != current.Summary)
            BriefDiffBox.Text += $"\n\nOriginal text\n{current.SourceText}";
        ConfirmBriefVersionButton.IsEnabled = current.Status == BriefVersionStatus.Proposed;
    }

    private void ProposeBriefChange(object sender, RoutedEventArgs e) =>
        WithFiles((ProjectsGrid.SelectedItem as Project)?.Id,revisedFiles,() =>
    {
        if (ProjectsGrid.SelectedItem is not Project project)
            return "";
        var change = BriefChangeSummaryBox.Text.Trim();
        if (comparingFiles) throw new ArgumentException("Wait for the brief comparison to finish.");
        if (RevisionReviewed.Visibility == Visibility.Visible && RevisionReviewed.IsChecked != true)
            throw new ArgumentException("Preview the revised files and confirm your review before drafting.");
        if (areaConflict && revisedFiles.Count == 0 && BriefRevisedSummaryBox.Text == generatedSummary)
            throw new ArgumentException("Check the footprint area in your change note or edit the revised summary.");
        if (areaConflict && ApplyChanges.Visibility == Visibility.Visible && BriefRevisedSummaryBox.Text == generatedSummary)
            throw new ArgumentException("Review the area conflict. Apply the calculated area or edit the summary before drafting.");
        if (footprint != null && ApplyChanges.Visibility == Visibility.Visible && BriefRevisedSummaryBox.Text == generatedSummary)
        {
            UseChanges(sender, e);
            change = BriefChangeSummaryBox.Text.Trim();
        }
        if (change.Length == 0 && revisedFiles.Count > 0)
        {
            change = drawingChange ?? $"Updated {string.Join(", ", revisedFiles.Select(f => f.Name))}";
            if (change.Length > 200) change = change[..197] + "...";
        }
        var proposed = store.ProposeBriefChange(
            project.Id,
            change,
            string.IsNullOrWhiteSpace(BriefRevisedSummaryBox.Text) ? change : BriefRevisedSummaryBox.Text,
            BriefCitedSourceBox.Text,
            revisedFiles,
            account,
            BriefAffectedOutputsBox.Text, replacesFile: ReplaceSource.SelectedIndex > 0 ? ReplaceSource.SelectedItem as string : null);
        ClearRevision(sender, e);
        BriefChangeSummaryBox.Text = "";
        BriefCitedSourceBox.Text = "";
        BriefAffectedOutputsBox.Text = "";
        ProposeBriefChangeExpander.IsExpanded = false;
        LoadAdminMemory(project, proposed.Id);
        Dispatcher.InvokeAsync(() => ConfirmBriefVersionButton.BringIntoView());
        return $"Drafted brief v{proposed.Version} (Proposed).";
    });

    private void ConfirmSelectedBriefVersion(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        if (ProjectsGrid.SelectedItem is not Project project || BriefHistoryList.SelectedItem is not BriefVersion version)
            return "";
        var confirmed = store.ConfirmBriefVersion(project.Id, version.Id, account);
        arabicPreparation.Prepare(store.Projects.First(p=>p.Id==project.Id));
        projectSummaryDrafts.Remove(project.Id);
        currentProjectSummary = null;
        RefreshAssignmentProjects(project.Id);
        LoadAdminMemory(project, confirmed.Id);
        return $"Confirmed brief v{confirmed.Version}. Current files and summary updated.";
    });

    private void AddProjectMemoryItem(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        if (ProjectsGrid.SelectedItem is not Project project)
            return "";
        var kind = MemoryKindBox.SelectedItem is MemoryItemKind k ? k : MemoryItemKind.ClientInstruction;
        var state = MemoryStateBox.SelectedItem is MemoryItemState s ? s : MemoryItemState.Confirmed;
        store.AddMemoryItem(project.Id, MemoryTopicBox.Text, MemoryStatementBox.Text, state, kind, null, null, account);
        MemoryTopicBox.Text = "";
        MemoryStatementBox.Text = "";
        LoadAdminMemory(project);
        return "Project memory item saved.";
    });
}
