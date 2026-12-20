using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace StudioHub;

public partial class BriefAnalysisWindow : Window
{
    private sealed record FindingRow(int Index, BriefFinding Finding, BriefCoverage Coverage)
    {
        public string Category => Finding.Category;
        public string Label => Finding.Label;
        public string Source => Coverage.Source;
    }

    private BriefAnalysis analysis;
    private readonly string brief;
    private readonly IReadOnlyList<BriefAttachment> attachments;
    private readonly Action<BriefAnalysis, BriefAnalysis>? confirm;

    internal BriefAnalysisWindow(BriefAnalysis analysis, string brief, IReadOnlyList<BriefAttachment> attachments,
        Action<BriefAnalysis, BriefAnalysis>? confirm)
    {
        this.analysis = analysis;
        this.brief = brief;
        this.attachments = attachments;
        this.confirm = confirm;
        InitializeComponent();
        CoverageTitle.Text = analysis.CoverageLabel;
        CoverageGrid.ItemsSource = analysis.Sources;
        CoverageGrid.SelectedIndex = 0;
        LoadFindings(0);
        if (FindingsGrid.Items.Count == 0)
            CoverageTab.IsSelected = true;
        var warnings = analysis.Warnings.Concat(analysis.Missing.Select(item => $"Missing or unclear · {item}"))
            .Concat(analysis.Conflicts.Select(item => $"Conflict · {item}"))
            .Concat((analysis.Questions ?? []).Select(item => $"Question for the client · {item}")).ToArray();
        AnalysisWarnings.Text = warnings.Length == 0 ? "No warnings or gaps were reported." : string.Join("\n\n", warnings);
    }

    private void LoadFindings(int selectedIndex)
    {
        var sources = analysis.Sources.ToDictionary(item => item.Id);
        FindingsGrid.ItemsSource = analysis.Findings.Select((item, index) => (item, index))
            .Where(entry => sources.ContainsKey(entry.item.SourceId))
            .Select(entry => new FindingRow(entry.index, entry.item, sources[entry.item.SourceId])).ToArray();
        FindingsGrid.SelectedIndex = FindingsGrid.Items.Count == 0 ? -1 : Math.Clamp(selectedIndex, 0, FindingsGrid.Items.Count - 1);
    }

    private void FindingChanged(object sender, SelectionChangedEventArgs e)
    {
        var row = FindingsGrid.SelectedItem as FindingRow;
        FindingStatement.Text = row?.Finding.Statement ?? "";
        FindingExcerpt.Text = row is null ? "" : (row.Finding.ImageEvidence ? "Qwen image reading · Verify visually\n" : "")
            + row.Finding.Excerpt;
        OpenFindingSourceButton.IsEnabled = row is not null;
        ConfirmFindingDateButton.Visibility = confirm is not null && row?.Finding is { Date: not null, Confirmed: false }
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CoverageChanged(object sender, SelectionChangedEventArgs e) =>
        OpenCoverageSourceButton.IsEnabled = CoverageGrid.SelectedItem is BriefCoverage;

    private void OpenFindingSource(object sender, RoutedEventArgs e)
    {
        if (FindingsGrid.SelectedItem is FindingRow finding)
            OpenSource(finding.Coverage);
    }

    private void OpenCoverageSource(object sender, RoutedEventArgs e)
    {
        if (CoverageGrid.SelectedItem is BriefCoverage source)
            OpenSource(source);
    }

    private async void OpenSource(BriefCoverage source)
    {
        AnalysisStatusText.Text = "Opening the original source…";
        try
        {
            await BriefSourcePreview.OpenAsync(this, source.Source, brief, attachments, source.Location);
            AnalysisStatusText.Text = "";
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AnalysisStatusText.Text = $"This source could not be previewed. {error.Message}";
        }
    }

    private void ConfirmFindingDate(object sender, RoutedEventArgs e)
    {
        if (confirm is null || FindingsGrid.SelectedItem is not FindingRow { Finding: { Date: not null, Confirmed: false } } row)
            return;
        var findings = analysis.Findings.ToArray();
        findings[row.Index] = row.Finding with { Confirmed = true };
        var updated = analysis with { Findings = findings };
        try
        {
            confirm(analysis, updated);
            analysis = updated;
            LoadFindings(FindingsGrid.SelectedIndex);
            AnalysisStatusText.Text = "Date confirmed in the brief analysis. Project and checkpoint schedules are edited separately.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            AnalysisStatusText.Text = error.Message;
        }
    }
}
