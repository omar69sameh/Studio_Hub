# Briefcase | Studio security and release checks

## Production boundary

Use the studio build for managed Windows PCs. The default local build and the unsigned ClickOnce practice feed remain available separately. Keep them out of production. Set the managed service address in HKLM\SOFTWARE\Briefcase, string value SharedService. Use an HTTPS origin with a hostname and optional port. The studio build stops if this is missing or invalid. It cannot start the local database, practice session or test server.

The server package only accepts --initialize, --serve and --health. The [server guide](server/README.md) covers the protected account import, HTTPS proxy, network classification, storage, backups and recovery. Use a dedicated host directory and keep the client and server release together. Update proxy settings before upgrading the server. All incoming traffic must go through that trusted proxy. Keep the database private.

- Enroll the developer on site first. Compare the displayed device code before approving any PC. A studio device is on-site only for staff. For personal laptops bind each device to its owner and enable remote access individually. A developer device still requires the developer account. No remote access service or public endpoint is installed by the build.
- Device identity is per Windows profile and HTTPS service. The first HTTPS sign-in migrates an existing DPAPI enrollment to Windows Credential Manager and verifies it before removing the old encrypted copy. Removing the vault entry requires device enrollment again. Login credentials and session tokens are not persisted by the shared client.
- Normal sign-out removes the private local session folder. Unexpected shutdown can leave a restricted Briefcase-session-* folder in the Windows profile's temp directory. Check ownership and close the app before any authorized cleanup.
- Local shared crash diagnostics are stored under %LOCALAPPDATA%\Briefcase\Diagnostics, separated by a hash of service and login. Each folder keeps a current log and one previous log of 256 KiB each. Check timestamps, exception types and application frame names locally. Never request raw credentials or client files. On the next successful login for that account, Briefcase attempts to send one pending application incident to the developer dashboard. No remote crash service is used. A power loss or hard kill may produce no log.
- Reconnection retries reads with a delay capped at 30 seconds. After an uncertain save, check the current version before retrying. Do not reissue an invoice blindly. File transfers can resume independently.

## Offline release rehearsal

Use PowerShell 7, cached dependencies, the desktop runtime and a recent NuGet advisory cache. Restore the server beforehand. Run from the repository root in a fresh temporary location.

~~~powershell
$stage = [IO.Directory]::CreateTempSubdirectory('Briefcase-Release-').FullName
./deployment/Build-Server.ps1 -Output "$stage\Briefcase-Server"
./deployment/Build-Studio.ps1 -Output "$stage\Client" -ServerZip "$stage\Briefcase-Server.zip"
./deployment/Test-ServerPackage.ps1 -Package "$stage\Briefcase-Server.zip"
~~~

The release checks reject sample login material, practice switches, unexpected server entries, incorrect hashes, debug symbols and listed secret file types. Both .deps.json manifests are checked against locally cached NuGet advisories. The offline check rejects an index older than seven days. Refresh approved advisory data before release. It does not cover the host OS, container image CVEs, Windows runtime or native software outside the NuGet packages. Review those separately with IT.

The container rehearsal uses a simulated trusted proxy on loopback. The separate TLS test verifies certificate refusal without modifying system trust. Before live use, test the actual certificate chain, network boundaries, reboot, backup replication, recovery on independent storage and revocation on two physical PCs. The client payload is an input to the signed installer stage. Do not distribute the staging directory or unsigned practice feed to staff.
