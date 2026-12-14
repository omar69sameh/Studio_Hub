# Studio Hub demo

## Run on Windows

Open `Demo/StudioHub.exe` from this Studio Hub folder. Keep its companion files beside it. The app uses the .NET 8 Desktop Runtime for Windows.

To build from source with the .NET 8 SDK, run this from the `StudioHub` folder:

```powershell
dotnet run --project StudioHub.csproj
```

To update the runnable demo, close it and publish from this folder. The project publishes to the same `Demo` directory each time.

```powershell
dotnet publish StudioHub.csproj -c Release -r win-x64 --self-contained false
```

## Try the handoff

| Sample email | Workspace |
| --- | --- |
| `admin@studiohub.example` | Intake & Assignment, Unassigned Projects, and Projects |
| `designer@studiohub.example` | My assignments for Mariam |
| `creative@studiohub.example` | Creative handoffs for Harhash |
| `creative.mariam@studiohub.example` | Creative handoffs for Mariam |
| `reviewer@studiohub.example` | Creative handoffs for projects where the sample reviewer is configured |
| `accountant@studiohub.example` | Accounting |

Select a sample email to fill the sign-in field, then click **Sign in**. Use **Sign out** to switch roles.

1. Sign in as admin and open **Intake & Assignment**. Enter the client or agency name, choose **Yes** or **No** for freelance, and enter the brief or attach originals. **Add folder** packs the folder into a ZIP that preserves its subfolders. Saving the brief puts it in **Unassigned Projects** until you save a lead assignment.
2. Sign in as accountant and find the project with a **Received** status.
3. Sign in as admin. In **Unassigned Projects**, open the saved brief in **Manual Assignment**. Use **Suggest lead** to compare the brief with recorded completed work and current workloads. Choose the suggested lead or pick someone else. Confirm or edit the prefilled deadline before saving.
4. Sign in as designer and select the project in **My assignments**. Under **Final submission**, add individual files or a folder, then click **Submit for review**. Folder uploads become ZIPs, preserving subfolders. Each submitted version can contain up to 10 MB.
5. Sign in as admin and select the project in **Projects**. Download files from **Final submissions**, then approve the latest version or send it back with comments. The designer sees the comments in **My assignments** and can submit a revised version.
6. As accountant, choose an **Intake month**, then select a row to enter the total fee, currency, and amount paid to date. After saving, Accounting calculates the remaining balance and shows totals for that month by currency. Use **Download CSV** to export the selected month's project rows.

The month is based on the date the brief was received. Each month shows the latest fee and paid-to-date values for that set of projects. The CSV ends with one **Monthly total** row per currency. Project dates use YYYY-MM-DD, and missing deadlines leave an empty cell. If Excel shows `#####` for a date, widen the date column.

## Creative routing and handoff

In **Intake & Assignment → Manual Assignment → Production route and creative team**, select a project and save **Creative first** or **Direct to designer**. A project can also stay **Undecided** while it awaits routing. Saving a design assignment on an undecided project starts the direct route.

For **Creative first**, select the creative lead, contributors, creative deadline, and any additional reviewers. A design team and its own deadline can be saved in advance. The designer’s assignment opens only after an approved creative handoff.

The creative team uses **Creative handoffs** to read the brief and references and submit direction, a designer brief, and its source package. Ziad or a configured reviewer can approve the current version or return it with comments. A designer sees only the approved creative guidance alongside the original client brief. Confirmed handoffs, prior versions, routing changes, and design assignment history are retained. A route change flags the schedule for admin review.

## Draft a brief summary with Ollama

Start Ollama on the same Windows PC and download `qwen3.5:4b` if it is not installed. In **Brief Intake**, attach the brief PDF or a folder containing it, then select **Draft brief summary**. Studio Hub reads PDF text and renders the pages so local Ollama can interpret scanned text and visual references. It also reads DOCX, plain text, and common image files (PNG, JPEG, WebP, and BMP). Pasted text is optional. Review and edit the result before creating the project. Studio Hub keeps the original sources beside the saved summary, and brief intake works if Ollama is unavailable.

For an existing project, open **Projects → Brief summary** and either edit the summary or select **Generate from brief** to use its saved attachments. Select **Save summary** to share the update with assigned designers. When you open **Manual Assignment**, Studio Hub looks for a final deadline in the original brief even if you have never generated a summary. It leaves an ambiguous date blank and keeps previously saved deadlines.

Studio Hub records the submission date when the designer submits and the delivery date when the admin approves. Projects and Accounting show those dates and the original deadline. The monthly CSV includes the same dates.

**Notifications** shows a new submission to the admin and shows approval or send-back comments to the designer who submitted that version. Open a notification to jump to the project or mark it read from the inbox.

- In **Projects**, select a project and use **Edit assignment or deadline**. Newly assigned designers are notified, and current assignees are notified when the deadline changes. The original deadline stays available for reference.
- **Final submissions** shows the submission date and the approval date for the selected version.
- Designers see the check-up panel and reminders only after an admin schedules a check-up for them. From **My Assignments**, attach the source files or complete folders for a scheduled check-up or a client revision, then submit. Source packages use available disk space and preserve the folder structure in a ZIP.
- Use **Projects → Scheduled check-ups** to name a checkpoint, pick an assigned designer and due date, and record what work is expected. The designer can open it from **My Day** or a notification. Submissions and revisions stay linked to that checkpoint. When a checkpoint is pending review or approved, it leaves the designer's open tasks.
- **My Day** shows overdue, today, next-seven-day, and later work in Cairo time. A designer gets an in-app reminder when a scheduled check-up is due or overdue. After sign-in, an unread notification pop-up offers a shortcut to the inbox. Dismissing the pop-up keeps those notifications unread.
- Admins get notified when a check-up arrives. In **Projects → Progress check-ups**, select a version, save its source ZIP, then approve it or send it back with comments. The designer gets a notification that opens the specific check-up. From a returned version, add updated sources and choose **Send revised check-up**. Check-up approval and final delivery are separate.
- Use **Projects → Client feedback checkpoints** to record comments and send them to an assigned designer. Their notification opens that specific feedback in **My Assignments**, where they can submit revised files. The admin can open the submitted version from the feedback entry. Client revisions stay linked to the feedback and preserve the project's final delivery record.

Designers can expand **Ask about this brief** below the project summary in **My Assignments**. The chat uses only that project's brief sources through the local Ollama service. The conversation stays in the current sign-in session.

Accounting prefills the currency from the region for projects without a saved currency. Egypt uses EGP, KSA uses SAR, Qatar uses QAR, and UAE uses AED. For **Other**, enter the currency when saving a fee. Accounting can override the default.

**Received on** appears in Accounting as soon as a brief is saved. **Delivered on** is recorded when the admin approves the final submission.

Existing project fees carry over. A blank paid amount counts as zero once a fee is saved. A negative balance shows an overpayment.

Sign-in uses sample emails without passwords to demonstrate page access on one PC. Production authentication, shared sync, finance records, and Synology storage belong to later milestones.

Changes and copies of attachments are stored locally in `%LOCALAPPDATA%\StudioHubDemo\projects.json`. The demo accepts up to 10 MB of attachments per project. Use fictional or approved demo material. To start a separate sample workspace, set `STUDIO_HUB_DEMO_DATA` to a new JSON file path before launching the app.
