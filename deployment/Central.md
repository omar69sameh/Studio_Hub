# Briefcase launcher and shared project service

A configured Windows PC uses the normal Briefcase login. The launcher reads the managed HTTPS origin described below. Staff land on the original desktop Home page. Developer accounts open the central management dashboard. A missing or unavailable configured service never switches a session to a local database. An unconfigured installation continues to open its existing local workspace.

## Permanent installation package

See [the server operator guide](server/README.md) for the production startup path. The permanent process requires an explicit, one-time account import. It never uses the lab seed users. The API stays behind a host-local port and requires a trusted reverse proxy before workstation access. Use a separate, empty location for packaging. A new ZIP is placed beside the output directory.

Run from PowerShell 7 on the Windows development PC with the .NET 10 SDK, restored server dependencies and Docker Desktop's local Linux engine. The automated test creates uniquely named Compose projects, fictional users and temporary files. It removes the test containers and their named volumes on exit. Never use live account data in this test. The pinned images must be available locally for an offline run.

~~~powershell
$out = Join-Path ([IO.Directory]::CreateTempSubdirectory().FullName) 'Briefcase-Server'
.\deployment\Build-Server.ps1 -Output $out
.\deployment\Test-ServerPackage.ps1 -Package "$out.zip"
~~~

The two project names and local ports in this rehearsal are temporary. The second database is a fresh restore destination. The test checks initialization refusal, authentication, device approval, assignment, backup, loss of database connectivity, recovery, persistence across container recreation and restore into an empty volume. Keep the package ZIP separate from all private data and the desktop installation feed.

## Isolated desktop test

Use the fictional account test below. The native client checks for changes every three seconds. Open dialogs, active text entry and package operations defer display refresh. A server confirmation is required for saves. A concurrent update rejects a stale edit. Check the latest state before reapplying it. Reopening the app retrieves the current shared records.

| Workflow | Check |
| --- | --- |
| Intake | Create and assign a project. Verify the original designer home updates without refresh. The uploading PC runs local Ollama. Confirm saved English and Arabic results on another client. |
| Delivery | Submit a checkpoint ZIP and a final file. Verify their contents on a reviewer PC and confirm the approval reaches accounting. |
| Studio | Check Agenda, notifications, leave and Cairo attendance, including a departure correction. Use Team for attendance export. |
| Reports and accounting | Verify separate report notes, original Excel templates, invoice shares and payments. Use Word for PDF output. |
| Daily progress | Off by default. Only enable for an approved Studio device with staff notice and permission. A personal profile cannot opt in. Test sessions do not sample real apps. Central daily records expire after 30 days and expired rows are purged at server startup. |

**Store boundary.** The native service stores the full desktop project records, submitted packages and supporting records in PostgreSQL. It shares identity and attendance with the early prototype. Local project folders and the earlier prototype project tables are not imported into the native service. Back up both stores and reconcile any existing projects before moving real users. No desktop support ticket, local backup or local diagnostics folder is copied to the server.

By default the test service listens on 127.0.0.1:5187 and PostgreSQL runs in an isolated loopback cluster. The launcher accepts a machine-managed HTTPS origin in the Windows registry string `HKLM\\SOFTWARE\\Briefcase\\SharedService`. Invalid settings fail closed. No registry value, proxy, certificate, firewall or LAN configuration is installed by this repository. A future deployment must provide a trusted HTTPS endpoint, forward requests to the loopback service with host 127.0.0.1, restrict access and protect enrollment. Do not point other PCs to a local JSON store or distribute the local ClickOnce feed.

## Optional account initialization

Use `-LauncherAccounts` with Start-Central only when deliberately provisioning a **fresh** isolated service on the launcher PC. This reads only the launcher's account directory under BriefcasePilot, never Demo. It imports active and suspended accounts, first-login flags and team links transactionally. The service accepts the existing email and password. At first successful sign-in the service upgrades the stored verifier. The original account file remains unchanged. Review permissions before enabling access because the central service has fewer permissions than the native app. Password and permission changes after import remain independent. The import refuses to merge an existing test database. Resume using the saved workspace ID. The default command below provisions fictional users instead.

Use `-AccountTest` for a disposable test with generated credentials and two server starts. No launcher credentials are used for automated tests.

## Run locally

Use PowerShell from the repository root on Windows with .NET 10 SDK, .NET 8 Desktop Runtime, Microsoft Edge WebView2 Runtime and a PostgreSQL 16 binary distribution including initdb, pg_ctl and its share folder. The test machine used PostgreSQL 16.16 from the Zonky Windows x64 distribution. No Windows service is needed. Use a fresh workspace for a first trial. Supply the path to the PostgreSQL bin directory. Restore packages once if the machine has no build cache.

```powershell
dotnet restore StudioHub.sln
$bin = 'C:\path\to\PostgreSQL\16\bin'
.\deployment\Start-Central.ps1 -PostgresBin $bin
```

Keep the generated workspace ID and temporary test logins private. The isolated Windows walkthrough sets a temporary device profile and selects the local service automatically. For a manual test against the loopback lab, run the following in a disposable PowerShell session and use only generated accounts.

```powershell
$env:BRIEFCASE_UI_PROFILE = [guid]::NewGuid().ToString()
$env:BRIEFCASE_NATIVE_TEST = "1"
.\StudioHub\bin\Release\net8.0-windows\StudioHub.exe
```

## First sign-in and device approval

1. Sign in with the temporary developer login printed in the server terminal. Enter the temporary password again and choose a different password of 12–128 characters. Sign in again. This first Windows profile becomes the primary developer device.
2. In **Devices**, select the device row and compare the code with the sign-in screen. For a shared test on one PC, switch the primary device from Developer to Studio and confirm. This ends the current sessions, including yours. The primary device always retains developer access. Switching back to Developer excludes staff.
3. On a different profile, a valid staff login creates a pending request and receives no project access. Verify its code with the user, refresh Devices and choose Studio for shared staff use, Personal for one selected account, Developer for developer-only access, or Blocked. Additional Developer devices require approval from an existing authorized device. Only the primary device cannot be blocked. This trial listens only on this PC.
4. In **People**, choose a member or add a new one. Changing role selects its default permissions. Adjust the boxes before saving. Save access also ends existing sessions for that account. Reset issues a new temporary password and clears a login lock. Suspend preserves history. **Overview → View history** shows the latest 100 recorded events in server local time.
5. Each user changes their temporary password before seeing any work. Five consecutive incorrect passwords lock sign-in for five minutes. A new staff login replaces the previous session for that person. Developers may have more than one session. Sessions expire after eight hours or a server restart. The server checks the account and device revision on each request. Idle windows recheck every 15 seconds. Unsaved edits are lost on access revocation. Save any edits before changing access.

The profile key is protected with Windows DPAPI under %LOCALAPPDATA%\\BriefcaseCentralLab\\Client. Protect the primary profile and its password. Losing both the primary profile and all other approved developer profiles requires starting a new lab or a separate administrator recovery procedure. Device approval here has no effect on the standard app's attendance or tracking settings.

## Developer dashboard

The central developer login opens a maximized dashboard. Drag the glass selection or click Overview, People, Devices, Activity or System. Select your initial to change your password or sign out.

- **Overview** shows recent activity, online staff, requests and alerts. The bell opens the same actions. Backup scheduling is outside this phase.
- **Activity** compares saved project versions. **Security** shows account, session and access events. Filter by date, person, action or result and export the filtered records and changes to Excel. Dates use the local computer clock. Events without historical device data show Unknown. The date selector covers the last year.
- **System health** samples the server computer and PostgreSQL drive every 15 seconds. Response measures database query latency. Trends show daily averages over 7 or 30 days. Alerts cover low space (15% warning, 5% critical) and sustained CPU or memory above 90% for five minutes. The data drive here is the local test drive. No NAS access is attempted.
- **Error center & AI** groups recorded failures by area, category, actor and device. Change their status from the detail view. Error history lasts 90 days. Diagnostics exports an allowlisted ZIP with technical data only. The model check reads the local Ollama model list. Counts and durations require reports from a connected job runner. The standalone desktop AI pipeline remains separate. The queue has no connected data source.
- Developer alerts appear in the dashboard while connected. Access warnings are surfaced for 15 minutes. A server outage can interrupt this view. No email or external notifications are sent.
- **People** includes search, filters, sign-out, suspension, password reset and permission preview. Designers can be team leaders or report to an active leader. Removing a leader designation clears the corresponding reporting assignments. These relationships are stored in the central lab only.
- **Devices** shows login-time OS and app version information supplied by the client. Select a profile to review its code, access type and current users. Remote eligibility for a personal profile is recorded only. No network access or monitoring is enabled by this setting.
- Data refreshes every 15 seconds while the dashboard is visible, except while reviewing a form or entering search text. Refresh access requests a fresh snapshot. Session activity is a connection signal and does not measure work.
- The dashboard loads bundled HTML, icons, script, logo and fonts in WebView2. Only the Windows host communicates with the local service. The browser profile lives under the local lab directory or a temporary folder during UI tests.

## Project trial

Use only fictional test files. The default test manager and admin have equivalent roles.

Close the test windows and press Enter in the server terminal to stop. To reopen, repeat the first launch command with `-Resume <workspace-guid>` under the same Windows user. Manual clusters live under %LOCALAPPDATA%\BriefcaseCentralLab. The database credential uses Windows credential serialization. Sign in again after restart. A launch without -Resume creates an empty workspace.

## Verification

```powershell
.\deployment\Start-Central.ps1 -PostgresBin $bin -Test
.\deployment\Start-Central.ps1 -PostgresBin $bin -UiTest
dotnet test StudioHub.Tests -c Release --no-restore
```

Each server test gets its own disposable %TEMP%\briefcase-2a-* folder. Run directly in a terminal without piping script output. The UI test needs an interactive desktop and port 5187 free. The two integration tests skip outside these scripts. The scripts stop PostgreSQL and print the folder path. Temporary database files remain until removed. No real accounts or project data are needed.

## Phase 2D.5 — Security and reliability

**Planned after 2D.4 backups and recovery, before 2E studio deployment.** Keep this work local and test with fictional data. Phase 2F repeats the release checks on clean Windows machines.

- **Developer access.** Provide secure first-run enrollment and audited recovery. Verify a fresh install, upgrade and restore each allow the intended developer to sign in. Preserve existing passwords and permissions on upgrade. Never automatically copy Demo accounts into another workspace or ship shared starter credentials.
- **Secrets and permissions.** Use Windows-protected storage for persistent client secrets, keep signing keys off staff computers, restrict database privileges and verify access controls on files, logs and backups.
- **Files and messages.** Validate paths and redirected folders for imports, exports, downloads and restores. Validate message types, sizes, fields and permissions at both desktop and server boundaries.
- **Recovery and resource use.** Test interrupted transfers, dropped connections, server restarts and shutdown during active jobs. Bound retries and memory use. Prevent duplicate writes and show users which work is saved.
- **Private diagnostics.** Connect desktop failures to the local error center, redact sensitive values, cap log storage and test retention. Keep crash reports inside the studio.

Before 2E, record pass/fail evidence for each item, including denied access from a second Windows profile, a successful developer recovery and a verified restore. Resolve blockers before using real studio data.

## Phase 1 shared workflow checks

Run the three isolated suites above with fresh fictional data. Keep a single interactive UI suite running at a time. The desktop scenario uses independent authenticated clients and stores on one Windows host. It does not simulate a full office workload. Some handoffs exercise the desktop save methods directly, with the final remote addition checked in the actual Home screen.

| Test file | Evidence to check |
| --- | --- |
| StudioHub.UiTests/CentralWindowTests.cs | Single login, automatic refresh, deferred update while editing, conflicting saves, parallel project numbers, team suspension, activity notifications, leave approval, Cairo shift and Agenda status |
| Same desktop walkthrough | Attachment bytes, download-once behavior and seven submission folders, two-language summary propagation with fixed sample text, checkpoint and creative ZIP contents, revision then approval, meeting-only guest action and cancellation |
| Same desktop walkthrough | Accountant notification routing, monthly invoice and payment, no second bill for the same delivery, shared feedback and separate team and pipeline notes |
| Briefcase.Server.Tests/Workflow.cs | Separate device keys, role restrictions, shifts and correction approval, revoked access, reports, grouped billing and restart |
| Briefcase.Server.Tests/LauncherImport.cs | Fictional account import, unchanged source, team reporting, rejected reversed screenshot pair, accepted review and image retention across restart |

Project numbers are reserved centrally and can have gaps if a save is abandoned. A meeting invitation only exposes the meeting and minimal project context to guests. The server retains prior screenshot bytes on activity updates. Test image bytes are synthetic. No real user activity should be sampled during this suite.

Before production, repeat on managed clients using realistic file sizes. Include interruptions during upload, restore from backup, an installed launcher upgrade, offline inference during reassignment, simultaneous report edits and a review of each custom role. Do not treat the local checks as release approval.

## Scope

The service remains an isolated development instance. Sessions expire after eight hours, logout or a service restart. Saves check record versions inside one transaction. The original shared desktop uses 4 MiB chunks for project attachments, checkpoints and creative packages. Project metadata and legacy calls retain the 24 MiB limit. The test cluster keeps its project-files directory next to its data directory. Large transfers on studio hardware, narrower custom permissions, backups, device enrollment, desktop support tooling, conflict recovery and two physical PCs still require acceptance testing. Do not distribute the unsigned local update feed or point staff computers at a shared JSON directory.
