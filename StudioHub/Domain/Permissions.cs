global using P = StudioHub.Permission;

namespace StudioHub;

[Flags]
internal enum Permission : long
{
    None = 0,
    Projects = 1L << 0, Intake = 1L << 1, Assign = 1L << 2, Brief = 1L << 3,
    Updates = 1L << 4, ReviewFinal = 1L << 5, ReviewCheckups = 1L << 6,
    ClientFeedback = 1L << 7, Agencies = 1L << 8, Contracts = 1L << 9,
    Team = 1L << 10, EditTeam = 1L << 11, // Bit 12 reserved for the retired Capacity page.
    Attendance = 1L << 13, AttendanceExport = 1L << 14, Leave = 1L << 15, ApproveLeave = 1L << 16,
    Agenda = 1L << 17, StudioAgenda = 1L << 18, Meetings = 1L << 19, ManageMeetings = 1L << 20,
    Work = 1L << 21, Deliver = 1L << 22, Downloads = 1L << 23,
    Checkups = 1L << 24, SendCheckups = 1L << 25, RequestCheckups = 1L << 26,
    Creative = 1L << 27, SubmitCreative = 1L << 28, ReviewCreative = 1L << 29,
    Finance = 1L << 30, Fees = 1L << 31, Quotes = 1L << 32, Invoices = 1L << 33,
    Payments = 1L << 34, Void = 1L << 35, FinanceExport = 1L << 36,
    Reports = 1L << 37, FinanceReports = 1L << 38, Reviews = 1L << 39, Snapshots = 1L << 40,
    ReportExport = 1L << 41, Notifications = 1L << 42, Rules = 1L << 43,
    ScheduleCheckups = 1L << 44, Holds = 1L << 45, Memory = 1L << 46, ConfirmBrief = 1L << 47, ReviewDepartures = 1L << 48, AssignedFinalReview = 1L << 49
}

internal static class Permissions
{
    internal static readonly (string Group, P Key, string Label, P Parent)[] List =
    [
        ("Projects", P.Projects, "View all studio projects", P.None),
        ("Projects", P.Intake, "Create projects", P.None),
        ("Projects", P.Assign, "Assign work and edit deadlines", P.Projects),
        ("Projects", P.Rules, "Manage assignment rules", P.Assign),
        ("Projects", P.Brief, "Edit briefs and summaries", P.Projects),
        ("Projects", P.ConfirmBrief, "Confirm brief versions", P.Projects),
        ("Projects", P.Memory, "Add project memory", P.Projects),
        ("Projects", P.Updates, "Post project updates", P.Projects),
        ("Projects", P.ReviewFinal, "Review final submissions", P.Projects),
        ("Projects", P.ScheduleCheckups, "Schedule project checkpoints", P.Projects),
        ("Projects", P.ReviewCheckups, "Review checkpoints", P.Projects),
        ("Projects", P.ClientFeedback, "Record client feedback", P.Projects),
        ("Projects", P.Agencies, "Manage agencies", P.None),
        ("Projects", P.Contracts, "Manage contracts", P.Projects),
        ("People", P.Team, "View team profiles", P.None),
        ("People", P.EditTeam, "Edit profiles and availability", P.Team),
        ("People", P.Attendance, "Record own attendance", P.None),
        ("People", P.ReviewDepartures, "Approve departure corrections", P.None),
        ("People", P.AttendanceExport, "Export team attendance", P.None),
        ("People", P.Leave, "View and request days off", P.None),
        ("People", P.ApproveLeave, "Manage team leave", P.Leave),
        ("Calendar", P.Agenda, "View personal agenda", P.None),
        ("Calendar", P.StudioAgenda, "View studio agenda", P.Agenda),
        ("Calendar", P.Meetings, "View invited meetings", P.None),
        ("Calendar", P.ManageMeetings, "Manage studio meetings", P.Meetings),
        ("Calendar", P.Notifications, "Receive notifications", P.None),
        ("Production", P.Work, "View assigned design work", P.None),
        ("Production", P.Deliver, "Submit final files", P.Work),
        ("Production", P.Downloads, "Auto-download assignments", P.Work),
        ("Production", P.Checkups, "View assigned checkpoints", P.Work),
        ("Production", P.SendCheckups, "Deliver checkpoints", P.Checkups),
        ("Production", P.RequestCheckups, "Request checkpoints from direct reports", P.None),
        ("Production", P.AssignedFinalReview, "Review assigned final submissions", P.None),
        ("Production", P.Creative, "View creative handoffs", P.None),
        ("Production", P.SubmitCreative, "Submit assigned creative work", P.Creative),
        ("Production", P.ReviewCreative, "Review creative work", P.Creative),
        ("Accounting", P.Finance, "View financial records", P.None),
        ("Accounting", P.Fees, "Edit opening figures", P.Finance),
        ("Accounting", P.Quotes, "Manage quotations", P.Finance),
        ("Accounting", P.Invoices, "Record invoices", P.Finance),
        ("Accounting", P.Payments, "Record transactions", P.Finance),
        ("Accounting", P.Void, "Void finance records", P.Finance),
        ("Accounting", P.FinanceExport, "Export accounting and invoice PDFs", P.Finance),
        ("Reports", P.Reports, "View studio reports", P.None),
        ("Reports", P.FinanceReports, "View financial reports", P.None),
        ("Reports", P.Reviews, "Edit monthly feedback and notes", P.Reports),
        ("Reports", P.Holds, "Record project holds", P.Reports),
        ("Reports", P.Snapshots, "Save and revise available reports", P.None),
        ("Reports", P.ReportExport, "Export available reports", P.None)
    ];

    internal static P Defaults(DemoRole role)
    {
        const P common = P.Attendance | P.Agenda | P.Meetings | P.Notifications | P.Leave;
        return role switch
        {
            DemoRole.Admin => common | P.Projects | P.Intake | P.Assign | P.Rules | P.Brief | P.ConfirmBrief |
                P.Memory | P.Updates | P.ReviewFinal | P.ScheduleCheckups | P.ReviewCheckups | P.ClientFeedback |
                P.Agencies | P.Contracts | P.Team | P.EditTeam | P.ApproveLeave | P.ReviewDepartures | P.AttendanceExport |
                P.StudioAgenda | P.ManageMeetings | P.Creative | P.ReviewCreative | P.Reports | P.Reviews |
                P.Snapshots | P.ReportExport | P.Holds,
            DemoRole.Accountant => common | P.Finance | P.Fees | P.Quotes | P.Invoices | P.Payments | P.Void |
                P.FinanceExport | P.FinanceReports | P.Reports | P.Snapshots | P.ReportExport | P.StudioAgenda | P.AttendanceExport,
            DemoRole.Designer => common | P.Work | P.Deliver | P.Downloads | P.Checkups | P.SendCheckups | P.RequestCheckups,
            DemoRole.Creative => common | P.AssignedFinalReview | P.Creative | P.SubmitCreative,
            DemoRole.Reviewer => common | P.AssignedFinalReview | P.Creative | P.ReviewCreative,
            _ => P.None
        };
    }

    internal static P Normalize(P selected)
    {
        var result = P.None;
        foreach (var (_, key, _, parent) in List)
            if (selected.HasFlag(key) && result.HasFlag(parent)) result |= key;
        return result;
    }
}
