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
