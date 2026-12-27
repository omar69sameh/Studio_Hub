# Briefcase | Production installation and updates

One permanent HTTPS folder serves the install page and updates. Staff open the link in Edge, select **Install Briefcase**, approve the verified publisher if prompted, then sign in at the studio. A new device needs developer approval. Use the **Briefcase** shortcut afterwards. The normal Windows verification dialog can still appear. Updates are required at the next launch when detected. Save work and reopen to get an update. No background updater interrupts an open project.

## Before publishing

- Complete [server readiness](server/README.md) and [production security](StudioRelease.md). IT provisions Windows x64, .NET 8 Desktop x64, Evergreen WebView2, ClickOnce enabled in Edge and a managed HTTPS service origin in HKLM\SOFTWARE\Briefcase, string SharedService. The service origin and installer URL are separate settings.
- Use a dedicated Windows release account with VS MSBuild, ClickOnce tools, a compatible .NET SDK, cached win-x64 dependencies and current NuGet advisories. Keep the RSA code signing key in the release account's CurrentUser\My store. Use only an IT-approved signing identity. Distribute the public trust chain and approved Trusted Publishers entry through IT policy. Never copy a private key onto employee PCs. Plan certificate renewal and test continuity before expiry. This channel requires the same certificate for successive releases. No timestamp service is configured.
- On each target PC run **deployment/Test-StudioPC.ps1 -Thumbprint $approvedThumbprint** in 64-bit PowerShell as the intended user. It checks local prerequisites, registry configuration and publisher enrollment. Verify the actual certificate chain, network, browser policy and launch separately. Keep existing practice shortcuts off staff PCs. A practice installation is a separate identity.
- Use a new private local NTFS staging directory outside the checkout, Demo and any web root. Restrict write access to the release account. Use one publisher at a time per checkout. Retain this directory across updates. Never use the local practice publisher.

## Build from the repository root in PowerShell 7.2+

~~~powershell
# Isolated rehearsal only. Uses a temporary signing key, no trust changes, no installation.
./deployment/Test-StudioChannel.ps1 -ServerZip $approvedServerZip

# Production staging only. Supply IT-approved values and the matching server package.
$channel = 'C:\BriefcaseReleases\Windows'
./deployment/Publish-Studio.ps1 -Channel $channel -Version 1.0.0.1 -Feed $httpsFolder -Thumbprint $approvedThumbprint -ServerZip $approvedServerZip
~~~

Use a stable URL ending in / with no query string, for example https://apps.studio.example/briefcase/. The publisher compiles the full studio client, signs both executables and manifests, verifies payload hashes, minimum version, shortcut, update provider, server package and offline dependency checks. It keeps previous version folders and replaces the local entry manifest last. A failed build leaves private diagnostics under build-* for investigation. Never serve these folders. A failed final replacement can leave an unreferenced version folder. Check the active manifest and choose a higher version when retrying.

## Publish after approval

1. Serve only the contents of **public** on the protected HTTPS path. Disable directory listing and client writes. Never upload the channel root, previous.application, test outputs or server ZIP. Preserve case, filenames and spaces. Serve .application as application/x-ms-application, .manifest as application/x-ms-manifest and .deploy as application/octet-stream. Disable caching of StudioHub.application and index.html.
2. For Phase 6, use the server's channel/ as the protected static site root or mirror the final StudioHub.application there after each successful update. Only publish the public installer contents. Copy the complete new Application Files version directory first. Check the hosted files against the staged hashes. Publish the logo and index, then atomically replace StudioHub.application last. Keep earlier version folders. Confirm the link and provider are accessible from each approved network without a browser-only login redirect.
3. For every update use the same channel, URL, certificate and a strictly higher four-part version. For a regression rebuild the known-good source with a higher version after checking server compatibility. Restoring an older manifest alone cannot downgrade upgraded PCs. Server updates and database migration are separate.
4. Before broad rollout test install as a standard user on clean Windows, sign in, approve the device, open an existing project, publish the next release, restart via the same shortcut and verify the updated version, device identity, account and project. Test interrupted download and retry, service outage, revoked device, uninstall and reinstall. Check that uninstall leaves shared records intact. Record results before release.
