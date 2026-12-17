using System.Windows;

namespace StudioHub;

public partial class MainWindow
{
    private void ApplyPermissions()
    {
        void Gate(P permission, FrameworkElement element)
        {
            if (account.Can(permission)) return;
            element.Visibility = Visibility.Collapsed;
            element.IsVisibleChanged += (_, _) =>
            {
                if (element.IsVisible) element.Visibility = Visibility.Collapsed;
            };
        }

        AttendanceExportNav.Visibility = VisibleWhen(account.Can(P.AttendanceExport) && !account.Can(P.Team) && !account.Can(P.Finance) && !account.Can(P.Capacity));
        Gate(P.ReviewFinal, OverviewApprove);
        Gate(P.ReviewFinal, OverviewReturn);
        Gate(P.Intake, HomeNew);
        Gate(P.Agenda, GateOpenCalendar0);
        Gate(P.Intake, CreateProjectButton);
        Gate(P.Rules, GateEditAdviserRules1);
        Gate(P.Assign, SuggestLeadButton);
        Gate(P.Assign, UseLeadSuggestionButton);
        Gate(P.Assign, DismissAdviceButton);
        Gate(P.Assign, SaveCreativeRouteButton);
        Gate(P.Assign, ConfirmCreativeScheduleButton);
        Gate(P.Assign, GateSaveAssignment2);
        Gate(P.Deliver, DesignerFinalShortcut);
        Gate(P.SendCheckups, GateAddCheckupFiles3);
        Gate(P.SendCheckups, GateAddCheckupFolder4);
        Gate(P.SendCheckups, SendCheckupButton);
        Gate(P.Deliver, GateAddFinalFiles5);
        Gate(P.Deliver, GateUseDesktopFinal6);
        Gate(P.Deliver, GateAddFinalFolder7);
        Gate(P.Deliver, SubmitFinalButton);
        Gate(P.ReviewCreative, ApproveCreativeButton);
        Gate(P.ReviewCreative, ReturnCreativeButton);
        Gate(P.SubmitCreative, AttachDesignerBriefButton);
        Gate(P.SubmitCreative, GateAddCreativeFiles8);
        Gate(P.SubmitCreative, GateAddCreativeFolder9);
        Gate(P.SubmitCreative, SubmitCreativeButton);
        Gate(P.Intake, NewProjectButton);
        Gate(P.Contracts, BulkContractsButton);
        Gate(P.Contracts, ProjectContractButton);
        Gate(P.Meetings, GateOpenProjectMeetings10);
        Gate(P.Assign, EditDeadlineButton);
        Gate(P.Brief, GenerateProjectSummaryButton);
        Gate(P.Brief, SaveProjectSummaryButton);
        Gate(P.ConfirmBrief, ConfirmBriefVersionButton);
        Gate(P.Brief, ProposeBriefChangeButton);
        Gate(P.Memory, AddMemoryItemButton);
        Gate(P.ReviewFinal, ApproveFinalButton);
        Gate(P.ReviewFinal, SendBackFinalButton);
        Gate(P.ReviewCheckups, ApproveCheckupButton);
        Gate(P.ReviewCheckups, SendBackCheckupButton);
        Gate(P.ClientFeedback, OpenClientRevisionButton);
        Gate(P.ClientFeedback, SendClientFeedbackButton);
        Gate(P.ScheduleCheckups, SaveCheckpointButton);
        Gate(P.ScheduleCheckups, NewCheckpointButton);
        Gate(P.Updates, GatePickProjectUpdateFiles11);
        Gate(P.Updates, GatePickProjectUpdateFolder12);
        Gate(P.Updates, PostProjectUpdateButton);
        Gate(P.AttendanceExport, GateExportAttendanceWorkbook13);
        Gate(P.EditTeam, SaveTeamProfileButton);
        Gate(P.ApproveLeave, SaveLeaveButton);
        Gate(P.ApproveLeave, NewLeaveButton);
        Gate(P.ApproveLeave, RemoveLeaveButton);
        Gate(P.ManageMeetings, NewMeetingButton);
        Gate(P.ManageMeetings, SaveMeetingDraftButton);
        Gate(P.ManageMeetings, ConfirmMeetingButton);
        Gate(P.ManageMeetings, CancelMeetingButton);
        Gate(P.ManageMeetings, GateImportMeetingNotes14);
        Gate(P.ManageMeetings, DraftMinutesButton);
        Gate(P.ManageMeetings, GateSaveMinutesDraft15);
        Gate(P.ManageMeetings, ConfirmMinutesButton);
        Gate(P.ManageMeetings, AssignMeetingActionButton);
        Gate(P.ApproveLeave, ApproveLeaveButton);
        Gate(P.ApproveLeave, DeclineLeaveButton);
        Gate(P.AttendanceExport, GateExportAttendanceWorkbook16);
        Gate(P.FinanceExport, GateExportAccountingCsv17);
        Gate(P.FinanceExport, GateDownloadInvoicePdf18);
        Gate(P.Updates, PostUpdatePanel);
        Gate(P.ScheduleCheckups, CheckpointSchedulePanel);
        Gate(P.Deliver, DesignerFinalPanel);
        Gate(P.ApproveLeave, TeamLeavePanel);
        if (!account.Can(P.EditTeam))
            foreach (var field in new UIElement[] { TeamRolesBox, TeamActiveBox, TeamDepartmentBox, TeamLevelBox,
                TeamSkillsBox, TeamExperienceBox, TeamNameBox, TeamContactBox })
                field.IsEnabled = false;
    }
}
