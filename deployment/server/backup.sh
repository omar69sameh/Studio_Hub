#!/bin/sh
set -eu
umask 077
cd /backups
export PGHOST=db PGDATABASE=briefcase PGUSER=briefcase_app PGCONNECT_TIMEOUT=8
export PGPASSFILE=/tmp/pgpass
printf 'db:5432:briefcase:briefcase_app:%s\n' "$(cat /run/secrets/db_password)" > "$PGPASSFILE"
backup() {
  name="briefcase-$(date -u +%Y%m%dT%H%M%S)-$(hostname)"
  test "$(psql -XAtc 'SELECT version FROM briefcase_lab.permanent_installation')" = 1
  pg_dump -Fc --no-owner --no-privileges --schema=briefcase_lab -f "$name.partial"
  pg_restore --list "$name.partial" >/dev/null
  mv "$name.partial" "$name.dump"
  # Files are immutable. Capture after the dump so every committed reference is included.
  mkdir -p objects
  psql -XAt -v ON_ERROR_STOP=1 -c "SELECT lower(digest)||'  '||substr(project,9)||'/'||replace(id::text,'-','') FROM briefcase_lab.desktop_files WHERE ready" > "$name.files.tmp"
  while read -r digest key; do
    if ! test -f "objects/$key"; then
      mkdir -p "objects/${key%/*}"
      cp "/files/$key" "objects/$key.$name.partial"
      echo "$digest  objects/$key.$name.partial" | sha256sum -c --status
      mv "objects/$key.$name.partial" "objects/$key"
    else
      echo "$digest  objects/$key" | sha256sum -c --status
    fi
  done < "$name.files.tmp"
  mv "$name.files.tmp" "$name.files"
  sha256sum "$name.dump" "$name.files" > "$name.sha256.tmp"
  mv "$name.sha256.tmp" "$name.sha256"
  psql -X -v ON_ERROR_STOP=1 -c "INSERT INTO briefcase_lab.backup_status(completed_at) VALUES(clock_timestamp()) ON CONFLICT(singleton) DO UPDATE SET completed_at=excluded.completed_at"
  echo "Verified archive directory and saved $name.dump"
}
case "$1" in
  once) backup ;;
  schedule)
    while :; do
      backup
      # Prune only complete scheduled archives, after a successful backup.
      find . -maxdepth 1 -name 'briefcase-*.sha256' -mtime +29 -type f | while read -r file; do
        rm -f -- "${file%.sha256}.dump" "${file%.sha256}.files" "$file"
      done
      sleep 86400 &
      wait $!
    done ;;
  restore)
    case "${2:-}" in ''|*[!A-Za-z0-9_-]*) echo "Supply archive stem only"; exit 2;; esac
    test "$(psql -XAtc "SELECT to_regnamespace('briefcase_lab') IS NULL")" = t || { echo "Restore requires a fresh database"; exit 1; }
    test "$(sha256sum "$2.dump" "$2.files")" = "$(cat "$2.sha256")" || { echo "Archive checksum mismatch"; exit 1; }
    test -z "$(ls -A /files)" || { echo "Restore requires empty file storage"; exit 1; }
    if test -s "$2.files"; then
      if grep -Ev '^[0-9a-f]{64}  SH-[0-9]{3,9}/[0-9a-f]{32}$' "$2.files"; then exit 1; fi
      (cd objects && sha256sum -c --status "../$2.files")
      while read -r digest key; do
        mkdir -p "/files/${key%/*}"
        cp "objects/$key" "/files/$key"
      done < "$2.files"
      (cd /files && sha256sum -c --status "/backups/$2.files")
    fi
    pg_restore --single-transaction --exit-on-error --no-owner --no-privileges -d briefcase "$2.dump"
    test "$(psql -XAtc 'SELECT version FROM briefcase_lab.permanent_installation')" = 1
    if test "$(psql -XAtc "SELECT to_regclass('briefcase_lab.backup_status') IS NOT NULL")" = t; then
      psql -X -v ON_ERROR_STOP=1 -c "DELETE FROM briefcase_lab.backup_status"
    fi
    echo "Restored and verified permanent workspace" ;;
  *) exit 2;;
esac
