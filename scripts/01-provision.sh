#!/usr/bin/env bash
# Creeaza resurse lipsa; VM-ul existent nu este recreat/redimensionat.
source "$(dirname "$0")/common.sh"
az_account
need ssh-keygen
[[ -f "$SSH_KEY" ]] || die "Lipseste cheia privata existenta: $SSH_KEY"
[[ "$ADMIN_CIDR" =~ ^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+/32$ ]] || die "ADMIN_CIDR trebuie sa fie IPv4/32."
printf 'Abonament: %s\nGrup: %s\nVM: %s (%s, %s)\n' "$SUBSCRIPTION_ID" "$RESOURCE_GROUP" "$VM_NAME" "$VM_REGION" "$VM_SIZE"
for provider in Microsoft.Compute Microsoft.Network Microsoft.Storage; do
  az provider register --namespace "$provider" --wait --output none
done
az group create --name "$RESOURCE_GROUP" --location "$STORAGE_REGION" --output none

storage_id="$(az storage account list -g "$RESOURCE_GROUP" --query "[?name=='$STORAGE_ACCOUNT'].id | [0]" -o tsv)"
if [[ -z "$storage_id" ]]; then
  az storage account create -g "$RESOURCE_GROUP" -n "$STORAGE_ACCOUNT" -l "$STORAGE_REGION" \
    --kind StorageV2 --sku Standard_LRS --access-tier Hot --https-only true \
    --min-tls-version TLS1_2 --allow-blob-public-access false --allow-shared-key-access false -o none
else
  az storage account update -g "$RESOURCE_GROUP" -n "$STORAGE_ACCOUNT" \
    --https-only true --min-tls-version TLS1_2 --allow-blob-public-access false \
    --allow-shared-key-access false -o none
fi
storage_id="$(az storage account show -g "$RESOURCE_GROUP" -n "$STORAGE_ACCOUNT" --query id -o tsv)"
container_id="$storage_id/blobServices/default/containers/photos"
# API de management: nu foloseste shared keys si nu necesita rol data-plane pentru operator.
az rest --method put --url "https://management.azure.com$container_id?api-version=2023-05-01" \
  --body '{"properties":{"publicAccess":"None"}}' -o none

az network nsg create -g "$RESOURCE_GROUP" -n "$NSG_NAME" -l "$VM_REGION" -o none
# Acelasi nume ca regula creata in portal: nu lasam in paralel SSH din Any.
az network nsg rule create -g "$RESOURCE_GROUP" --nsg-name "$NSG_NAME" -n default-allow-ssh \
  --priority 1000 --direction Inbound --access Allow --protocol Tcp \
  --source-address-prefixes "$ADMIN_CIDR" --source-port-ranges '*' \
  --destination-address-prefixes '*' --destination-port-ranges 22 -o none
az network nsg rule create -g "$RESOURCE_GROUP" --nsg-name "$NSG_NAME" -n allow-web \
  --priority 1010 --direction Inbound --access Allow --protocol Tcp \
  --source-address-prefixes '*' --source-port-ranges '*' \
  --destination-address-prefixes '*' --destination-port-ranges 80 443 -o none

vm_id="$(az vm list -g "$RESOURCE_GROUP" --query "[?name=='$VM_NAME'].id | [0]" -o tsv)"
if [[ -z "$vm_id" ]]; then
  az network vnet create -g "$RESOURCE_GROUP" -n "$VNET_NAME" -l "$VM_REGION" \
    --address-prefixes 172.16.0.0/16 --subnet-name "$SUBNET_NAME" --subnet-prefixes 172.16.0.0/24 -o none
  az network public-ip create -g "$RESOURCE_GROUP" -n "$PUBLIC_IP_NAME" -l "$VM_REGION" \
    --sku Standard --allocation-method Static --version IPv4 --dns-name "$DNS_LABEL" -o none
  public_key="$(ssh-keygen -y -f "$SSH_KEY")"
  az vm create -g "$RESOURCE_GROUP" -n "$VM_NAME" -l "$VM_REGION" \
    --image Canonical:ubuntu-24_04-lts:server:latest --size "$VM_SIZE" \
    --admin-username "$ADMIN_USER" --authentication-type ssh --ssh-key-values "$public_key" \
    --security-type TrustedLaunch --enable-secure-boot true --enable-vtpm true \
    --storage-sku StandardSSD_LRS --os-disk-delete-option Delete --nic-delete-option Delete \
    --vnet-name "$VNET_NAME" --subnet "$SUBNET_NAME" --nsg "$NSG_NAME" --nsg-rule NONE \
    --public-ip-address "$PUBLIC_IP_NAME" --assign-identity -o none
else
  [[ "$(az vm show -g "$RESOURCE_GROUP" -n "$VM_NAME" --query location -o tsv)" == "$VM_REGION" ]] || die "VM existenta are alta regiune."
  az network public-ip update -g "$RESOURCE_GROUP" -n "$PUBLIC_IP_NAME" --dns-name "$DNS_LABEL" -o none
  az vm identity assign -g "$RESOURCE_GROUP" -n "$VM_NAME" -o none
fi
principal_id="$(az vm show -g "$RESOURCE_GROUP" -n "$VM_NAME" --query identity.principalId -o tsv)"
[[ -n "$principal_id" ]] || die "Identitatea VM lipseste."
role_id="ba92f5b4-2d11-453d-a403-e96b0029c9fe"
roles="$(az role assignment list --scope "$container_id" --include-inherited \
  --query "[?principalId=='$principal_id' && ends_with(roleDefinitionId, '$role_id')].id" -o tsv)"
if [[ -z "$roles" ]]; then
  az role assignment create --assignee-object-id "$principal_id" --assignee-principal-type ServicePrincipal \
    --role "$role_id" --scope "$container_id" -o none
fi
az vm boot-diagnostics enable -g "$RESOURCE_GROUP" -n "$VM_NAME" -o none
bash "$SCRIPT_DIR/05-servicebus.sh"
printf '\nResurse pregatite. DNS: %s\n' "$FQDN"
printf 'La o VM noua, verifica amprenta SSH inainte de prima conectare:\n'
printf 'az vm run-command invoke -g %s -n %s --command-id RunShellScript --scripts '\''ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub -E sha256'\'' --query "value[].message" -o tsv\n' "$RESOURCE_GROUP" "$VM_NAME"
