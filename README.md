# Studio Hub

A Windows WPF desktop application for creative studio project intake, assignment advising, creative routing & handoffs, design reviews, progress check-ups, client feedback, and monthly accounting.

## Solution Structure

- `StudioHub/` — WPF desktop application (`net8.0-windows`)
- `StudioHub.Tests/` — xUnit unit & integration tests (domain logic, CSV export, deadline parsing, folder archiving, `DemoStore` persistence)
- `StudioHub.UiTests/` — FlaUI (`UIA3`) automated desktop UI tests
- `StudioHub.sln` — Visual Studio / .NET solution file

## Prerequisites

- Windows 10 / 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (or newer .NET SDK with `net8.0-windows` support)
- *(Optional)* [Ollama](https://ollama.com/) running locally with `qwen3.5:4b` for AI brief summarization and brief chat

## Local AI Model (Ollama)

Studio Hub uses a local [Ollama](https://ollama.com/) model (`qwen3.5:4b`, ~3–5 GB) via `http://127.0.0.1:11434/` for optional AI features.

### Setup

Install Ollama and pull the exact **`qwen3.5:4b`** tag (be sure to include `:4b` so Ollama does not pull a much larger default model):

```powershell
ollama pull qwen3.5:4b
```

### What the Model Does

- **Draft brief summary** (Intake & Projects): Reads attached brief PDFs (including rendered pages for scanned text and visual references), DOCX, plain text, and images (`PNG`, `JPEG`, `WebP`, `BMP`) to generate a structured summary, detect deliverables/requirements, flag missing details or conflicts, and suggest a deadline.
- **Ask about this brief** (My assignments): Powers a session-scoped Q&A chat for designers using only that project's saved brief sources.

> All other features—brief intake, manual assignment, creative routing & handoffs, final reviews, check-ups, client feedback, and accounting—work normally without Ollama.

## Getting Started

### Run the Application

```powershell
dotnet run --project StudioHub\StudioHub.csproj
```

Or launch the prebuilt binary in `StudioHub\Demo\StudioHub.exe`.

### Sample Accounts

Sign in on the demo login screen with any of these sample emails (no password required):

| Role | Email | Workspace |
| --- | --- | --- |
| Admin | `admin@studiohub.example` | Intake & Assignment, Unassigned Projects, Projects, Team, Capacity |
| Designer | `designer@studiohub.example` | My assignments, My Day (Mariam) |
| Creative | `creative@studiohub.example` | Creative handoffs (Harhash) |
| Creative | `creative.mariam@studiohub.example` | Creative handoffs (Mariam) |
| Reviewer | `reviewer@studiohub.example` | Creative handoffs review |
| Accountant | `accountant@studiohub.example` | Accounting & monthly CSV export |

### Studio agenda and attendance

- **My Day** shows each designer, Creative team member and reviewer's own work. **Studio Agenda** lets Admin and Accounting filter the studio's schedule by person, project, agency or activity. Use the period selector for Today, This week, Upcoming or Overdue. Switch to Calendar to browse items by date. Open an item to jump to its linked project, review, check-up or meeting as your role permits.
- Every demo account has **Arrival** and **Departure** buttons. They record one pair per person per local calendar day, using the computer's clock to the second. Mariam's Designer and Creative logins share the same person record.
- Find **Monthly attendance Excel** in Admin's Team page or in Accounting. Select a report month, scheduled arrival time and workdays. The defaults are 10:00 and Sunday through Thursday. The workbook shows per-person totals and daily records, with local timestamps and approved leave. Lateness is measured on scheduled workdays with a recorded arrival, excluding approved leave. Days off count approved leave on selected workdays. Attendance uses the local store alongside project data.

### Quotations, transactions and monthly reports

- In **Accounting**, select a project and open **Finance records**. Create and revise itemized quotations, record invoices, and enter dated payments, refunds or credits. A new accepted quotation replaces the prior accepted fee. Corrections void a record with a reason and retain the original entry. Each project uses its saved currency.
- Existing fee and paid amounts carry over as opening figures. Dated collections exclude those undated amounts. Use **Monthly reports** in Accounting for intake, delivery, quotations, invoices, collections and balances by currency.
- Admin's **Monthly reports** covers the agency pipeline, team participation and KPIs. Choose filters and an as-of date, open a project from a detail row, or record a dated hold. Export CSV or freeze a snapshot. To incorporate a later correction, open the previous snapshot and save a revision with a reason. Ollama can draft an explanation of the calculated results.
- The demo stores finance records and reports locally. The Feature 7 deliverables checklist is deferred.

### Isolated Demo Data

By default, demo data is stored in `%LOCALAPPDATA%\StudioHubDemo\projects.json`. To run with an isolated data file:

```powershell
$env:STUDIO_HUB_DEMO_DATA = "$PWD\temp-projects.json"
dotnet run --project StudioHub\StudioHub.csproj
```

## Testing

### Run Unit & Integration Tests (xUnit)

```powershell
dotnet test StudioHub.Tests\StudioHub.Tests.csproj
```

### Run Desktop UI Tests (FlaUI)

> Note: FlaUI tests launch the desktop application window and interact with it via UI Automation (`UIA3`), using isolated temporary `STUDIO_HUB_DEMO_DATA` files.

```powershell
dotnet test StudioHub.UiTests\StudioHub.UiTests.csproj
```

### Run All Tests

```powershell
dotnet test StudioHub.sln
```

See [StudioHub/README.md](StudioHub/README.md) for detailed feature walkthroughs.
