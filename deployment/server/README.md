# Briefcase Server | Phase 6 operator guide

This is the shared backend for the original Briefcase Windows client. Keep this package with studio IT. It contains portable .NET 10 binaries and Docker Compose configuration for PostgreSQL 16. It includes no users, projects, certificates, Docker images, desktop client or AI models. PostgreSQL stores project records and file references. Shared project attachments, creative packages and checkpoints live under files/SH-xxx as immutable objects. Keep this directory on the same host outside staff shares. The setup script requires permission to assign files/ and backups/ to container UID 1654. The existing Synology studio share stays separate.

## Before installation

- Obtain studio approval and administrator assistance. Verify the exact NAS model, CPU architecture, DSM and Container Manager support, available memory under working load, storage health and independent backup destination. If incompatible, use a dedicated Linux Docker host. Test on the target hardware before committing live data.
- Requires Linux containers, Docker Compose v2 with secrets and health checks, POSIX shell, od and sha256sum. The included images are pinned by digest. Cache both for the target CPU before an offline install. No online AI service is required. Review and retest updated image digests regularly.
- Use a dedicated host-local directory on a protected filesystem with sufficient space, outside any employee share. Restrict that directory to IT. Use a fixed Compose project name throughout. Changing the project name points to different volumes. Never mount the live database directory across SMB.
- Compare the ZIP hash to the trusted release record. From the freshly extracted directory run the commands below. The setup script creates two independent random secrets and refuses to replace them. Preserve private/ separately in protected storage. The host directory prevents traversal by other users. Individual secret files need read access inside the containers. Verify NAS ACLs and permissions before starting.
  
~~~sh
sha256sum -c SHA256SUMS
chmod 700 .
sh prepare.sh
docker compose -p briefcase config -q
docker compose -p briefcase pull
docker compose -p briefcase up -d --wait db
~~~

For a different host port, set BRIEFCASE_PORT consistently in a protected local .env file. Default 5187. Do not put secrets in that file. Keep the DB unexposed. If Compose reports permission errors, inspect the container read permissions and NAS ACLs instead of making the host directory public.

## First initialization only

Use an authorized, reviewed export of the existing launcher account directory (projects.json.accounts.json under BriefcasePilot/Workspace on the development PC). This contains sensitive password verifiers. Never send it in chat, copy it into the release ZIP, or place it on a public share. Approve the user list, developer identity, role mapping, temporary password policy and leadership first. Existing local projects require a separate migration decision. A test must use fictional users and its own directory and project name.

1. Copy that file through a protected channel to private/accounts with no extension. No active developer or multiple active developers will block the import.
2. Run the following one-time command. The additional override only mounts the account file on this temporary container. No sample users are created.

~~~sh
chmod 444 private/accounts
docker compose -p briefcase -f compose.yaml -f initialize.yaml run --rm --no-deps api dotnet Briefcase.Server.dll --initialize
~~~

3. After a successful import remove only the temporary private/accounts copy and retain the protected original. Start normal services from compose.yaml alone.

~~~sh
docker compose -p briefcase up -d --wait --wait-timeout 420
docker compose -p briefcase ps
~~~

The developer signs in first from Omar's controlled profile and verifies device codes before approving staff devices. Verify all imported permissions before staff access. Sign-in sessions end on restart. Existing password verifiers are upgraded at sign-in. No routine import or password reset is needed on restart.

## Private access and operation

The API publishes only on the host loopback interface at 127.0.0.1:5187. Readiness is GET /ready with HTTP 204 on success. Keep it local. Set up an IT-approved HTTPS reverse proxy on the same host with a trusted certificate, restricted studio network access and an upstream Host header of 127.0.0.1. Terminate HTTPS with the studio certificate. Reject plaintext requests. Overwrite X-Forwarded-Proto with the actual scheme and restrict loopback access to the trusted proxy. Always overwrite X-Briefcase-Network from trusted network identity. Use studio only for verified on-site traffic and remote for approved private remote access. Reject unclassified sources. Never pass these headers from a workstation. Except for GET /ready the backend requires both the HTTPS scheme and a network classification. Enroll the first developer device on site. Remote sessions require an enrolled developer device or an individually approved personal device with remote access enabled for its owner. A forwarded header alone provides no encryption. Preserve Authorization, X-Device-*, Range, Content-Range and X-File-SHA256 headers. Allow 4 MiB chunks, up to 24 MiB metadata requests, streaming downloads and up to 30 minutes for final verification. Do not log passwords, tokens, device keys, bodies or account files. No public port forwarding. Client endpoint is the managed Windows string HKLM\SOFTWARE\Briefcase\SharedService containing the trusted HTTPS origin without a path. Configure only after certificate and access verification.

The database, API and backup service use unless-stopped restart policies. Enable the Docker engine on boot. Check service state after any reboot. Health checks report failure but do not automatically restart a hung process. Review docker compose -p briefcase logs --tail 40 locally. The backup health check can take 30 seconds to turn healthy. Set up independent alerting for unhealthy services, missing backups and low disk space. Server-side Windows metrics and workstation Ollama status are unavailable inside this Linux container.

## Backups, updates and recovery

A backup runs on backup service start and roughly every 24 hours. The backups directory receives a PostgreSQL custom archive, a .files manifest and a SHA-256 file. The objects/ directory holds one verified copy per immutable file. Every backup rechecks existing object hashes. On a large installation schedule enough time and disk throughput for these reads. Incomplete uploads are excluded. Keep objects/ across backup dates. Objects and abandoned uploads are not automatically pruned. Monitor available space and budget for independent copies. Archive listing is checked before publishing the checksum. Complete archives older than 30 days are pruned after a successful scheduled backup. They contain sensitive data, including historical activity records. The files are not encrypted by the script. Protect the volume, restrict access, and replicate complete sets including objects/ to independent encrypted storage. Check retention with the studio. Keep a trusted copy of the checksums. Incomplete .partial files require inspection. A local backup does not protect against loss of the NAS.

Run an extra backup before changes. Verify checksums and rehearse recovery. Never use down -v on a real project.

~~~sh
docker compose -p briefcase run --rm --no-deps backup once
~~~

For recovery use a separate clean release directory, new private secrets from prepare.sh, a different Compose name, and an unused host port. Copy the trusted .dump, .files, .sha256 and objects/ tree into the new backups directory. Ensure UID 1654 can read them and write to the empty files/ directory. For older database-only backups use the matching older recovery package first. Use the filename without either suffix as ARCHIVE_STEM. The restore command refuses an existing application schema. Do not initialize accounts on a restore target.

~~~sh
export BRIEFCASE_PORT=15188
docker compose -p briefcase-recovery up -d --wait db
docker compose -p briefcase-recovery -f compose.yaml -f restore.yaml run --rm --no-deps backup restore ARCHIVE_STEM
docker compose -p briefcase-recovery up -d --wait api
~~~

Verify sign-in, assignments, invoices, package bytes and a representative report before an authorized cutover. Prevent writes to both copies. Keep the prior database offline and intact until acceptance. Start scheduled backups for the chosen active copy. For an upgrade first preserve the old package and database backup, test against a restored copy, stop the original services during an agreed maintenance window and replace only release files while retaining files/, secrets, backups and the same project name. Use the previous release against its matching restored database if rollback is needed.

## Developer overview

The shared developer dashboard refreshes every 15 seconds while visible and idle. Storage measures the project files volume in the API container. Monitor PostgreSQL, the backup volume and the physical NAS separately. CPU and RAM readings unavailable in the container stay blank. The response metric measures the database probe. The last successful backup timestamp is recorded after the archive, file list and checksums are written. No timestamp or more than 26 hours triggers a warning. Restoration clears the inherited status. Run a new backup after a restore. Verify independent backup replication and routinely test recovery.

For automatic version comparison, serve the approved ClickOnce public directory from channel/ or mirror only its final StudioHub.application into channel/ after each successful publication. For an existing server create channel/ alongside files/ before upgrading. Keep it readable by the API container, writable only by the release operator. Never expose the server directory through the web server. The API reads the manifest version without downloading or installing updates. Missing or malformed metadata shows as unavailable. Device versions are last reported at sign-in and are informational. The signed ClickOnce client handles update verification separately.

## Limits before studio rollout

The shared Windows app stages files up to 256 GiB each. Metadata still has a 24 MiB cap. The standalone app and inline legacy endpoints keep their previous limits. Old inline files remain readable. Files above 64 MiB require manual review or smaller previews for AI. Retrying an identical upload within a project resumes from the server offset. Download partials live only in the current session. Check capacity on both devices, including temporary ZIPs. Test large transfers and backups on the intended storage before use. Validate physical clients, custom permissions, backup retention, signing, migration, concurrent studio use, external recovery and the trusted network endpoint before live rollout. This bundle does not expose the NAS, register Windows devices or install anything automatically.
