# Test de recreare a infrastructurii

Data: 21 decembrie 2026.
Rezultat: crearea infrastructurii si instalarea aplicatiei de la zero au reusit.

## Scop

Verificarea scripturilor pe o instalatie noua, cu baza SQLite initializata de installer. Instalatia principala din `rg-lostfound-dev` a fost pastrata separat. Testul nu a restaurat baza sau cheile instalatiei principale.

## Mediul temporar

| Resursa | Valoare |
| --- | --- |
| Grup | `rg-lostfound-test-98f7f8cf` |
| VM | `vm-lostfound-test-98f7f8cf` |
| Dimensiune si regiune VM | `Standard_B2s_v2`, `austriaeast` |
| Storage | `stlfd2398f7f8cf`, `germanywestcentral` |
| Service Bus Basic | `sb-lostfound-d23-test-98f7f8cf`, `germanywestcentral` |
| Coada | `notifications` |
| DNS | `lostfound-d23-test-98f7f8cf.austriaeast.cloudapp.azure.com` |

Site-ul temporar nu mai este disponibil, deoarece resursele au fost sterse dupa test.

## Pasi verificati

1. A fost creat un fisier separat de configuratie, incarcat prin `LOSTFOUND_CONFIG_FILE`.
2. `01-provision.sh` a creat resursele, identitatea VM-ului si permisiunile pentru Blob Storage si Service Bus.
3. Amprenta SSH a fost obtinuta prin Azure Run Command si comparata cu amprenta de la prima conectare.
4. `02-deploy.sh` a instalat runtime-ul ASP.NET Core 10, Nginx, SQLite, serviciul systemd si certificatul HTTPS. Verificarea finala a deployment-ului a reusit.
5. Au fost create doua conturi noi. Contul B a urmarit o locatie; contul A a publicat acolo un anunt Gasit cu fotografie.
6. Contul B a putut vedea fotografia si notificarea.
7. Statusul si logurile propriei cozi au confirmat trimiterea si procesarea.
8. Dovezile au fost salvate local, apoi grupul temporar a fost sters. `az group exists --name rg-lostfound-test-98f7f8cf` a returnat `false`.

## Dovezi

- [Statusul cozii si outbox-ului](recreation-status.txt)
- [Logurile serviciului](recreation-logs.txt)

Pentru aceeasi notificare, logurile contin:

```text
Notification 95d09ae4-4a62-4180-a6b8-9375aff7f4c1: trimisa in Service Bus
Notification 95d09ae4-4a62-4180-a6b8-9375aff7f4c1: procesata; delivery 1
```

La verificare: `Active=0`, `DeadLetter=0`, `unsent=0`, `unprocessed=0`. Aceste contoare au fost corelate cu logurile si cu notificarea vizibila in contul B.

## Limitele verificarii

- A fost testata o instalare noua, nu restaurarea datelor dintr-un backup pe un VM nou.
- Nu au fost simulate in Azure incidente de broker, redelivrari, mesaje invalide sau revenirea automata la o versiune anterioara. Testele locale de mesagerie folosesc un transport simulat.
- Logul contine avertismentul Data Protection privind lipsa unui XML encryptor. Cheile sunt pastrate in directorul protejat prin permisiuni Linux; nu se afirma criptarea lor la nivelul aplicatiei.
