# Briefcase

For production use the [signed Briefcase installation and update guide](StudioChannel.md).

## Local practice only

This is a Windows x64 ClickOnce test on one PC. The publisher uses Visual Studio MSBuild with ClickOnce tools, a compatible .NET SDK, the .NET 8 Desktop Runtime and the locally cached packages for win-x64. The Microsoft .NET SDK builds the app. Visual Studio MSBuild packages the Windows launcher. Run the commands from the repository root in PowerShell.

## Install once

```powershell
.\deployment\Publish-Pilot.ps1 -Version 1.0.0.1
Start-Process "$env:LOCALAPPDATA\BriefcasePilot\Feed\StudioHub.application"
```

Use the initial command only in a new pilot. For an existing installation use the **Briefcase** desktop or Start menu shortcut. Windows identifies the unsigned local package as an unknown publisher. Only the local test build is intended for this machine. No certificate or Windows trust settings are changed. The MSB3189 local path warning is expected.

## Release an update

Choose a higher four-part version. For example, after 1.0.0.2 use the following commands.

```powershell
.\deployment\Publish-Pilot.ps1 -Version 1.0.0.4
.\deployment\Test-PilotPackage.ps1
```

Save and close the pilot, then reopen the same shortcut. Confirm the version under Developer → Studio tools → Updates. Each release is mandatory when detected at startup. An already open app keeps running. When the feed is unavailable Windows can launch the last installed copy. Reissue a known good build at a higher version to recover from a bad release.

The script checks the manifest and file hashes before switching the feed. Hashes detect damaged copies. They do not authenticate an unsigned publisher.

## Isolation and cleanup

- The app uses `%LOCALAPPDATA%\BriefcasePilot\Workspace`. Keep it for future update tests. Use fictional data. The workspace includes accounts, projects and backups.
- Designer downloads run at app sign-in under `Workspace\Downloads`. The pilot skips Windows Run registration, workstation monitoring and workspace alerts. Existing Demo startup entries remain unchanged.
- To open the pilot at Windows sign-in, copy the installed **Briefcase.appref-ms** shortcut to the current user's Startup folder. This is optional. Do not point a shortcut at a versioned cache executable. A Windows restart is unnecessary for testing app updates.
- `Feed` holds the current manifest and versioned payloads. Keep the feed in place for updates. `Staging` holds disposable package copies. The publisher builds under the project's ignored bin and obj directories.
- Uninstall **Briefcase** through Windows Installed apps. Remove any optional Startup shortcut separately. Uninstalling does not erase the pilot workspace or feed.

## Workspace selection

Normal sign-in uses local accounts. The developer opens the integrated dashboard. Shared projects opens the [central client](Central.md) in this launcher. No separate desktop shortcut is needed. The shared service and a production update feed are separate deployment tasks.

## Before studio distribution

Use a separate signed production identity, a protected shared release location, trusted signing credentials and a runtime provisioning plan. The local feed is specific to this user and computer. Do not distribute it, expose it remotely or point multiple clients at a shared JSON file. A central service and device authorization are separate phases.
