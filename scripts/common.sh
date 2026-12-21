#!/usr/bin/env bash
set -euo pipefail
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
die() { printf '%s\n' "$*" >&2; exit 1; }
need() { command -v "$1" >/dev/null || die "Lipseste comanda: $1"; }
# Configuratia alternativa se transmite ca prefix numai comenzilor de test.
config_file="${LOSTFOUND_CONFIG_FILE:-$SCRIPT_DIR/config.local.sh}"
[[ -f "$config_file" ]] || die "Nu gasesc configuratia: $config_file"
source "$config_file"
for setting in SUBSCRIPTION_ID RESOURCE_GROUP VM_REGION STORAGE_REGION VM_NAME VM_SIZE STORAGE_ACCOUNT DNS_LABEL ADMIN_USER SSH_KEY LE_EMAIL ADMIN_CIDR BACKUP_DIR; do
  [[ -n "${!setting:-}" ]] || die "Lipseste configuratia: $setting"
done
[[ "$RESOURCE_GROUP" =~ ^[a-zA-Z0-9_-]+$ ]] || die "Resource group invalid."
[[ "$VM_NAME" =~ ^[a-zA-Z0-9-]+$ && "$ADMIN_USER" =~ ^[a-z][a-z0-9_-]*$ ]] || die "Nume VM/utilizator invalid."
[[ "$VM_REGION" =~ ^[a-z0-9]+$ && "$STORAGE_REGION" =~ ^[a-z0-9]+$ ]] || die "Regiune invalida."
[[ "$STORAGE_ACCOUNT" =~ ^[a-z0-9]{3,24}$ && "$DNS_LABEL" =~ ^[a-z0-9-]+$ ]] || die "Storage/DNS invalid."
[[ "$LE_EMAIL" =~ ^[a-zA-Z0-9._+%-]+@[a-zA-Z0-9.-]+$ ]] || die "Email invalid."
FQDN="$DNS_LABEL.$VM_REGION.cloudapp.azure.com"
NSG_NAME="$VM_NAME-nsg"
PUBLIC_IP_NAME="$VM_NAME-ip"
VNET_NAME="vnet-$VM_REGION-1"
SUBNET_NAME="snet-$VM_REGION-1"
# Valorile implicite pastreaza compatibilitatea cu config.local.sh existent.
SERVICE_BUS_NAMESPACE="${SERVICE_BUS_NAMESPACE:-sb-lostfound-diana23}"
SERVICE_BUS_REGION="${SERVICE_BUS_REGION:-$STORAGE_REGION}"
SERVICE_BUS_QUEUE="${SERVICE_BUS_QUEUE:-notifications}"
[[ "$SERVICE_BUS_NAMESPACE" =~ ^[a-zA-Z][a-zA-Z0-9-]{4,48}[a-zA-Z0-9]$ ]] || die "Namespace Service Bus invalid."
[[ "$SERVICE_BUS_REGION" =~ ^[a-z0-9]+$ && "$SERVICE_BUS_QUEUE" =~ ^[a-zA-Z0-9_-]+$ ]] || die "Regiune/coada Service Bus invalida."
SERVICE_BUS_FQDN="$SERVICE_BUS_NAMESPACE.servicebus.windows.net"
CONTAINER_URI="https://$STORAGE_ACCOUNT.blob.core.windows.net/photos"
az_account() {
  need az
  az account set --subscription "$SUBSCRIPTION_ID"
  [[ "$(az account show --query id -o tsv)" == "$SUBSCRIPTION_ID" ]] || die "Abonament incorect."
}
ssh_options() {
  need ssh
  [[ -f "$SSH_KEY" ]] || die "Nu gasesc cheia: $SSH_KEY"
  SSH_OPTIONS=(-i "$SSH_KEY" -o BatchMode=yes -o StrictHostKeyChecking=yes -o ConnectTimeout=15)
  REMOTE="$ADMIN_USER@$FQDN"
}
