# Studio Hub

Studio Hub is a Windows desktop application for running creative projects from the first brief through delivery, invoicing and monthly review. It uses WPF and .NET 8.

## What you can do

| Area | Features |
| --- | --- |
| Project intake | Attach briefs and references, capture requirements, set deadlines and assign work. |
| Production | Route creative handoffs, request progress check-ups, review submissions and track revisions. |
| Studio operations | Plan meetings, review capacity, record attendance and manage leave. |
| Finance | Prepare quotations, export invoice PDFs and record payments, refunds and credits. |
| Monthly reports | Review the project pipeline and team performance, save snapshots and export Excel or CSV files. |
| Administration | Manage access, team leadership, activity history and local backups separately from project work. |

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

### Optional local AI

Brief summaries and document questions use Ollama with the following model.

```powershell
ollama pull qwen3.5:4b
```

Keep Ollama running locally. Review generated summaries and suggested dates against the original brief.

## Data and deployment

The desktop build stores data under `%LOCALAPPDATA%\StudioHubDemo` by default. Project data, supporting files, settings and activity history belong to the same workspace. Keep these files and backups private and outside version control.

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
