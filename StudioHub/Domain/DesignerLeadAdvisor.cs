namespace StudioHub;

public sealed record DesignerWorkload(string Name, int Active, int Leading, int DueSoon, int Overdue);

internal static class DesignerLeadAdvisor
{
    internal static DesignerWorkload[] GetWorkloads(DemoStore store, string? excludedId, DateOnly today)
    {
        var otherProjects = store.Projects.Where(project => project.Id != excludedId && project.DeliveredOn is null).ToArray();
        return store.Team.Where(person => person.Active && person.DesignKey is not null && person.Roles.HasFlag(TeamRole.Design)).Select(person =>
        {
            string name = person.DesignKey!;
            var active = otherProjects.Where(project => project.IsAssignedTo(name)).ToArray();
            return new DesignerWorkload(person.Name, active.Length, active.Count(project => project.Lead == name),
                active.Count(project => project.Due is DateOnly due && due.DayNumber - today.DayNumber is >= 0 and <= 7),
                active.Count(project => project.Due is DateOnly due && due < today));
        }).ToArray();
    }
}
