# Briefcase

Briefcase takes a design studio from a client brief to an approved submission and a monthly invoice. Designers, creative reviewers, managers and accountants share project records through one service. Developer tools are separate from studio work.

**Release candidate · v1.0.0-rc.1** · Windows x64 · Internal deployment pending

## Working in Briefcase

| Area | What you can do |
| --- | --- |
| Home and projects | Browse project covers, see upcoming work, assign a designer, request checkpoints and find older work through search. |
| Briefs | Review source references, compare revisions and switch between English and Arabic summaries. Check dimensions against original drawings before fabrication. |
| Agenda | Move projects between in-progress work, variations, on hold and completed. Right-click to reschedule separately. |
| Design and creative | Download assignments, exchange feedback, submit checkpoints and review versioned final deliveries. |
| Team | Manage leave, attendance corrections and daily progress. Activity collection is limited to approved studio devices. |
| Accounting | Track approved fees and payments, group delivered work by agency, month and currency, and export invoice PDFs. |
| Reports | Review agencies and clients or team performance. Client feedback is shared and report notes are separate. |
| Developer | Manage access, devices and roles. Inspect activity, backup status, storage, incidents and installed versions. |

## Architecture

- **Desktop** uses WPF on .NET 8 and WebView2. The solution and executable retain the StudioHub name for compatibility.
- **Service** uses ASP.NET Core on .NET 10, PostgreSQL 16 and private file storage. Shared mode requires a trusted HTTPS service. Transfers use resumable chunks and integrity checks.
- **AI** runs locally through Ollama with Qwen 3.5 4B. The model and runtime are provisioned separately. No cloud AI key is required.
- **Distribution** uses signed ClickOnce manifests and a separate HTTPS update channel. Updating source control does not publish an employee update.

## Build and test

Use Windows x64 with the .NET 10 SDK, .NET 8 Desktop Runtime and WebView2. Restore through an approved NuGet source or a prepared offline cache. From the repository root run:

~~~powershell
dotnet restore StudioHub.sln
dotnet build StudioHub.sln -c Release --no-restore
dotnet test StudioHub.Tests -c Release --no-build
dotnet test StudioHub.UiTests -c Release --no-build --filter "FullyQualifiedName!~CentralWindowTests"
~~~

UI automation needs an interactive Windows desktop. Run suites sequentially. For a temporary workspace with fictional data:

~~~powershell
dotnet run --project StudioHub -c Release --no-build -- --practice
~~~

For shared workflows, supply the local PostgreSQL bin directory. Each command creates a fresh cluster with test accounts.

~~~powershell
./deployment/Start-Central.ps1 -PostgresBin $pgBin -Test
./deployment/Start-Central.ps1 -PostgresBin $pgBin -AccountTest
./deployment/Start-Central.ps1 -PostgresBin $pgBin -UiTest
~~~

## Release and recovery

The source snapshot excludes the Demo binaries, private handoffs, account directories, actual project data, signing keys and original invoice template. Sample invoices are marked as unsuitable for payment. Restore the approved private template to `StudioHub/Templates/Invoice.xml` before production signing. Keep it outside source control. Restore database records and attachments separately from protected backups.

| Guide | Purpose |
| --- | --- |
| [Studio release checks](deployment/StudioRelease.md) | Managed client, security checks, diagnostics and offline checks |
| [Server operations](deployment/server/README.md) | Host requirements, initialization, network policy, backups and recovery |
| [Installer and updates](deployment/StudioChannel.md) | Prerequisites, signing, publishing and clean Windows acceptance |

**Release gate:** verify the actual host and proxy, trusted Windows installation and update, physical device policies, recovery on independent storage and studio approval before staff rollout. The practice launcher and test signing identities are for isolated development only.
