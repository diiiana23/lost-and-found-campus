#!/usr/bin/env bash
# Status este read-only. retry-pending retrimite numai operatiile inca neprocesate.
source "$(dirname "$0")/common.sh"
[[ $# == 1 ]] || die "Utilizare: bash scripts/06-queue.sh status|logs|retry-pending"
case "$1" in
  status)
    az_account
    az servicebus queue show -g "$RESOURCE_GROUP" --namespace-name "$SERVICE_BUS_NAMESPACE" \
      -n "$SERVICE_BUS_QUEUE" --query '{status:status,active:countDetails.activeMessageCount,deadLetter:countDetails.deadLetterMessageCount}' -o table
    ssh_options
    ssh "${SSH_OPTIONS[@]}" "$REMOTE" "sudo -n -u lostfound sqlite3 -header -column /var/lib/lostfound/lostfound.db \"SELECT (SELECT count(*) FROM NotificationOutbox WHERE SentAtUtc IS NULL) AS unsent, (SELECT count(*) FROM NotificationOutbox o WHERE NOT EXISTS (SELECT 1 FROM ProcessedOperations p WHERE p.OperationId='notification:' || o.NotificationId)) AS unprocessed;\""
    ;;
  logs)
    ssh_options
    ssh "${SSH_OPTIONS[@]}" "$REMOTE" 'sudo -n journalctl -u lostfound --since "15 minutes ago" --no-pager -n 150'
    ;;
  retry-pending)
    ssh_options
    ssh "${SSH_OPTIONS[@]}" "$REMOTE" "sudo -n -u lostfound sqlite3 /var/lib/lostfound/lostfound.db \".timeout 10000\" \"UPDATE NotificationOutbox SET SentAtUtc=NULL WHERE NOT EXISTS (SELECT 1 FROM ProcessedOperations p WHERE p.OperationId='notification:' || NotificationOutbox.NotificationId); SELECT changes();\""
    printf 'Operatiile neprocesate sunt programate pentru retrimitere. Mesajele din DLQ raman disponibile pentru diagnostic.\n'
    ;;
  *) die "Alege status, logs sau retry-pending." ;;
esac
