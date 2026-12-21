#!/usr/bin/env bash
# Creeaza numai coada de notificari si rolurile VM-ului. Nu modifica site-ul existent.
source "$(dirname "$0")/common.sh"
az_account
printf 'Azure for Students: %s\nService Bus Basic: %s (%s)\n' "$SUBSCRIPTION_ID" "$SERVICE_BUS_NAMESPACE" "$SERVICE_BUS_REGION"
az provider register --namespace Microsoft.ServiceBus --wait -o none
# VM-ul trebuie sa existe si sa aiba deja identitate gestionata.
principal_id="$(az vm show -g "$RESOURCE_GROUP" -n "$VM_NAME" --query identity.principalId -o tsv)"
[[ -n "$principal_id" && "$principal_id" != None ]] || die "Ruleaza mai intai 01-provision.sh; identitatea VM lipseste."
namespace_id="$(az servicebus namespace list -g "$RESOURCE_GROUP" --query "[?name=='$SERVICE_BUS_NAMESPACE'].id | [0]" -o tsv)"
if [[ -z "$namespace_id" || "$namespace_id" == None ]]; then
  az servicebus namespace create -g "$RESOURCE_GROUP" -n "$SERVICE_BUS_NAMESPACE" \
    -l "$SERVICE_BUS_REGION" --sku Basic --disable-local-auth true \
    --minimum-tls-version 1.2 -o none
else
  [[ "$(az servicebus namespace show -g "$RESOURCE_GROUP" -n "$SERVICE_BUS_NAMESPACE" --query sku.name -o tsv)" == Basic ]] || die "Namespace-ul exista cu alt nivel. Nu il modificam automat."
  az servicebus namespace update -g "$RESOURCE_GROUP" -n "$SERVICE_BUS_NAMESPACE" \
    --disable-local-auth true --minimum-tls-version 1.2 -o none
fi
az servicebus queue create -g "$RESOURCE_GROUP" --namespace-name "$SERVICE_BUS_NAMESPACE" \
  -n "$SERVICE_BUS_QUEUE" --max-size 1024 --lock-duration PT1M --max-delivery-count 10 \
  --default-message-time-to-live P14D --enable-dead-lettering-on-message-expiration true -o none
queue_id="$(az servicebus queue show -g "$RESOURCE_GROUP" --namespace-name "$SERVICE_BUS_NAMESPACE" -n "$SERVICE_BUS_QUEUE" --query id -o tsv)"
# Rolurile sunt limitate la aceasta coada. Basic nu foloseste duplicate detection.
for role_name in 'Azure Service Bus Data Sender' 'Azure Service Bus Data Receiver'; do
  role_id="$(az role definition list --name "$role_name" --query '[0].name' -o tsv)"
  [[ -n "$role_id" && "$role_id" != None ]] || die "Nu gasesc rolul: $role_name"
  existing="$(az role assignment list --scope "$queue_id" --include-inherited \
    --query "[?principalId=='$principal_id' && ends_with(roleDefinitionId, '$role_id')].id" -o tsv)"
  if [[ -z "$existing" ]]; then
    az role assignment create --assignee-object-id "$principal_id" --assignee-principal-type ServicePrincipal \
      --role "$role_id" --scope "$queue_id" -o none
  fi
done
printf '\nCoada pregatita: %s / %s\n' "$SERVICE_BUS_FQDN" "$SERVICE_BUS_QUEUE"
printf 'Rolurile pot necesita aproximativ 5 minute pentru propagare. Apoi ruleaza backup si deployment.\n'
