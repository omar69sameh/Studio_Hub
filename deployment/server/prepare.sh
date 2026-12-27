#!/bin/sh
set -eu
cd "$(dirname "$0")"
umask 077
test ! -e private || { echo "Private directory already exists. Preserve the original secrets."; exit 1; }
mkdir -m 700 private
mkdir -p backups files channel
chmod 755 channel
chown 1654:1654 backups files
chmod 700 backups files
for key in pg_admin db_password; do
  od -An -N32 -tx1 /dev/urandom | tr -d ' \n' > "private/$key"
  test "$(wc -c < "private/$key")" -eq 64
  chmod 444 "private/$key"
done
chmod 755 app
chmod 644 app/* create-user.sql backup.sh
echo "Secrets generated under private/. Back them up securely before starting the database."
