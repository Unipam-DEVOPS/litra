# Litra 1.2 su rete aziendale

| Componente | Configurazione |
|---|---|
| Android e [iPhone](iPhone.md) | App 1.2, login con username e password e sblocco biometrico opzionale. L’indirizzo è preimpostato. |
| Server Linux | `10.0.1.42`, Docker Compose `litra-prod`, servizio `api`, cartella `/opt/docker/litra` |
| API interna | `http://10.0.1.42:8181/api/`, verifica su `http://10.0.1.42:8181/health` |
| SQL Server | `10.0.1.217`, database `Litra`, login SQL dedicato `litra_api`, porta TCP proposta `1433` |
| Altri servizi | PervalSuite conserva la sua porta `8080`, la propria cartella, il runner e le credenziali esistenti. |

## Aggiornare dalla 1.1 alla 1.2

Per l'installazione di Litra già attiva su Linux copia **litra-api-1.2.0.tar.gz** nella home di `paolo`. Puoi usare il file direttamente o estrarlo da `Litra-Server-1.2.0.zip`. Prima di cambiare immagine verifica che non ci siano registrazioni in corso e che sia disponibile il backup aziendale. Usa la cartella e il Compose attivi per mantenere le reti consentite, la configurazione SQL locale e i segreti esistenti.

```bash
cd /opt/docker/litra/release-1.1.0
docker load --input "$HOME/litra-api-1.2.0.tar.gz" && bash deploy/litra.sh rollback 1.2.0
bash deploy/litra.sh status
curl -fsS http://10.0.1.42:8181/health
```

La modalità `rollback` dello script esistente seleziona un'immagine locale per versione senza ricompilarla né ripetere il primo avvio. Solo il servizio API viene ricreato. Verifica che lo stato riporti `litra-api:1.2.0` e che la risposta sia `{"status":"ok"}`. Se il controllo non riesce, verifica i log e la versione effettivamente attiva prima di aggiornare i telefoni. Il precedente Compose di collaudo con `TrustServerCertificate=True` mantiene disabilitata la verifica dell'identità SQL. Il Compose fornito per nuove installazioni la abilita.

L'aggiornamento riutilizza la colonna univoca `litra.Users.Email` come identificativo. Salva uno username al posto della mail quando rinomini un utente. ID, password e movimenti associati restano invariati. La vecchia app riceve ancora il campo email per compatibilità. Distribuisci i client 1.2 prima di iniziare le rinomine. Per i nuovi utenti il modulo di amministrazione richiede la versione 1.2.

## Nuova installazione

**Prima dell’installazione** verifica che la porta 8181 sia libera su Linux, che la porta dell’istanza SQL sia corretta e che i telefoni provengano dalla rete configurata. `10.0.1.0/24` è il valore iniziale proposto. IP e porte aziendali non sono stati collaudati da questa postazione. Non sono previste rotte pubbliche, DNS esterno o un proxy HTTPS.

## 1. Preparare la rete

- Consenti TCP 8181 su `10.0.1.42` solo dalle reti autorizzate dei dipendenti. Applica la regola al traffico inoltrato da Docker o al firewall di rete. Verifica sia un accesso consentito sia un accesso escluso. Evita il port forwarding dal router e la pubblicazione su Internet. [Indicazioni Docker sui firewall](https://docs.docker.com/engine/network/packet-filtering-firewalls/)
- Consenti TCP sulla porta SQL da `10.0.1.42` verso `10.0.1.217` e dalle postazioni DBA autorizzate. I telefoni non hanno bisogno di accedere al database.
- **HTTP lascia in chiaro credenziali, token e movimenti.** Usa password esclusive per Litra e una rete aziendale segregata e controllata. Per attraversare altre reti usa una VPN aziendale. Una rete con lo stesso indirizzamento privato potrebbe presentare un altro host all’app. L’indirizzo fisso e il filtro IP non autenticano il server. [Rischi delle comunicazioni in chiaro su Android](https://developer.android.com/privacy-and-security/risks/cleartext-communications)
- Il collegamento SQL usa TLS con verifica del certificato. Se il certificato SQL riporta un nome DNS al posto dell’IP, usa quel nome in `LITRA_SQL_CERT_NAME`. Per una CA interna copia la catena pubblica di fiducia in formato PEM in `/opt/docker/litra/secrets/sql-ca.pem`, leggibile dall’utente di servizio. Evita chiavi private e lascia attiva la verifica. [Documentazione di SqlClient](https://learn.microsoft.com/en-us/sql/connect/ado-net/encryption-and-certificate-validation)

## 2. Preparare SQL Server su 10.0.1.217

Con SSMS e un account DBA, verifica prima che un eventuale database `Litra` sia quello previsto. Se contiene dati, effettua un backup e confronta lo schema prima di intervenire.

1. Esegui [01-database.sql](../deploy/01-database.sql). Crea il database se assente.
2. **Seleziona il database Litra** nel client SQL, apri [Schema.sql](../Litra.Api/Sql/Schema.sql) ed esegui il file completo. Se hai già eseguito una parte dello script, riparti dall’inizio. Ogni tabella e ogni indice hanno un controllo separato. Gli oggetti presenti e i dati rimangono invariati. Verifica che l’ultima riga restituisca `DatabaseAttivo = Litra`, `TabelleLitra = 6` e `IndiciLitra = 4`. Il conteggio considera solo gli indici applicativi. Le tabelle attese nello schema `litra` sono `Users`, `Vehicles`, `Tanks`, `Movements`, `Sessions` e `Audit`. Alla prima installazione `Users` deve essere vuota. Se il client ha il commit automatico disattivato, conferma le modifiche dopo la verifica.
3. Esegui [02-verifica-login.sql](../deploy/02-verifica-login.sql) su `Litra`. Se leggi `Windows e SQL Server`, l’autenticazione SQL è abilitata. Se leggi `Assente o non visibile`, controlla i login con un account amministrativo. [Microsoft spiega quali autorizzazioni servono per vedere i login](https://learn.microsoft.com/en-us/sql/relational-databases/system-catalog-views/sys-sql-logins-transact-sql).
4. In SSMS collegati all’istanza SQL di `10.0.1.217`. In Esplora oggetti espandi **Sicurezza → Account di accesso** direttamente sotto il server. Se il login manca, scegli **Nuovo account di accesso**, nome `litra_api`, **Autenticazione di SQL Server** e una password dedicata. Mantieni i criteri password e togli la richiesta di cambio obbligatorio al primo accesso. Lascia solo il ruolo server predefinito `public` e lascia invariata la pagina Mapping utenti. Se il login è disabilitato o già usato per altri scopi, verifica con il DBA prima di intervenire. Conserva la password nell’archivio aziendale per il comando `prepare` su Linux. [Guida Microsoft alla creazione del login](https://learn.microsoft.com/en-us/sql/relational-databases/security/authentication-access/create-a-login).
5. In una nuova sessione con commit automatico, seleziona `Litra` ed esegui tutto [03-permessi.sql](../deploy/03-permessi.sql). Lo script crea l’utente del database, riutilizza il ruolo `LitraRuntime` se già presente e assegna i permessi. Verifica `RuoloAssegnato = 1`. Ripetendo il controllo del punto 3 devi ottenere `Attivo`, `Associato`, `1`. Il ruolo permette di aggiornare utenti e veicoli, gestire le sessioni e inserire movimenti e audit. Può cambiare solo lo stato di un serbatoio già creato.

## 3. Primo avvio su Linux 10.0.1.42

Requisiti del pacchetto precompilato sono Linux x86-64, Docker con Compose v2 dotato di `up --wait`, Bash, `flock`, `unzip` e un utente di servizio non root autorizzato a usare Docker. L’accesso a Docker comporta privilegi elevati sul server. Esegui l’installazione e i successivi rilasci con lo stesso account, separato da PervalSuite.

Copia `Litra-Server-1.2.0.zip` nella home di questo utente. Prima di procedere controlla che `/opt/docker/litra` sia libera o riservata a questa installazione e che il comando `ss` non mostri un servizio in ascolto su 8181. Se la porta è occupata occorre concordare una porta diversa e rigenerare anche l’APK.

```bash
ss -ltn 'sport = :8181'
docker compose version
sudo install -d -m 700 -o "$(id -un)" -g "$(id -gn)" /opt/docker/litra
mkdir -p /opt/docker/litra/release-1.2.0
cd /opt/docker/litra/release-1.2.0
unzip "$HOME/Litra-Server-1.2.0.zip"
bash deploy/litra.sh prepare
```

Inserisci la password SQL quando viene richiesta. Lo script prepara `/opt/docker/litra/.env.prod` e il file protetto `/opt/docker/litra/secrets/sql_password`. La password non compare nella configurazione Compose. Il container la legge da un file montato in sola lettura. [Segreti in Docker Compose](https://docs.docker.com/compose/how-tos/use-secrets/)

Verifica il contenuto di `/opt/docker/litra/.env.prod`. I valori di esempio sono i seguenti.

```dotenv
LITRA_NETWORKS=10.0.1.0/24
LITRA_SQL_PORT=1433
LITRA_SQL_CERT_NAME=
```

Se il Wi-Fi usa un’altra sottorete indica i CIDR privati effettivi, separati da virgole. Il controllo si basa sull’indirizzo sorgente visto dal container. Valuta eventuali traduzioni NAT. In modalità LAN diretta gli header del proxy non concedono accesso. Il controllo locale del container può chiamare solo `GET /health` da loopback senza rientrare nella lista.

Avvia l’installazione dalla stessa cartella.

```bash
bash deploy/litra.sh init 1.2.0
bash deploy/litra.sh status
```

Il comando carica l’immagine Docker inclusa. Dai sorgenti senza immagine la compila. Chiede username e password del primo amministratore. La password deve avere da 12 a 128 caratteri. Le passa tramite l’ingresso standard a un container temporaneo che non espone porte. Se ci sono già utenti, le credenziali restano invariate. Il servizio si avvia con `Database__Initialize=false` e attende il controllo di salute con lettura SQL. La porta 8080 interna al container è pubblicata soltanto su `10.0.1.42:8181`.

## 4. Verifica e Android

Da una postazione ammessa, esegui `curl --fail http://10.0.1.42:8181/health`. La risposta attesa è `{"status":"ok"}`. Ripeti dal browser del telefono collegato al Wi-Fi aziendale. Su una rete esclusa il firewall deve bloccare la connessione o l’API deve rispondere con HTTP 403.

Installa l’APK di collaudo, accedi come amministratore e scegli **Configura serbatoio**. Inserisci capacità e giacenza effettiva, anche zero. La giacenza iniziale si conferma una sola volta e non è un carico. Da **Profilo** crea i veicoli, gli utenti e i permessi. Per la distribuzione definitiva usa una chiave di firma aziendale permanente. Il cambio di firma richiede la reinstallazione.

## 5. Rilasci e verifiche

Il [workflow](../.github/workflows/deploy-prod.yml) segue il processo di PervalSuite con un progetto indipendente. Per attivarlo pubblica i sorgenti nel repository privato di Litra e configura un runner Linux autorizzato per quel repository su `10.0.1.42` con etichetta `litra-prod`. Configura l’ambiente GitHub `production` e proteggi il ramo `main`. Il runner usa l’utente del primo avvio. Evita di condividere segreti o cartelle di lavoro con gli altri servizi.

Al push su `main` o su richiesta manuale da quel ramo, il workflow verifica l’API su Windows con LocalDB e compila l’immagine su Linux. Il runner esegue il rilascio del commit verificato solo se i controlli riescono. Il progetto Compose rimane `litra-prod`. I segreti restano fuori dal checkout. L’APK si distribuisce separatamente. Per i test locali sui sorgenti con PowerShell 7, .NET 10, SQL Server LocalDB e `sqlcmd` usa i comandi seguenti.

```powershell
dotnet build .\Litra.Api\Litra.Api.csproj -c Debug
.\tests\Test-Api.ps1
```

Prima di un aggiornamento verifica le eventuali modifiche SQL e conserva un backup. Lo script mantiene l’identificativo dell’ultima immagine funzionante in `/opt/docker/litra/current`. Se il nuovo servizio non supera il controllo, prova a ripristinare l’immagine precedente ancora presente. Per tornare manualmente alla 1.1.0 usa `bash deploy/litra.sh rollback 1.1.0` dalla cartella del rilascio. Il ripristino dell’immagine non modifica il database.

| Sintomo | Verifica |
|---|---|
| API in riavvio | `docker compose -p litra-prod --env-file /opt/docker/litra/.env.prod -f docker-compose.prod.yml logs --tail 60 api`, connettività SQL, certificato, schema e permessi. |
| HTTP 403 | Controlla rete dei telefoni, NAT e `LITRA_NETWORKS`. |
| Il file segreto è illeggibile | Controlla che l’utente Linux sia lo stesso di `prepare` e che possa leggere il file con permessi 600. |
| Nuova configurazione ignorata | Ricrea il container con `bash deploy/litra.sh rollback "$(cat /opt/docker/litra/current)"` per riapplicare la stessa immagine con la configurazione aggiornata. |
