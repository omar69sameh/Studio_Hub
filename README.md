# Briefcase

Briefcase is a Windows desktop application for running creative projects from the first brief through delivery, invoicing and monthly review. It uses WPF and .NET 8.

The app was previously called Studio Hub. The solution, executable and local data paths still use the original name.

## What you can do

| Area | Features |
| --- | --- |
| Project intake | Attach briefs and references, capture requirements, set deadlines and assign work. |
| Production | Route creative handoffs, request progress checkpoints, review submissions and track revisions. |
| Studio operations | Schedule meetings, reschedule work on the agenda, record attendance and manage leave. |
| Finance | Prepare quotations, export invoice PDFs and record payments, refunds and credits. |
| Monthly reports | Review the project pipeline and team performance, save snapshots and export Excel or CSV files. |
| Administration | Manage access, team leadership, activity history and local backups separately from project work. |

### Projects and checkpoints

Use the glass navigation bar to switch pages by clicking a tab or dragging the selector. On **Projects**, switch between Gallery and List. Gallery cards show the lead designer’s initial and the latest available render from the newest submission. If that submission has no usable image, Briefcase looks for an image in the current brief, then falls back to a labeled sample cover.

Select **Checkpoint** on Home, hover over a gallery card for its shortcut, or choose **Request checkpoint** in project details. Check the designer, choose a deadline and add an optional note. Designers can open requests from Home or **Checkpoints** and submit progress separately from final delivery.

### Studio Agenda and My Day

| View | How to use it |
| --- | --- |
| Board | Drag a card to Today, This week or Upcoming, then confirm the exact date and time. |
| Week | Browse Sunday through Saturday. Drop a card on a day to save immediately while keeping its time. Use **Undo** to reverse the latest eligible move. |
| List | Scan dates and activities in a table. Double-click a row to open the linked work. |

Right-click an editable card to choose a date. Permissions determine who can move final deadlines, creative handoffs, meetings, meeting actions and checkpoints. Review cards follow their source records. Meetings and checkpoints can return to today at their original time, even after that time has passed. Earlier dates remain blocked.

When scheduling a meeting, selecting a project adds its lead designer if available. Use the attendee dropdown to invite others or choose participants for an unassigned project.

### Monthly reviews

Select a month in Reports. **Feedback & notes** records a single client rating per project for that month. Pipeline and team reports share the rating. Pipeline notes describe the project, while team notes apply to one person's contribution. Unrated projects are excluded from feedback percentages.

### Permissions

A role supplies the starting permissions. In **Roles and permissions**, select a member, expand a category and adjust individual views and actions. Selecting an action also enables its required view. Removing a view clears the actions that depend on it. Save changes before switching members. **Restore role defaults** resets the selection before saving.

Assignments and direct reporting relationships still determine which personal tasks are available. Developer administration stays separate from studio permissions.

## Run locally

Use Windows with the .NET 8 SDK and desktop development support. From the repository root, run

```powershell
dotnet restore StudioHub.sln
dotnet run --project StudioHub/StudioHub.csproj
```

For an isolated workspace, use a fresh directory and set the data path in the current PowerShell session before launching.

```powershell
$workspace = Join-Path $env:TEMP ([guid]::NewGuid().ToString())
$env:STUDIO_HUB_DEMO_DATA = Join-Path $workspace 'projects.json'
dotnet run --project StudioHub/StudioHub.csproj
Remove-Item Env:STUDIO_HUB_DEMO_DATA
```

### Update the local demo

Close Briefcase, then publish to the existing demo folder from the repository root.

```powershell
dotnet publish StudioHub/StudioHub.csproj -c Release
```

Launch `StudioHub/Demo/StudioHub.exe` on Windows with the .NET 8 Desktop Runtime installed.

### Optional local AI

Brief summaries and document questions use Ollama with the following model.

```powershell
ollama pull qwen3.5:4b
```

Keep Ollama running locally. Review generated summaries and suggested dates against the original brief.

[Offline AI acceptance tests and comparison plan](evaluation/Offline-AI.md) covers the single-model pilot and workstation performance checks.

## Data and deployment

The desktop build stores data under `%LOCALAPPDATA%\StudioHubDemo` by default. Project data, supporting files, settings and activity history belong to the same workspace. Keep these files and backups private and outside version control.

Staff can use **Profile → Report a problem** to share a description and optional screenshot with the developer in the same local workspace. Reports include the page, employee name, time and app and Windows versions. They are included in workspace backups. There is no cross-PC delivery yet.

The developer can triage reports and recurring errors in **Support**, inspect saved permissions in **Accounts → Preview access**, and review backup checks under **Backups**. Missing checkpoint packages can be restored individually from a verified backup. For a full restore, recover a copy into an empty folder first.

The current store uses an exclusive file lock. Each installation runs locally. Do not point several computers at a shared JSON file or sync the live folder between PCs. A shared installation requires a central service for concurrent access and authorization.

## Development and tests

| Path | Purpose |
| --- | --- |
| `StudioHub/` | WPF application, domain logic and storage |
| `StudioHub/Templates/` | Report and invoice resources |
| `StudioHub.Tests/` | Unit and integration tests |
| `StudioHub.UiTests/` | FlaUI desktop tests |

```powershell
dotnet test StudioHub.sln
```

Desktop tests open application windows and use isolated temporary data. Run them in an interactive Windows session. To run only the unit and integration tests, use `dotnet test StudioHub.Tests/StudioHub.Tests.csproj`.
