# Deployment Lost & Found Campus

Ruleaza comenzile din radacina repository-ului, in terminalul Mac. `install-vm.sh` este apelat automat pe Linux, nu se ruleaza pe Mac. Este o adaptare pentru VM + SQLite + Blob Storage; laboratorul 8 foloseste Container Apps + Terraform, nu aceasta topologie.

## Pregatire o singura data

Folderul `scripts` se afla langa `src` si `sql`. Pentru o clona noua, creeaza configuratia locala:

```bash
cp scripts/config.example.sh scripts/config.local.sh
bash -n scripts/01-provision.sh
```

Verifica `config.local.sh`: abonamentul Students, calea cheii existente, emailul pentru certificat si IP-ul tau public in `ADMIN_CIDR`. Acest fisier este ignorat de Git. Cheia privata se pastreaza in afara proiectului. Nu modifica abonamentul la Pay-As-You-Go.

Ai nevoie de Azure CLI autentificat (`az login`), SDK .NET 10, OpenSSH, curl, tar si sqlite3. Operatorul trebuie sa poata crea resurse si atribui roluri. Nu instala Azure CLI si nu face `az login` pe VM: aplicatia foloseste managed identity.

## Actualizarea VM-ului existent

Prima conectare a fost facuta prin IP. Pentru scripturi, inregistreaza si numele DNS in known_hosts printr-o conectare manuala:

```bash
ssh -i ~/Downloads/vm-lostfound-dev_key.pem azureuser@lostfound-diana23.austriaeast.cloudapp.azure.com
```

Pentru masina existenta, amprenta verificata prin Azure este `SHA256:/Qi4xcP8V9Faavfe8tnNFcly/pTdOY+uxpFpmOADqRk`. Accepta numai daca valoarea coincide. Dupa conectare ruleaza `exit` pentru a reveni pe Mac. Pentru o VM recreata verifica noua amprenta prin Azure.

```bash
# O singura data inainte de primul deployment cu coada:
bash scripts/05-servicebus.sh
# La fiecare actualizare:
bash scripts/03-backup.sh
bash scripts/02-deploy.sh
```

Nu da backupul ca argument la actualizare. Baza existenta si cheile sesiunilor raman in `/var/lib/lostfound`. Scriptul salveaza si un backup SQLite pe VM inainte de actualizare. Fiecare versiune de cod ajunge intr-un director separat din `/opt/lostfound-releases`. Daca pornirea noii versiuni esueaza, scriptul incearca sa reporneasca serviciul anterior. Fisierele versiunilor vechi nu sunt sterse automat.

Se verifica schema/integritatea DB, raspunsul aplicatiei, 401 pentru API fara autentificare si raspunsul HTTPS public. Aceste verificari nu inlocuiesc testul in browser: login, anunt nou, incarcare fotografie, vizualizare din alt cont. Propagarea unui rol nou pentru Blob Storage poate dura.

## Recrearea infrastructurii

Implicit, scripturile citesc `scripts/config.local.sh`. Pentru o instalatie separata, pregateste un fisier cu alte nume pentru grupul de resurse, VM, storage, DNS si namespace-ul Service Bus. Pastreaza-l in afara Git si transmite calea numai comenzilor pentru acel mediu:

```bash
LOSTFOUND_CONFIG_FILE="$HOME/Documents/lostfound-backups/config.recreate.sh" \
bash scripts/01-provision.sh
```

Acelasi prefix este necesar pentru deployment, backup, status si loguri in mediul de test. Fara prefix, comenzile folosesc configuratia instalatiei originale. Nu exporta variabila global daca alternezi intre medii. Fisierul de configuratie nu creeaza resurse singur; acestea sunt create la rularea scriptului de provisionare. Numele globale trebuie sa fie disponibile.

Pentru configuratia implicita:

```bash
bash scripts/01-provision.sh
```

Comanda poate crea resurse taxabile din creditul Students. Foloseste aceleasi nume ca resursele actuale. Pe VM-ul existent nu schimba dimensiunea, nu il sterge si nu il recreeaza. Creeaza storage/container privat, NSG, retea, IP public static cu DNS, VM Ubuntu 24.04 x64, StandardSSD LRS si identitate. Rolul nou este limitat la containerul photos; o atribuire existenta, mostenita de la storage account, este reutilizata.

Disponibilitatea SKU-ului si cotele se pot schimba. Numele de storage si DNS trebuie sa fie libere daca resursele au fost sterse. Daca schimbi numele storage-ului, modifica `STORAGE_ACCOUNT` si importa fotografiile. URI-ul este transmis aplicatiei prin configuratie.

Pe o VM noua, verifica amprenta SSH prin comanda `az vm run-command invoke` afisata de script. Conecteaza-te manual cu cheia si compara amprenta inainte de `yes`. Scripturile de transfer cer o amprenta deja cunoscuta si nu dezactiveaza verificarea. Daca VM-ul a fost recreat, amprenta se schimba: verifica noua valoare prin Azure inainte de a elimina intrarea veche din known_hosts.

Pe VM noua, pentru restaurarea bazei:

```bash
bash scripts/02-deploy.sh "$HOME/Documents/lostfound-backups/lostfound-backup.db"
```

Sau, pentru o baza noua (doar categorii si locatii, fara conturi):

```bash
bash scripts/02-deploy.sh
```

Restaurarea este acceptata numai daca baza nu exista deja pe VM. Inregistrarea creeaza conturi Student. Pentru un moderator, inregistreaza contul in UI si promoveaza-l administrativ in SQLite; scriptul nu creeaza parole implicite. La recreare fara restaurarea cheilor sesiunilor, utilizatorii se autentifica din nou.

Instalarea configureaza systemd, Nginx, runtime ASP.NET Core 10, directorul SQLite privat si HTTPS. Pentru un certificat nou, Certbot accepta automat termenii Let's Encrypt folosind emailul din configuratie; ruleaza scriptul numai daca esti de acord. Certbot si Nginx trebuie sa poata comunica prin porturile 80/443, DNS-ul trebuie sa indice spre VM. Reinnoirea existenta este pastrata; certificatele noi folosesc webroot si hook de reload Nginx.

Verificare manuala a reinnoirii, in terminalul Azure:

```bash
sudo /snap/bin/certbot renew --dry-run
```

## Backup si fotografii

```bash
bash scripts/03-backup.sh
```

Backupul este intr-un director nou datat sub `BACKUP_DIR`, in afara Git. Contine SQLite si cheile sesiunilor; trateaza-l ca date private. SQLite este salvat cu `.backup`, nu prin copierea unui fisier activ. Scriptul nu salveaza fotografiile.

Inainte de a sterge storage account-ul, descarca separat fotografiile pe Mac. Pentru contul actual, utilizatoarea are deja Storage Blob Data Contributor. Pe un abonament nou, atribuie operatorului acest rol numai daca are nevoie de export/import. Dupa incarcare/stergeri, asteapta terminarea cererilor inainte de backup, pentru o demonstratie cu DB si fotografii coerente.

```bash
mkdir -p "$HOME/Documents/lostfound-backups/photos"
az storage blob download-batch --account-name stlf317562778 --source photos \
  --destination "$HOME/Documents/lostfound-backups/photos" --auth-mode login
```

Restaurare in containerul nou (pastreaza structura numelor):

```bash
az storage blob upload-batch --account-name stlf317562778 --destination photos \
  --source "$HOME/Documents/lostfound-backups/photos" --auth-mode login --overwrite false
```

Nu sterge grupul sau storage-ul pana nu ai verificat exportul fotografiilor si al bazei. Backupul de DB singur contine doar numele fotografiilor, nu imaginile. Scripturile nu executa stergeri de resurse cloud.

## Oprire si repornire

```bash
bash scripts/04-vm.sh stop
bash scripts/04-vm.sh status
bash scripts/04-vm.sh start
```

Stop foloseste `az vm deallocate`. Calculul nu mai este taxat in starea deallocated; discul, IP-ul si Blob Storage pot continua sa consume credit. Oprirea nu sterge datele. Accesul SSH este limitat la ADMIN_CIDR; actualizeaza-l si ruleaza 01-provision daca reteaua ta isi schimba IP-ul. Nu deschide portul 5000 sau un port de baza de date in internet.

## Limite si validare

Au fost verificate compilarea, testele locale, backupul si actualizarea VM-ului existent. Pe 21 decembrie 2026, `01-provision.sh` si `02-deploy.sh` au fost executate pentru o instalatie noua intr-un grup separat. Au functionat HTTPS, inregistrarea conturilor, incarcarea si vizualizarea unei fotografii si livrarea unei notificari prin Service Bus. Grupul temporar a fost sters dupa test, iar inexistenta lui a fost confirmata cu `az group exists`.

[Dovezi si pasi parcursi](../docs/validation/recreation.md). Testul a folosit o baza noua; restaurarea unui backup pe o VM noua si revenirea automata dupa un deployment esuat nu au fost testate prin acest scenariu.

Documentatie actuala: [Azure CLI VM](https://learn.microsoft.com/cli/azure/vm/), [IP public](https://learn.microsoft.com/cli/azure/network/public-ip), [Certbot](https://certbot.eff.org/instructions?os=snap&ws=nginx).

## Coada de notificari

`01-provision.sh` include Service Bus Basic; `05-servicebus.sh` configureaza separat coada pe infrastructura existenta. `06-queue.sh status|logs` verifica procesarea; `retry-pending` reprogrameaza numai operatiile neprocesate dupa remedierea cauzei. Vezi [fluxul, testele si recuperarea](../docs/servicebus.md). Verificarea HTTP singura nu confirma livrarea mesajelor.
