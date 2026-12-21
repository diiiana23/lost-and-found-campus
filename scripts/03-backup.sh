#!/usr/bin/env bash
# Backup consistent al SQLite + cheilor de sesiune. Nu sterge date.
source "$(dirname "$0")/common.sh"
need sqlite3; need scp
ssh_options
umask 077
mkdir -p "$BACKUP_DIR"
target="$(mktemp -d "$BACKUP_DIR/azure-$(date -u +%Y%m%dT%H%M%SZ).XXXXXX")"
ssh "${SSH_OPTIONS[@]}" "$REMOTE" 'sudo -n bash -s' <<'REMOTE_BACKUP'
set -euo pipefail
install -d -o lostfound -g lostfound -m 700 /var/lib/lostfound/backups
sudo -u lostfound sqlite3 -bail /var/lib/lostfound/lostfound.db ".timeout 10000" ".backup '/var/lib/lostfound/backups/export.db'"
[[ "$(sqlite3 /var/lib/lostfound/backups/export.db 'PRAGMA integrity_check;')" == ok ]]
REMOTE_BACKUP
ssh "${SSH_OPTIONS[@]}" "$REMOTE" 'sudo -n cat /var/lib/lostfound/backups/export.db' > "$target/lostfound.db"
[[ "$(sqlite3 "$target/lostfound.db" 'PRAGMA integrity_check;')" == ok ]] || die "Backup invalid."
ssh "${SSH_OPTIONS[@]}" "$REMOTE" 'sudo -n tar -czf - -C /var/lib/lostfound keys' > "$target/session-keys.tar.gz"
printf 'Backup DB si chei salvat in: %s\n' "$target"
printf 'Fotografiile sunt in Blob Storage. Inainte de stergerea storage-ului, salveaza-le separat conform README.\n'
