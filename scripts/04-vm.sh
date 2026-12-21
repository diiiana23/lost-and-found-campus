#!/usr/bin/env bash
source "$(dirname "$0")/common.sh"
[[ $# == 1 ]] || die 'Utilizare: bash scripts/04-vm.sh status|start|stop'
az_account
case "$1" in
  start) az vm start -g "$RESOURCE_GROUP" -n "$VM_NAME" -o none ;;
  stop) az vm deallocate -g "$RESOURCE_GROUP" -n "$VM_NAME" -o none ;;
  status) ;;
  *) die 'Alege status, start sau stop.' ;;
esac
az vm get-instance-view -g "$RESOURCE_GROUP" -n "$VM_NAME" \
  --query "instanceView.statuses[?starts_with(code, 'PowerState/')].displayStatus" -o tsv
