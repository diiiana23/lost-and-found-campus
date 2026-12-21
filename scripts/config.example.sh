# Copiaza in config.local.sh. Acest exemplu nu contine secrete.
SUBSCRIPTION_ID="bf9489cc-fd38-464f-9b8e-4ba130ed079a"
RESOURCE_GROUP="rg-lostfound-dev"
VM_REGION="austriaeast"
STORAGE_REGION="germanywestcentral"
VM_NAME="vm-lostfound-dev"
VM_SIZE="Standard_B2s_v2"
STORAGE_ACCOUNT="stlf317562778"
DNS_LABEL="lostfound-diana23"
ADMIN_USER="azureuser"
SSH_KEY="$HOME/Downloads/vm-lostfound-dev_key.pem"
LE_EMAIL="diana.alexandrescu23@gmail.com"
# IP-ul public al conexiunii de pe Mac, urmat de /32. Actualizeaza daca se schimba.
ADMIN_CIDR="82.76.173.158/32"
BACKUP_DIR="$HOME/Documents/lostfound-backups"

# Service Bus Basic: tarifare dupa operatii. Nu necesita connection string.
SERVICE_BUS_NAMESPACE="sb-lostfound-diana23"
SERVICE_BUS_REGION="germanywestcentral"
SERVICE_BUS_QUEUE="notifications"
