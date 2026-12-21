using System.Windows;

namespace StudioHub;

public partial class MainWindow
{
    private void ApplyPermissions()
    {
        void Gate(P permission, params FrameworkElement[] controls)
        {
            if (account.Can(permission)) return;
            foreach (var element in controls)
            {
                element.Visibility = Visibility.Collapsed;
                element.IsVisibleChanged += (_, _) =>
                {
                    if (element.IsVisible) element.Visibility = Visibility.Collapsed;
                };
            }
        }

        // A single destination, including custom roles without Team or Accounting.
        var export = !account.Can(P.AttendanceExport) ? null
            : account.Can(P.Team) ? GateExportAttendanceWorkbook13
            : account.Can(P.Finance) ? GateExportAttendanceWorkbook16
            : AttendanceExportNav;
        AttendanceExportNav.Visibility = VisibleWhen(export == AttendanceExportNav);
        GateExportAttendanceWorkbook13.Visibility = VisibleWhen(export == GateExportAttendanceWorkbook13);
        GateExportAttendanceWorkbook16.Visibility = VisibleWhen(export == GateExportAttendanceWorkbook16);

        // Guard the whole editor when all its actions require the same permission.
        Gate(P.Intake, HomeNew, CreateProjectButton, NewProjectButton);
        Gate(P.Agenda, GateOpenCalendar0);
        Gate(P.Rules, GateEditAdviserRules1);
        Gate(P.Assign, SuggestLeadButton, UseLeadSuggestionButton, DismissAdviceButton,
            SaveCreativeRouteButton, ConfirmCreativeScheduleButton, GateSaveAssignment2,
            EditDeadlineButton);
        Gate(P.Deliver, DesignerFinalShortcut, SubmitFinalButton, DesignerFinalPanel);
        Gate(P.SendCheckups, GateAddCheckupFiles3, GateAddCheckupFolder4, SendCheckupButton);
        Gate(P.ReviewCreative, ApproveCreativeButton, ReturnCreativeButton);
        Gate(P.SubmitCreative, AttachDesignerBriefButton, GateAddCreativeFiles8, GateAddCreativeFolder9,
            SubmitCreativeButton);
        Gate(P.Contracts, BulkContractsButton, ProjectContractButton);
        Gate(P.Meetings, GateOpenProjectMeetings10);
        Gate(P.Brief, GenerateProjectSummaryButton, SaveProjectSummaryButton, ProposeBriefChangeButton,
            ReplaceBriefButton);
        Gate(P.ConfirmBrief, ConfirmBriefVersionButton);
        Gate(P.Memory, AddMemoryItemButton);
        Gate(P.ReviewCheckups, ApproveCheckupButton, SendBackCheckupButton);
        Gate(P.ClientFeedback, OpenClientRevisionButton, SendClientFeedbackButton);
        Gate(P.EditTeam, SaveTeamProfileButton);
        Gate(P.ManageMeetings, NewMeetingButton, SaveMeetingDraftButton, ConfirmMeetingButton,
            CancelMeetingButton, GateImportMeetingNotes14, DraftMinutesButton, GateSaveMinutesDraft15,
            ConfirmMinutesButton, AssignMeetingActionButton);
        Gate(P.ApproveLeave, ApproveLeaveButton, DeclineLeaveButton, TeamLeavePanel);
        Gate(P.FinanceExport, GateExportAccountingCsv17, GateDownloadInvoicePdf18);
        Gate(P.Updates, PostUpdatePanel);
        Gate(P.ScheduleCheckups, CheckpointSchedulePanel);
        if (!account.Can(P.EditTeam))
            foreach (var field in new UIElement[] { TeamRolesBox, TeamActiveBox, TeamDepartmentBox, TeamLevelBox,
                TeamSkillsBox, TeamExperienceBox, TeamNameBox, TeamContactBox })
                field.IsEnabled = false;
    }
}
