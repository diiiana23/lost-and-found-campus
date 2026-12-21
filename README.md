# Lost & Found Campus

Aplicatie web pentru gestionarea obiectelor pierdute si gasite in campusul Facultatii de Matematica si Informatica, Universitatea din Bucuresti.

Platforma centralizeaza anunturile, permite revendicarea obiectelor si trimite notificari despre obiectele gasite in locatiile urmarite si despre evolutia revendicarilor.

**Aplicatia publicata:** https://lostfound-diana23.austriaeast.cloudapp.azure.com/

Site-ul este disponibil cand masina virtuala este pornita. In afara sesiunilor de lucru si demonstratie, VM-ul poate fi dezalocat pentru reducerea consumului de credit Azure.

## Functionalitati

### Student

Un student autentificat poate:

- publica anunturi de tip **Pierdut** sau **Gasit**;
- completa titlul, descrierea, categoria, locatia si data pierderii/gasirii;
- adauga o fotografie optionala, in format JPEG sau PNG;
- filtra anunturile dupa stare, tip, categorie, locatie si intervalul datei publicarii;
- consulta pagina **Anunturile mele**;
- modifica propriile anunturi active;
- revendica un obiect gasit de alt utilizator;
- accepta sau respinge revendicarile primite la propriile anunturi;
- marca propriul anunt ca rezolvat dupa recuperarea obiectului;
- selecta si modifica locatiile urmarite;
- consulta propriile notificari si le poate marca drept citite.

Aplicatia include **6 categorii** si **19 locatii predefinite**. Intervalul datei publicarii este interpretat in UTC, iar ziua finala este inclusa.

### Moderator

Moderatorul poate, suplimentar:

- ascunde anunturile nepotrivite, cu precizarea motivului;
- consulta revendicarile pentru verificare.

Inregistrarea creeaza exclusiv conturi **Student**. Rolul de moderator este acordat administrativ, nu poate fi ales la inregistrare.

## Anunturi si revendicari

Tipul anuntului, **Pierdut/Gasit**, este separat de starea sa:

| Stare | Comportament |
| --- | --- |
| Activ | Permite operatiile corespunzatoare anuntului. |
| Rezolvat | Obiectul a fost recuperat; nu mai accepta revendicari. |
| Ascuns | Anuntul a fost retras de moderator; ramane accesibil autorului si moderatorului, impreuna cu motivul. |

Un utilizator poate trimite o singura revendicare pentru acelasi anunt. Detaliile justificative sunt vizibile numai solicitantului, autorului anuntului si moderatorului.

Acceptarea unei revendicari:

- inchide celelalte revendicari in asteptare;
- blocheaza cererile noi;
- afiseaza mentiunea **Revendicare acceptata**;
- pastreaza anuntul activ pana la recuperarea efectiva a obiectului.

Autorul marcheaza ulterior anuntul ca rezolvat. Rezolvarea sau ascunderea anuntului inchide revendicarile ramase in asteptare.

## Arhitectura implementata

| Componenta | Implementare |
| --- | --- |
| Aplicatie web si API | C# / ASP.NET Core 10, cu pagini HTML si JavaScript |
| Compute | Azure Virtual Machine, Ubuntu 24.04 LTS |
| Publicare HTTPS | Nginx si certificat Let's Encrypt, gestionat prin Certbot |
| Date relationale | SQLite, pe discul VM-ului |
| Fotografii | Azure Blob Storage, container privat |
| Mesagerie | Azure Service Bus Basic, coada `notifications` |
| Procesare asincrona | Publisher si consumer care ruleaza in fundal in aplicatia de pe VM |
| Acces la serviciile Azure | System-assigned Managed Identity |
| Gestionarea aplicatiei | Serviciu Linux `systemd` |
| Deployment | Scripturi Bash si Azure CLI |

Nginx primeste cererile publice HTTPS si le transmite catre aplicatia ASP.NET Core, care asculta numai pe `127.0.0.1:5000`.

Baza SQLite este pastrata separat de versiunile de cod:

```text
/var/lib/lostfound/lostfound.db
```

Fiecare deployment instaleaza codul intr-un director nou:

```text
/opt/lostfound-releases/<release>
```

## Procesarea notificarilor

Aplicatia genereaza notificari:

- la publicarea unui obiect gasit intr-o locatie urmarita;
- la primirea unei revendicari pentru propriul anunt;
- la acceptarea, respingerea sau inchiderea unei revendicari;
- la ascunderea propriului anunt de catre moderator.

Autorul nu este notificat pentru propriul anunt nou. Editarea unui anunt nu retrimite notificarea initiala.

### Outbox si Service Bus

1. Operatia de business si notificarea de trimis sunt salvate in aceeasi tranzactie SQLite, folosind tabela `NotificationOutbox`.
2. Publisher-ul trimite mesajul catre Azure Service Bus.
3. Mesajul contine numai versiunea contractului si identificatorul notificarii, fara fotografii, textul notificarii sau secrete.
4. Consumer-ul primeste mesajul in modul **Peek-Lock**.
5. Notificarea si inregistrarea din `ProcessedOperations` sunt salvate in aceeasi tranzactie.
6. Mesajul este confirmat prin **Complete** dupa salvarea rezultatului.

O trimitere neconfirmata este reincercata cu acelasi identificator. Procesarea repetata nu creeaza notificari duplicate si nu reseteaza starea unei notificari deja citite.

Mesajele cu un contract invalid sau care nu pot fi procesate sunt gestionate prin **dead-letter queue**. Idempotenta este implementata in aplicatie si SQLite.

Detalii: [Procesarea notificarilor](docs/servicebus.md).

## Securitate

- Autentificare cu email si parola, folosind cookie de sesiune.
- Parole stocate ca hash prin `PasswordHasher`, nu in clar.
- Cookie-uri `HttpOnly`, `SameSite=Strict` si `Secure` in Production.
- Protectie antiforgery pentru cererile API care modifica date.
- Limitarea frecventei cererilor de autentificare.
- Verificarea drepturilor in backend pentru fiecare operatie protejata.
- Restrictionarea accesului la revendicari si notificari dupa utilizator.
- SQLite este un fisier local protejat prin permisiuni Linux, fara endpoint public de baza de date.
- Aplicatia ruleaza sub utilizatorul de sistem dedicat `lostfound`.
- Fotografiile sunt accesate prin backend, dintr-un container privat.
- Fotografiile incarcate sunt validate si re-encodate cu SkiaSharp.
- Accesul VM-ului la Blob Storage si Service Bus foloseste Managed Identity.
- Rolurile Service Bus Data Sender si Data Receiver sunt limitate la coada aplicatiei.
- Autentificarea prin chei partajate este dezactivata pentru storage si namespace-ul Service Bus.
- Porturile web publice sunt 80 si 443; accesul SSH este restrictionat la adresa IP configurata.
- Portul intern 5000 nu este expus public.

Cheile SSH, bazele de date, backupurile si configuratia locala nu se includ in repository.

## Structura proiectului

```text
src/LostAndFound.Web/       Aplicatia ASP.NET Core si interfata web
sql/sqlite/                Schema, date initiale si migrari SQLite
scripts/                   Provisionare, deployment, backup si administrare
tests/NotificationChecks/  Teste pentru procesarea notificarilor
docs/servicebus.md         Fluxul de mesagerie si recuperarea dupa erori
Functionalitati.docx       Specificatia functionala
```

## Rulare locala

### Cerinte

- .NET SDK 10;
- SQLite CLI;
- Azure CLI, pentru accesul local la fotografiile din Azure;
- Python 3, pentru testele HTTP;
- un cont Azure cu acces la containerul de fotografii, daca se testeaza imaginile.

Comenzile se executa din radacina repository-ului.

Pentru o clona noua:

```bash
git clone https://github.com/diiiana23/lost-and-found-campus.git
cd lost-and-found-campus
dotnet restore src/LostAndFound.Web
```

### Initializarea bazei locale

Urmatoarea secventa creeaza baza numai daca fisierul nu exista deja:

```bash
mkdir -p src/LostAndFound.Web/App_Data

LOCAL_DB="src/LostAndFound.Web/App_Data/lostfound.db"

if [ ! -e "$LOCAL_DB" ]; then
  cat sql/sqlite/01-schema.sql \
      sql/sqlite/02-seed.sql \
      sql/sqlite/03-auth.sql |
    sqlite3 -bail "$LOCAL_DB"
else
  echo "Baza locala exista deja; este pastrata."
fi
```

Migrarea aditiva `04-notification-outbox.sql` este aplicata automat la pornirea aplicatiei.

Pentru acces la fotografiile din Azure, autentifica-te cu un cont care are rolul necesar pe storage:

```bash
az login
```

Porneste aplicatia:

```bash
dotnet run --project src/LostAndFound.Web
```

Adresa locala:

```text
http://localhost:5227
```

In Development, notificarile sunt procesate implicit de un worker local, fara Service Bus. Pe VM, in Production, sunt procesate prin Azure Service Bus.

**Datele locale si datele de pe VM sunt separate.** Daca ambele medii folosesc acelasi container Blob Storage, inlocuirea unei fotografii intr-un mediu poate lasa in celalalt o referinta catre fisierul vechi. Pentru medii independente, configureaza containere separate prin `Storage:ContainerUri`.

## Teste automate

Compilare:

```bash
dotnet build src/LostAndFound.Web
```

Verificarea procesarii notificarilor:

```bash
dotnet run --project tests/NotificationChecks
```

Testele verifica migrarea, rollback-ul outbox-ului, retrimiterea dupa o confirmare pierduta, pastrarea `MessageId`, duplicatele, atomicitatea si validarea contractului JSON. Transportul este simulat; testul nu trimite mesaje Azure.

Teste HTTP pentru functionalitati si autorizare:

```bash
python3 scripts/test-announcements.py
```

Acestea verifica lista proprie, filtrele, anunturile ascunse, revendicarile, protectia CSRF, accesul intre conturi si notificarile locale asincrone.

Testele folosesc baze temporare, fara a modifica baza utilizatorului sau datele de pe VM.

## Deployment in Azure

Configuratia se pastreaza in:

```text
scripts/config.local.sh
```

Pentru o clona noua, creeaza fisierul pornind de la exemplu:

```bash
cp scripts/config.example.sh scripts/config.local.sh
```

Completeaza abonamentul, numele resurselor, regiunile, calea cheii SSH, IP-ul administratorului si directorul de backup. Nu suprascrie o configuratie locala existenta.

| Script | Rol |
| --- | --- |
| `01-provision.sh` | Creeaza sau configureaza infrastructura si apeleaza configurarea Service Bus |
| `02-deploy.sh` | Publica pentru Linux x64 si instaleaza o versiune noua pe VM |
| `03-backup.sh` | Salveaza baza SQLite si cheile Data Protection |
| `04-vm.sh` | Afiseaza starea, porneste sau dezaloca VM-ul |
| `05-servicebus.sh` | Configureaza namespace-ul Basic, coada si rolurile VM-ului |
| `06-queue.sh` | Afiseaza starea cozii, logurile si permite reprogamarea operatiilor neprocesate |
| `install-vm.sh` | Configureaza serviciul pe VM; este apelat automat de deployment |

Pentru actualizarea unei instalari existente:

```bash
bash scripts/04-vm.sh start
```

Dupa pornirea VM-ului si disponibilitatea SSH:

```bash
bash scripts/03-backup.sh
```

Daca backupul reuseste:

```bash
bash scripts/02-deploy.sh
```

Deployment-ul pastreaza baza existenta, aplica migrarea aditiva si verifica raspunsul aplicatiei si accesul HTTPS.

Pentru o infrastructura noua, consulta procedura completa din [documentatia de deployment](scripts/README.md), inclusiv verificarea amprentei SSH, configurarea Service Bus si restaurarea datelor.

Resursele folosesc abonamentul **Azure for Students**. Disponibilitatea regiunilor si a dimensiunilor VM depinde de politicile si cotele abonamentului.

## Monitorizare si diagnostic

Aplicatia scrie loguri in jurnalul serviciului `systemd`.

Din terminalul local, cu VM-ul pornit:

```bash
bash scripts/06-queue.sh status
bash scripts/06-queue.sh logs
```

Pentru o notificare procesata prin Azure, logurile includ acelasi identificator in ambele etape:

```text
Notification <id>: trimisa in Service Bus
Notification <id>: procesata; delivery 1
```

Comanda de status afiseaza:

- mesajele active si mesajele din dead-letter queue;
- operatiile outbox netrimise;
- operatiile inca neprocesate.

Un contor gol nu demonstreaza singur procesarea. Verificarea combina logurile, contoarele si notificarea afisata destinatarului.

## Backup si recuperare

```bash
bash scripts/03-backup.sh
```

Backupul contine:

- baza SQLite, inclusiv outbox-ul si operatiile procesate;
- cheile Data Protection folosite de aplicatie.

**Fotografiile din Blob Storage nu sunt incluse.** Ele trebuie exportate separat inaintea stergerii storage-ului.

Backupul nu include mesajele aflate in brokerul Service Bus. Procedurile de restaurare si reprogamare a operatiilor neprocesate sunt descrise in documentatia de deployment si mesagerie.

Nu sterge resursele care contin date inainte de verificarea backupurilor si a exportului fotografiilor.

## Oprirea VM-ului

```bash
bash scripts/04-vm.sh stop
bash scripts/04-vm.sh status
```

Scriptul foloseste dezalocarea VM-ului. In aceasta stare, site-ul si worker-ele aplicatiei nu ruleaza. Datele de pe disc sunt pastrate, iar Blob Storage si Service Bus raman resurse separate.

Dezalocarea reduce consumul asociat procesarii VM-ului, dar nu elimina costurile tuturor resurselor.

## Stadiul validarii

Au fost verificate:

- compilarea si publicarea pentru Linux x64;
- deployment-ul pe VM-ul existent;
- accesul HTTPS si reinnoirea simulata a certificatului;
- incarcarea si vizualizarea fotografiilor in Azure;
- filtrele si pagina Anunturile mele;
- autorizarea si protectia CSRF prin cereri HTTP directe;
- procesarea locala a duplicatelor si recuperarea dupa un send neconfirmat;
- notificarea prin Service Bus pentru publicare, revendicare si acceptare;
- corelarea trimiterii si procesarii prin identificatorul din loguri;
- backupul si dezalocarea VM-ului.

**Crearea infrastructurii si instalarea aplicatiei de la zero au fost verificate pe 21 decembrie 2026**, intr-un grup de resurse separat. Testul a inclus o baza noua, conturi noi, HTTPS, incarcare si vizualizare fotografie si notificare prin Service Bus. Resursele temporare au fost sterse dupa verificare.

Raport si dovezi: [Testul de recreare](docs/validation/recreation.md). Restaurarea unui backup pe un VM nou ramane de verificat separat.

## Documentatie

- [Specificatia functionala](Functionalitati.docx)
- [Deployment, backup si administrare](scripts/README.md)
- [Notificari prin Azure Service Bus](docs/servicebus.md)
- [Raportul testului de recreare](docs/validation/recreation.md)
