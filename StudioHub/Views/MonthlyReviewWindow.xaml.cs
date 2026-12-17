using System.ComponentModel;
using System.IO;
using System.Windows;

namespace StudioHub;

public partial class MonthlyReviewWindow : Window
{
    private const string Unrated = "—";
    private sealed class Rating(string initial) : INotifyPropertyChanged
    {
        private string value = initial.Length == 0 ? Unrated : initial;
        public string Value
        {
            get => value;
            set
            {
                if (value == null || value == this.value) return;
                this.value = value;
                PropertyChanged?.Invoke(this, new(nameof(Value)));
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class ReviewRow(ReviewEdit original, Project project, string member, Rating rating)
    {
        public string Title => project.Title;
        public string Subtitle => $"{project.Id} · {project.ClientLabel}";
        public string Member => member;
        public string[] Options { get; } = [Unrated, "Positive", "Negative"];
        public Rating Rating => rating;
        public string Notes { get; set; } = original.Notes;
        public ReviewEdit Edit => original with { Feedback = Rating.Value == Unrated ? "" : Rating.Value, Notes = Notes };
        public bool Changed => Edit != original;
    }

    private readonly DemoStore store;
    private readonly DemoAccount actor;
    private readonly MonthlyReportFilter filter;
    private readonly ReviewRow[] rows;
    private readonly Dictionary<string, Rating> ratings = [];
    private bool saved;

    internal MonthlyReviewWindow(DemoStore store, DemoAccount actor, MonthlyReportFilter filter)
    {
        this.store = store;
        this.actor = actor;
        this.filter = filter;
        InitializeComponent();
        bool team = filter.Kind == MonthlyReportKind.Team;
        Heading.Text = $"{(team ? "Team performance" : "Pipeline")}   ·   {filter.Month:MMMM yyyy}";
        Member.Visibility = team ? Visibility.Visible : Visibility.Collapsed;
        Help.Text = "Client feedback is shared across both reports for this month. " +
            (team ? "Notes apply only to this team member and project." : "Notes appear only in the pipeline.");
        var projects = store.Projects.ToDictionary(project => project.Id);
        rows = store.BuildMonthlyReport(actor, filter).Rows.DistinctBy(row => (row.ProjectId, row.GroupKey))
            .Select(row =>
            {
                var edit = new ReviewEdit(row.ProjectId, team ? row.GroupKey : "", row.Values[^2], row.Values[^1]);
                if (!ratings.TryGetValue(row.ProjectId, out var rating))
                {
                    ratings.Add(row.ProjectId, rating = new Rating(edit.Feedback));
                    rating.PropertyChanged += (_, _) => UpdateTotals();
                }
                return new ReviewRow(edit, projects[row.ProjectId], team ? store.PersonName(row.GroupKey) : "", rating);
            }).OrderBy(row => row.Member).ThenBy(row => row.Title).ToArray();
        Reviews.ItemsSource = rows;
        UpdateTotals();
        Closing += (_, e) =>
        {
            if (!saved && rows.Any(row => row.Changed))
                e.Cancel = MessageBox.Show(this, "Discard unsaved feedback and notes?", "Feedback and notes",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes;
        };
    }

    private void UpdateTotals()
    {
        int positive = ratings.Values.Count(item => item.Value == "Positive");
        int negative = ratings.Values.Count(item => item.Value == "Negative");
        int pending = ratings.Count - positive - negative;
        Totals.Text = $"{ratings.Count} projects    ·    {positive} positive    ·    {negative} negative    ·    {pending} missing";
        Status.Text = pending == 0 ? "All projects have feedback." : "";
    }

    private void Filter(object sender, RoutedEventArgs e) =>
        Reviews.ItemsSource = Missing.IsChecked == true ? rows.Where(row => row.Rating.Value == Unrated).ToArray() : rows;

    private void Save(object sender, RoutedEventArgs e)
    {
        try
        {
            store.SaveMonthlyReviews(actor, filter, rows.Where(row => row.Changed).Select(row => row.Edit).ToArray());
            saved = true;
            DialogResult = true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        { Status.Text = error.Message; }
    }
}
