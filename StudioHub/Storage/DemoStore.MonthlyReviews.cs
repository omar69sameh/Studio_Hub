using System.IO;
using System.Text.Json;

namespace StudioHub;

internal sealed record ReviewEdit(string ProjectId, string PersonId, string Feedback, string Notes);
internal sealed record MonthlyReview(DateOnly Month, string ProjectId, string Feedback, string PipelineNotes,
    Dictionary<string, string> TeamNotes);

internal sealed partial class DemoStore
{
    private string ReviewsPath => filePath + ".monthly-reviews.json";

    internal bool CanReviewMonth(DemoAccount actor) => actor.Can(P.Reviews) && Accounts.Contains(actor);

    private Dictionary<(DateOnly Month, string Project), MonthlyReview> ReadReviews()
    {
        if (!File.Exists(ReviewsPath)) return [];
        try
        {
            using var file = File.OpenRead(ReviewsPath);
            var reviews = JsonSerializer.Deserialize<MonthlyReview[]>(file, JsonOptions)
                ?? throw new IOException("The monthly review file is empty.");
            return reviews.ToDictionary(item => (item.Month, item.ProjectId));
        }
        catch (JsonException error) { throw new IOException("Unable to read monthly reviews.", error); }
    }

    internal void SaveMonthlyReviews(DemoAccount actor, MonthlyReportFilter filter, ReviewEdit[] edits)
    {
        if (!CanReviewMonth(actor) || filter.Kind is not (MonthlyReportKind.Team or MonthlyReportKind.Pipeline))
            throw new ArgumentException("Only Ziad and Rashidi can edit monthly reviews.");
        var team = filter.Kind == MonthlyReportKind.Team;
        var allowed = BuildMonthlyReport(actor, filter).Rows.Select(row => (row.ProjectId, team ? row.GroupKey : "")).ToHashSet();
        var reviews = ReadReviews();
        var events = new List<(string Title, FieldChange[] Fields)>();
        foreach (var group in edits.GroupBy(edit => edit.ProjectId))
        {
            var feedback = group.First().Feedback;
            if (feedback is not ("" or "Positive" or "Negative") || group.Any(edit => edit.Feedback != feedback ||
                !allowed.Contains((edit.ProjectId, edit.PersonId)) || edit.Notes.Length > 32000) ||
                group.DistinctBy(edit => edit.PersonId).Count() != group.Count())
                throw new ArgumentException("Check the selected projects, feedback and notes.");
            var key = (filter.Month, group.Key);
            var review = reviews.GetValueOrDefault(key) ?? new MonthlyReview(filter.Month, group.Key, "", "", []);
            var changes = new List<FieldChange>();
            if (feedback != review.Feedback)
                changes.Add(new("Client feedback", review.Feedback, feedback));
            foreach (var edit in group)
            {
                var previous = team ? review.TeamNotes.GetValueOrDefault(edit.PersonId, "") : review.PipelineNotes;
                if (previous == edit.Notes) continue;
                changes.Add(new(team ? $"Team notes · {PersonName(edit.PersonId)} ({edit.PersonId})" : "Pipeline notes",
                    previous, edit.Notes));
                if (!team) review = review with { PipelineNotes = edit.Notes };
                else if (edit.Notes.Length == 0) review.TeamNotes.Remove(edit.PersonId);
                else review.TeamNotes[edit.PersonId] = edit.Notes;
            }
            if (changes.Count == 0) continue;
            reviews[key] = review with { Feedback = feedback };
            var project = Projects.Single(project => project.Id == group.Key);
            events.Add(($"{filter.Kind} review · {filter.Month:MMM yyyy} · {project.Id} · {project.Title}", changes.ToArray()));
        }
        if (events.Count == 0) return;
        WriteData(ReviewsPath, reviews.Values.ToArray());
        foreach (var item in events) Audit(item.Title, actor.PersonId, item.Fields);
    }

    private MonthlyReport WithMonthlyReviews(MonthlyReport report, MonthlyReportFilter filter)
    {
        var reviews = ReadReviews();
        var rows = report.Rows.Select(row =>
        {
            var item = reviews.GetValueOrDefault((filter.Month, row.ProjectId));
            var notes = filter.Kind == MonthlyReportKind.Team ? item?.TeamNotes.GetValueOrDefault(row.GroupKey) : item?.PipelineNotes;
            return row with { Values = [.. row.Values, item?.Feedback ?? "", notes ?? ""] };
        }).ToArray();
        var overview = report.Overview!;
        var groups = overview.Groups.Select(group =>
        {
            var ratings = rows.Where(row => row.GroupKey.Equals(group.Key, StringComparison.OrdinalIgnoreCase))
                .DistinctBy(row => row.ProjectId).Select(row => row.Values[^2]).Where(value => value.Length > 0).ToArray();
            string Percent(string rating) => ratings.Length == 0 ? "—" : $"{100.0 * ratings.Count(value => value == rating) / ratings.Length:0.#}%";
            return group with { Rates = [.. group.Rates, Percent("Positive"), Percent("Negative")] };
        }).ToArray();
        return report with
        {
            Rows = rows, Columns = [.. report.Columns, "Client feedback", "Additional notes"],
            Overview = overview with { Groups = groups, Columns = [.. overview.Columns, "Positive", "Negative"],
                Guide = overview.Guide + " Feedback percentages exclude unrated projects." }
        };
    }
}
