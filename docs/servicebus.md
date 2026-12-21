# Notificari prin Azure Service Bus

## Flux

1. Cererea HTTP salveaza anuntul/revendicarea/decizia si randurile `NotificationOutbox` in aceeasi tranzactie SQLite. HTTP confirma operatia de business, nu livrarea notificarii.
2. `NotificationPublisher` citeste pana la 50 de operatii netrimise. Trimite un mesaj JSON cu `schemaVersion: 1` si `notificationId`; `MessageId` este acelasi GUID. Textul, destinatarul si fotografiile nu circula prin broker.
3. Numai dupa confirmarea brokerului marcheaza `SentAtUtc`. Daca procesul se opreste intre send si aceasta scriere, trimite din nou acelasi ID.
4. `NotificationConsumer` primeste in Peek-Lock, valideaza contractul si creeaza notificarea impreuna cu `ProcessedOperations` intr-o tranzactie. Complete se executa dupa commit.
5. Redelivrarea unui ID procesat se confirma fara a duplica notificarea sau a reseta `IsRead`.

Basic nu are duplicate detection la broker. Idempotenta este implementata in SQLite, inclusiv pentru redelivrari. Consumatorul si publisher-ul ruleaza pe VM-ul existent. Aceasta adapteaza modelul producer/consumer din laboratorul 7; nu foloseste Function App, deoarece datele aplicatiei sunt in SQLite pe VM.

## Configurare

Pe Mac, modul implicit Development este `Local`: un worker citeste outbox-ul si aplica notificarile fara Azure. Acesta nu reprezinta o testare a transportului Service Bus. Migrarea `04-notification-outbox.sql` este aplicata automat, repetabil, la pornire. Datele existente sunt pastrate.

In Production, modul implicit este `ServiceBus`; lipsa configuratiei provoaca o eroare explicita. `install-vm.sh` transmite:

```text
Notifications__Mode=ServiceBus
ServiceBus__FullyQualifiedNamespace=sb-lostfound-diana23.servicebus.windows.net
ServiceBus__QueueName=notifications
```

Conectarea foloseste Managed Identity pe VM si AMQP peste WebSockets/443. Nu exista connection string. Pe Mac, daca setezi explicit modul ServiceBus, este folosit Azure CLI Credential; contul de dezvoltator trebuie sa aiba separat rolurile data-plane. Configurarea normala locala nu necesita aceste roluri.

## Resurse si deployment

`config.local.sh` existent ramane compatibil: noile valori au implicite in `common.sh`. Pentru alte nume, adauga `SERVICE_BUS_NAMESPACE`, `SERVICE_BUS_REGION`, `SERVICE_BUS_QUEUE` in configuratia locala.

```bash
# Idempotent: namespace Basic, SAS dezactivat, coada si doua roluri pentru VM.
bash scripts/05-servicebus.sh
# Pentru o recreare completa, este apelat si de 01-provision.sh.
```

Rolurile VM: Azure Service Bus Data Sender si Data Receiver, limitate la coada. Propagarea poate dura cateva minute. Nu se acorda roluri suplimentare operatorului. Nivelul Basic este tarifat dupa operatii din creditul Students; nu trece la Pay-As-You-Go si nu dezactiva limita de cheltuieli.

Pentru actualizare, porneste VM-ul daca este deallocated, apoi:

```bash
bash scripts/03-backup.sh
bash scripts/02-deploy.sh
```

Installer-ul salveaza backupul DB, aplica migrarea aditiva si pastreaza notificarile vechi. Verificarea HTTP a deployment-ului nu demonstreaza ca mesajele sunt procesate: executa si demonstratia de mai jos. La rollback, versiunea veche poate continua sa scrie notificari direct; randurile outbox neprocesate raman pentru versiunea noua.

## Teste locale

```bash
dotnet run --project tests/NotificationChecks
python3 scripts/test-announcements.py
```

Primul test foloseste SQLite temporar si un transport simulat: confirma rollback-ul, send neconfirmat/retry cu acelasi MessageId, procesarea concurenta a duplicatelor, pastrarea starii citita, atomicitatea si contracte JSON invalide. Nu trimite mesaje Azure.

Al doilea porneste temporar aplicatia in Development si verifica prin HTTP securitatea intre conturi si livrarea locala asincrona pentru locatii, revendicare, acceptare si ascundere. Nu foloseste baza locala a utilizatoarei sau VM-ul. Fiecare test isi sterge numai propriul director temporar.

## Demonstratie si verificare reala

1. Contul B urmareste o locatie; contul A publica un obiect gasit acolo.
2. Dupa cateva secunde, B reincarca Notificarile mele: exact o notificare. A nu primeste notificare pentru propriul anunt.
3. B revendica; A primeste notificarea. A accepta; B primeste decizia.
4. Verifica din terminalul Mac, cu VM pornit:

```bash
bash scripts/06-queue.sh status
bash scripts/06-queue.sh logs
```

Statusul arata mesajele active si dead-letter din Azure, plus operatiile netrimise/neprocesate din SQLite. Logurile trebuie sa includa, pentru acelasi GUID, `trimisa in Service Bus` si `procesata`. Un contor active=0 singur nu demonstreaza procesarea; compara logurile, DB si UI. Verificarea end-to-end in Azure a reusit pentru publicare, revendicare si acceptare pe instalatia principala. Pe 21 decembrie 2026, o instalatie noua a confirmat separat publicarea si notificarea unui al doilea cont prin propria coada Service Bus. [Raportul testului si logurile salvate](validation/recreation.md) documenteaza aceasta verificare. Testele locale pentru duplicate si erori folosesc un transport simulat; scenariile de eroare si DLQ nu au fost testate end-to-end in Azure.

## Erori si recuperare

- Erorile de trimitere pastreaza randul netrimis si se reincearca dupa 15 secunde. Un 403 necesita verificarea rolului si asteptarea propagarii.
- JSON invalid, versiune necunoscuta, ID lipsa sau proprietati suplimentare: dead-letter `InvalidNotificationContract`.
- ID necunoscut in DB: dead-letter `UnknownNotification`; verifica daca brokerul si backupul apartin aceluiasi mediu.
- Eroare SQLite: abandon dupa o pauza, apoi redelivrare limitata de MaxDeliveryCount=10. Erorile/lock-urile pierdute la Complete sunt sigure datorita idempotentei.
- Mesajele din DLQ nu sunt sterse sau retrimise automat. In portal, foloseste Service Bus Explorer cu Microsoft Entra ID; pentru inspectarea continutului, operatorul are nevoie de Data Receiver pe coada. Scriptul nu acorda acest acces implicit.

Dupa remedierea cauzei unei erori, sau daca ai recreat brokerul dar ai restaurat DB, poti programa din nou toate operatiile inca neprocesate:

```bash
bash scripts/06-queue.sh retry-pending
```

Aceasta reseteaza `SentAtUtc` numai unde nu exista ProcessedOperations. Mesajele aflate deja in broker se pot dubla, dar efectul ramane unic; mesajele originale din DLQ raman pentru diagnostic. Outbox-ul si ProcessedOperations nu sunt curatate automat in aceasta versiune. Pentru volume mari sunt necesare politici de retentie si monitorizare suplimentara.

Cand VM-ul este deallocated, publisher-ul si consumatorul nu ruleaza. Brokerul ramane separat de VM. Scriptul configureaza TTL de 14 zile si dead-letter la expirare. Backupul include DB/outbox/ProcessedOperations, nu mesajele brokerului. Nu sterge namespace-ul cu mesaje importante fara un plan de recuperare.

## Surse tehnice

- [SDK oficial .NET](https://www.nuget.org/packages/Azure.Messaging.ServiceBus/7.21.0)
- [Managed Identity si roluri pe coada](https://learn.microsoft.com/en-us/azure/service-bus-messaging/service-bus-managed-service-identity)
- [Niveluri si tarifare](https://azure.microsoft.com/en-us/pricing/details/service-bus/)
