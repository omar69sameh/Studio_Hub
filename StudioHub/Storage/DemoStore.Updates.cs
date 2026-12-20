using System.Globalization;

namespace StudioHub;

public sealed record ProjectUpdate(Guid Id, string Title, string Details, DateTimeOffset PostedAt, BriefAttachment[] Attachments)
{
    public string Label => $"{Title} · {DemoStore.InCairo(PostedAt).ToString("dd MMM yyyy, h:mm tt", CultureInfo.InvariantCulture)}";
}

internal sealed partial class DemoStore
{
    private IEnumerable<(string PersonId, DemoRole Role)> ProjectRecipients(Project project)
    {
        var recipients = new List<(string PersonId, DemoRole Role)>();
        if (project.DesignReleased)
            recipients.AddRange(AssignedDesignNames(project).Select(name => (DesignPersonId(name), DemoRole.Designer)));
        if (project.EffectiveRoute == ProductionRoute.CreativeFirst && project.Routing is CreativeRouting routing)
        {
            recipients.AddRange(routing.ContributorIds.Concat(routing.LeadId is string lead ? [lead] : [])
                .Select(id => (id, DemoRole.Creative)));
            recipients.AddRange(routing.ReviewerIds.Select(id => (id, DemoRole.Reviewer)));
        }
        return recipients.Distinct();
    }

    internal ProjectUpdate PostProjectUpdate(string projectId, string title, string details,
        IReadOnlyList<BriefAttachment> attachments, DemoAccount actor)
    {
        if (!actor.Can(P.Updates))
            throw new ArgumentException("Only the admin can post project updates.");
        var project = Projects.FirstOrDefault(item => item.Id == projectId) ?? throw new ArgumentException("Select a project.");
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Enter a short title for the change.");
        if (string.IsNullOrWhiteSpace(details))
            throw new ArgumentException("Describe what changed and which information the team should use.");
        if (attachments.Sum(file => (long)file.Content.Length) > AttachmentLimit)
            throw new ArgumentException("The demo supports up to 10 MB of attachments per update.");

        var now = DateTimeOffset.UtcNow;
        var update = new ProjectUpdate(Guid.NewGuid(), title.Trim(), details.Trim(), now, attachments.ToArray());
        var notices = ProjectRecipients(project).Select(recipient => new ProjectNotice(Guid.NewGuid(),
            ProjectNoticeKind.ProjectUpdatePosted, null, $"Project update: {update.Title}", now, Comments: update.Details,
            RecipientPersonId: recipient.PersonId, RecipientRole: recipient.Role.ToString(), ProjectUpdateId: update.Id));
        Replace(project with
        {
            Updates = [.. project.Updates ?? [], update],
            Notices = [.. project.Notices ?? [], .. notices]
        });
        return update;
    }
}
