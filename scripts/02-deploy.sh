#!/usr/bin/env bash
# Actualizare: fara argument. VM noua: optional calea spre un backup SQLite.
source "$(dirname "$0")/common.sh"
need dotnet; need tar; need scp
ssh_options
# O versiune Production trebuie sa aiba coada pregatita inainte de publicare.
az_account
az servicebus queue show -g "$RESOURCE_GROUP" --namespace-name "$SERVICE_BUS_NAMESPACE" \
  -n "$SERVICE_BUS_QUEUE" --query status -o tsv | grep -qx Active || die "Coada nu este pregatita. Ruleaza 05-servicebus.sh."
[[ $# -le 1 ]] || die "Utilizare: bash scripts/02-deploy.sh [backup.db]"
restore_db="${1:-}"
[[ -z "$restore_db" || -f "$restore_db" ]] || die "Backup inexistent."
[[ -f "$PROJECT_ROOT/src/LostAndFound.Web/LostAndFound.Web.csproj" ]] || die "Pune folderul scripts in radacina repository-ului."
grep -q 'Storage:ContainerUri' "$PROJECT_ROOT/src/LostAndFound.Web/Program.cs" || die "Aplica deployment-config.patch inainte de publicare."
umask 077
work="$(mktemp -d "${TMPDIR:-/tmp}/lostfound-build.XXXXXX")"
trap 'rm -rf "$work"' EXIT
mkdir "$work/app" "$work/sql"
dotnet publish "$PROJECT_ROOT/src/LostAndFound.Web" -c Release -r linux-x64 --self-contained false -o "$work/app"
[[ -f "$work/app/libSkiaSharp.so" ]] || die "Lipseste biblioteca Linux SkiaSharp."
# Niciun fisier de date local nu intra in release.
if find "$work/app" -type f \( -name '*.db' -o -name '*.pem' \) | grep -q .; then
  die "Publicarea contine date/chei. Verifica fisierele din App_Data si proiect."
fi
cp "$PROJECT_ROOT"/sql/sqlite/{01-schema,02-seed,03-auth,04-notification-outbox}.sql "$work/sql/"
cp "$SCRIPT_DIR/install-vm.sh" "$work/"
if [[ -n "$restore_db" ]]; then
  need sqlite3
  [[ "$(sqlite3 "$restore_db" 'PRAGMA integrity_check;')" == ok ]] || die "Backup SQLite invalid."
  cp "$restore_db" "$work/restore.db"
fi
archive_items=(app sql install-vm.sh)
if [[ -n "$restore_db" ]]; then archive_items+=(restore.db); fi
if [[ "$(uname -s)" == Darwin ]]; then
  COPYFILE_DISABLE=1 tar --no-xattrs -czf "$work/release.tar.gz" -C "$work" "${archive_items[@]}"
else
  tar -czf "$work/release.tar.gz" -C "$work" "${archive_items[@]}"
fi
remote_stage="$(ssh "${SSH_OPTIONS[@]}" "$REMOTE" 'mktemp -d /home/'"$ADMIN_USER"'/lostfound-stage.XXXXXX')"
[[ "$remote_stage" =~ ^/home/[a-z0-9_-]+/lostfound-stage\.[a-zA-Z0-9]+$ ]] || die "Director temporar remote invalid."
scp "${SSH_OPTIONS[@]}" "$work/release.tar.gz" "$REMOTE:$remote_stage/release.tar.gz"
ssh "${SSH_OPTIONS[@]}" "$REMOTE" "tar -xzf '$remote_stage/release.tar.gz' -C '$remote_stage' && sudo -n bash '$remote_stage/install-vm.sh' '$remote_stage' '$FQDN' '$CONTAINER_URI' '$LE_EMAIL' '$SERVICE_BUS_FQDN' '$SERVICE_BUS_QUEUE'"
# Stergem numai directorul temporar validat, dupa instalare reusita.
ssh "${SSH_OPTIONS[@]}" "$REMOTE" "rm -rf -- '$remote_stage'"
curl --fail --silent --show-error --retry 5 --retry-delay 2 "https://$FQDN/" -o /dev/null
printf '\nDeployment verificat: https://%s/\nTesteaza si login + incarcare foto din browser.\n' "$FQDN"
