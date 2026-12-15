using System.Globalization;
using System.IO;
using System.Text;

namespace StudioHub;

internal static class AccountingCsv
{
    internal static void Write(string path, IReadOnlyList<Project> projects)
    {
        using var writer = new StreamWriter(path, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        writer.NewLine = "\r\n";
        writer.WriteLine("Project ID,Project,Client or agency,Region,Status,Lead,Received date,Initial deadline,Currency,Total fee,Paid amount,Remaining amount,Submitted on,Delivered on,Credits");
        foreach (var project in projects)
        {
            writer.WriteLine(string.Join(",",
                Text(project.Id), Text(project.Title), Text(project.Client), Text(project.Region),
                Text(project.Status), Text(project.Lead), Date(project.Received),
                Date(project.InitialDeadline ?? project.Due), Text(project.EffectiveCurrency),
                Amount(project.EffectiveFee), Amount(project.EffectiveFee.HasValue || project.EffectivePaid != 0m ? project.EffectivePaid : null),
                Amount(project.RemainingAmount), Date(project.SubmittedOn), Date(project.DeliveredOn), Amount(project.EffectiveCredits)));
        }

        foreach (var total in CurrencyTotals.Calculate(projects))
        {
            writer.WriteLine(string.Join(",", "", Text("Monthly total"), "", "", "", "", "", "",
                Text(total.Currency), Amount(total.Fees), Amount(total.Paid), Amount(total.Remaining), "", "", Amount(total.Credits)));
        }
    }

    private static string Date(DateOnly? value) => value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
    private static string Amount(decimal? value) => value?.ToString("0.00", CultureInfo.InvariantCulture) ?? "";

    internal static string Text(string? value)
    {
        value ??= "";
        char firstContent = value.TrimStart().FirstOrDefault();
        if (firstContent is '=' or '+' or '-' or '@' || value.FirstOrDefault() is '\t' or '\r' or '\n')
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
