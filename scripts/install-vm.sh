#!/usr/bin/env bash
# Rulat de 02-deploy.sh pe VM, cu sudo; nu se ruleaza pe Mac.
set -euo pipefail
[[ "$EUID" == 0 && $# == 6 ]] || { echo 'Utilizare interna: sudo bash install-vm.sh stage fqdn container-uri email servicebus-fqdn queue'; exit 1; }
stage="$1"; fqdn="$2"; container_uri="$3"; email="$4"; servicebus_fqdn="$5"; servicebus_queue="$6"
exec 9>/run/lock/lostfound-deploy.lock
flock -n 9 || { echo 'Alt deployment ruleaza deja.'; exit 1; }
[[ -d "$stage/app" && -f "$stage/sql/01-schema.sql" ]] || exit 1
if [[ -f /var/lib/lostfound/lostfound.db && -f "$stage/restore.db" ]]; then
  echo 'Baza exista deja. Ruleaza actualizarea fara argumentul backup.db; nu suprascriem datele.' >&2
  exit 1
fi
export DEBIAN_FRONTEND=noninteractive
apt-get update
apt-get install -y aspnetcore-runtime-10.0 nginx sqlite3 curl ca-certificates snapd
dotnet --list-runtimes | grep -q '^Microsoft.AspNetCore.App 10\.'
id lostfound >/dev/null 2>&1 || useradd --system --user-group --home-dir /var/lib/lostfound --shell /usr/sbin/nologin lostfound
install -d -o lostfound -g lostfound -m 700 /var/lib/lostfound /var/lib/lostfound/keys /var/lib/lostfound/backups
stamp="$(date -u +%Y%m%dT%H%M%SZ)-$$"
db=/var/lib/lostfound/lostfound.db
if [[ -f "$db" ]]; then
  sudo -u lostfound sqlite3 -bail "$db" ".timeout 10000" ".backup '/var/lib/lostfound/backups/before-$stamp.db'"
else
  new_db="$(mktemp /var/lib/lostfound/init.XXXXXX)"
  if [[ -f "$stage/restore.db" ]]; then
    cp "$stage/restore.db" "$new_db"
  else
    cat "$stage/sql/01-schema.sql" "$stage/sql/02-seed.sql" "$stage/sql/03-auth.sql" | sqlite3 -bail "$new_db" >/dev/null
  fi
  [[ "$(sqlite3 "$new_db" 'PRAGMA integrity_check;')" == ok ]]
  [[ -z "$(sqlite3 "$new_db" 'PRAGMA foreign_key_check;')" ]]
  chown lostfound:lostfound "$new_db"
  chmod 600 "$new_db"
  mv "$new_db" "$db"
fi
[[ "$(sudo -u lostfound sqlite3 "$db" 'PRAGMA integrity_check;')" == ok ]]
# Migratie aditiva: se poate repeta; backupul de mai sus precede orice schimbare.
sudo -u lostfound sqlite3 -bail "$db" ".timeout 10000" < "$stage/sql/04-notification-outbox.sql"
# Verifica schema folosita de aplicatie, fara a reaplica scripturi peste date existente.
sudo -u lostfound sqlite3 -bail "$db" 'SELECT count(*) FROM Users; SELECT count(*) FROM UserCredentials; SELECT count(*) FROM Announcements;' >/dev/null

release="/opt/lostfound-releases/$stamp"
install -d -m 755 "$release"
cp -R "$stage/app/." "$release/"
chown -R root:root "$release"
chmod -R u=rwX,go=rX "$release"

# Directiva se afla in contextul http. Nu dublam setarea existenta din nginx.conf.
if ! nginx -T 2>&1 | grep -E '^[[:space:]]*server_names_hash_bucket_size[[:space:]]+(128|256|512|1024)[[:space:]]*;' > /dev/null; then
  printf 'server_names_hash_bucket_size 128;\n' > /etc/nginx/conf.d/lostfound-hash.conf
fi
install -d -m 755 /var/www/letsencrypt/.well-known/acme-challenge
if [[ ! -x /snap/bin/certbot ]]; then
  snap install --classic certbot
fi
cert_dir="/etc/letsencrypt/live/$fqdn"
if [[ ! -f "$cert_dir/fullchain.pem" ]]; then
  # Inainte de certificat publicam numai challenge-ul, fara formularul de login prin HTTP.
  cat > /etc/nginx/sites-available/lostfound <<EOF
server {
    listen 80;
    server_name $fqdn;
    location /.well-known/acme-challenge/ { root /var/www/letsencrypt; }
    location / { return 503; }
}
EOF
  ln -sfn /etc/nginx/sites-available/lostfound /etc/nginx/sites-enabled/lostfound
  nginx -t
  systemctl enable --now nginx
  systemctl reload nginx
  # Aceeasi utilizatoare a acceptat deja termenii; emailul este in configuratia locala.
  /snap/bin/certbot certonly --webroot -w /var/www/letsencrypt -d "$fqdn" \
    --non-interactive --agree-tos --email "$email"
fi
cat > /etc/nginx/sites-available/lostfound <<EOF
server {
    listen 80;
    server_name $fqdn;
    location /.well-known/acme-challenge/ { root /var/www/letsencrypt; }
    location / { return 301 https://$fqdn\$request_uri; }
}
server {
    listen 443 ssl;
    server_name $fqdn;
    ssl_certificate $cert_dir/fullchain.pem;
    ssl_certificate_key $cert_dir/privkey.pem;
    ssl_protocols TLSv1.2 TLSv1.3;
    client_max_body_size 6m;
    location / {
        proxy_pass http://127.0.0.1:5000;
        proxy_http_version 1.1;
        proxy_set_header Host \$host;
        proxy_set_header X-Real-IP \$remote_addr;
        proxy_set_header X-Forwarded-For \$remote_addr;
        proxy_set_header X-Forwarded-Proto \$scheme;
    }
}
EOF
ln -sfn /etc/nginx/sites-available/lostfound /etc/nginx/sites-enabled/lostfound
nginx -t
systemctl enable --now nginx
systemctl reload nginx
install -d -m 755 /etc/letsencrypt/renewal-hooks/deploy
printf '#!/bin/sh\n/usr/sbin/nginx -t && /bin/systemctl reload nginx\n' > /etc/letsencrypt/renewal-hooks/deploy/lostfound-nginx.sh
chmod 755 /etc/letsencrypt/renewal-hooks/deploy/lostfound-nginx.sh

unit=/etc/systemd/system/lostfound.service
previous_unit="/var/lib/lostfound/backups/service-$stamp"
had_unit=no
if [[ -f "$unit" ]]; then cp "$unit" "$previous_unit"; had_unit=yes; fi
rollback() {
  echo 'Pornirea noii versiuni a esuat. Revenim la serviciul anterior, daca exista.' >&2
  if [[ "$had_unit" == yes ]]; then
    cp "$previous_unit" "$unit"
    systemctl daemon-reload
    systemctl restart lostfound || true
  else
    systemctl stop lostfound || true
  fi
}
trap rollback ERR
cat > "$unit" <<EOF
[Unit]
Description=Lost and Found Campus
Wants=network-online.target
After=network-online.target

[Service]
WorkingDirectory=$release
ExecStart=/usr/bin/dotnet $release/LostAndFound.Web.dll
User=lostfound
Group=lostfound
Environment=ASPNETCORE_ENVIRONMENT=Production
Environment=ASPNETCORE_URLS=http://127.0.0.1:5000
Environment=Database__Path=/var/lib/lostfound/lostfound.db
Environment=DataProtection__Path=/var/lib/lostfound/keys
Environment=Storage__ContainerUri=$container_uri
Environment=Notifications__Mode=ServiceBus
Environment=ServiceBus__FullyQualifiedNamespace=$servicebus_fqdn
Environment=ServiceBus__QueueName=$servicebus_queue
Restart=on-failure
RestartSec=5
UMask=0077
NoNewPrivileges=true
PrivateTmp=true
ProtectHome=true
ProtectSystem=full

[Install]
WantedBy=multi-user.target
EOF
systemctl daemon-reload
systemctl enable lostfound
systemctl restart lostfound
curl --fail --silent --show-error --retry 10 --retry-connrefused --retry-delay 2 http://127.0.0.1:5000/ -o /dev/null
[[ "$(curl --silent --show-error -o /dev/null -w '%{http_code}' http://127.0.0.1:5000/api/auth/me)" == 401 ]]
systemctl is-active --quiet lostfound
trap - ERR
printf 'Release instalat: %s\nBaza pastrata: %s\n' "$release" "$db"
