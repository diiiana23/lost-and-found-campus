# Lost & Found Campus
Platforma web pentru gestionarea obiectelor pierdute si gasite in campus.

## Problema si obiectivul
Informatiile despre obiectele pierdute sau gasite in campus sunt distribuite frecvent in grupuri si mesaje separate, fiind dificil de urmarit. Astfel, proiectul propune o aplicatie web care centralizeaza anunturile si permite revendicarea obiectelor, urmarirea recuperarii lor si notificarea studentilor interesati. Aplicatia va utiliza serviciile Microsoft Azure.

## Utilizatori si functionalitati
Aplicatia va avea doua roluri: **student** si **moderator**.

Studentii autentificati vor putea publica anunturi cu titlu, descriere, categorie, tip (pierdut/gasit), locatie, data si o fotografie optionala. Vor putea consulta si filtra anunturile dupa tip, categorie, data si locatie, precum si modifica propriile anunturi.

Locatiile vor fi predefinite. Fiecare student va putea selecta si modifica lista locatiilor urmarite. La publicarea unui anunt de tip „gasit” intr-o locatie urmarita, studentul va primi o notificare in aplicatie.

Pentru un obiect gasit, studentul va putea trimite o revendicare cu detalii justificative. Autorul anuntului va accepta sau respinge cererea, iar solicitantul va fi notificat. Acceptarea unei revendicari va inchide celelalte cereri pentru acel obiect. Dupa recuperare, anuntul va deveni „rezolvat” si nu va mai accepta revendicari.

Moderatorul va putea ascunde anunturile nepotrivite si consulta revendicarile pentru verificare.

## Arhitectura propusa
- **C# / ASP.NET Core si Azure App Service:** aplicatia web si API-ul.
- **Azure SQL Database:** anunturi, revendicari, locatii, preferinte si notificari.
- **Azure Blob Storage:** fotografiile asociate anunturilor.
- **Azure Service Bus si Azure Functions:** procesarea asincrona a notificarilor pentru locatiile urmarite si deciziile asupra revendicarilor.

Mesajele vor contine identificatori, fara fotografii sau secrete. Procesarea repetata a unui mesaj nu va crea notificari duplicate.

## Securitate si networking
Aplicatia va include autentificare si autorizare in backend, pe baza rolului si a proprietarului anuntului. Detaliile revendicarilor vor fi accesibile doar solicitantului, autorului anuntului si moderatorului. Mecanismul concret de login va fi stabilit in etapa de implementare.

Comunicarea publica va utiliza HTTPS. Baza de date va avea accesul public dezactivat, iar backendul o va accesa prin VNet Integration, Private Endpoint si Private DNS. Accesul la fotografii va fi controlat prin backend. Pentru accesul la serviciile Azure se vor folosi Managed Identity si permisiuni limitate, unde sunt suportate. Secretele necesare vor fi pastrate in afara repository-ului.

## Deployment, observabilitate si rezultat
Crearea si configurarea resurselor, publicarea aplicatiei si stergerea infrastructurii de dezvoltare vor fi scriptate cu Azure CLI. Logurile si Application Insights vor permite urmarirea erorilor si a procesarii notificarilor.

Rezultatul urmarit este un flux functional: publicare anunt, notificarea studentilor interesati, revendicare, decizie si inchidere dupa recuperare. 

Repository-ul va contine codul, scripturile si instructiunile de rulare.

Pentru termenul din 21 decembrie, obiectivul este o versiune in mare parte functionala, cu aplicatia ruland local si dependintele necesare documentate. 

## Documentatie
[Specificatia functionala](Functionalitati.docx)
