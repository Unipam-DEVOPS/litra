# Installare Litra con IIS e SQL Server separati

L’app Android invia le richieste HTTPS all’API. Il server dell’API verifica identità e permessi e legge o aggiorna il database remoto. **Sul telefono si configurano soltanto l’indirizzo dell’API e le credenziali personali.** Litra registra i movimenti dichiarati dagli operatori. Non aziona la pompa e non legge sensori fisici.

I nomi seguenti sono esempi. Sostituiscili con i nomi DNS, la porta e l’identità di servizio della tua azienda prima di eseguire i comandi.

| Dove | Cosa predisporre | Connessioni in ingresso |
|---|---|---|
| Server API, `litra.azienda.example` | Windows Server, IIS 10, ASP.NET Core 10 Hosting Bundle, sito dedicato | HTTPS sulla porta 443 dalla rete dei telefoni o dalla VPN |
| Server dati, `sql.azienda.example` | SQL Server, database dedicato `Litra` | TCP sulla porta dell’istanza, qui 1433, dal server API e dalle sole postazioni amministrative autorizzate |
| Telefono | Versione Android firmata di Litra, accesso alla rete aziendale | Nessuna porta da aprire |

Non esporre SQL Server a Internet o ai telefoni. Mantieni due certificati validi per i rispettivi nomi DNS. Android deve riconoscere la catena del certificato HTTPS di IIS e il server API deve riconoscere quella di SQL Server. Se il certificato SQL dà errore, verifica nome, scadenza e catena di fiducia. Mantieni attiva la verifica del certificato. [Guida Microsoft a TLS con SqlClient](https://learn.microsoft.com/en-us/sql/connect/ado-net/encryption-and-certificate-validation)

## 1. Preparare il database sul server SQL

1. In SQL Server Management Studio connettiti con un account amministrativo e crea un database vuoto chiamato `Litra`.
2. Apri [Litra.Api/Sql/Schema.sql](../Litra.Api/Sql/Schema.sql). **Seleziona Litra nel menu dei database** prima di premere **Esegui**. Lo script crea lo schema `litra` e le tabelle nel database corrente.
3. Esegui `SELECT name FROM sys.tables WHERE schema_id = SCHEMA_ID(N'litra');`. Devono comparire `Users`, `Vehicles`, `Tanks`, `Movements`, `Sessions` e `Audit`. Lascia vuota la tabella degli utenti per il primo avvio.
4. Chiedi all’amministratore del dominio un’identità Windows dedicata al pool IIS. Un gMSA è un account di servizio la cui password è gestita dal dominio. Se lo usi, autorizza il server API a utilizzarlo. [Account gestiti per i servizi Windows](https://learn.microsoft.com/en-us/entra/architecture/service-accounts-group-managed)

Per una nuova installazione, il responsabile SQL può assegnare i privilegi di esecuzione con questo esempio. Sostituisci `DOMINIO\gmsaLitra$` con l’identità effettiva del pool. Se il login esiste già, salta la riga `CREATE LOGIN`. Non assegnare all’API i ruoli `sysadmin` o `db_owner`.

```sql
USE [master];
GO
CREATE LOGIN [DOMINIO\gmsaLitra$] FROM WINDOWS;
GO
USE [Litra];
GO
CREATE USER [LitraApi] FOR LOGIN [DOMINIO\gmsaLitra$];
CREATE ROLE [LitraRuntime];
ALTER ROLE [LitraRuntime] ADD MEMBER [LitraApi];

GRANT SELECT, INSERT, UPDATE ON OBJECT::litra.Users TO [LitraRuntime];
GRANT SELECT, INSERT, DELETE ON OBJECT::litra.Sessions TO [LitraRuntime];
GRANT SELECT, INSERT, UPDATE ON OBJECT::litra.Vehicles TO [LitraRuntime];
GRANT SELECT, INSERT ON OBJECT::litra.Tanks TO [LitraRuntime];
GRANT UPDATE (IsActive) ON OBJECT::litra.Tanks TO [LitraRuntime];
GRANT SELECT, INSERT ON OBJECT::litra.Movements TO [LitraRuntime];
GRANT INSERT ON OBJECT::litra.Audit TO [LitraRuntime];
GO
```

Il ruolo può inserire una rettifica e conservare il movimento originale. Dopo la creazione di un serbatoio può aggiornarne solo lo stato. L’API coordina gli aggiornamenti concorrenti con `sys.sp_getapplock`, disponibile per il ruolo standard `public`. [Autorizzazioni SQL sugli oggetti](https://learn.microsoft.com/en-us/sql/t-sql/statements/grant-object-permissions-transact-sql) · [Blocco applicativo di SQL Server](https://learn.microsoft.com/en-us/sql/relational-databases/system-stored-procedures/sp-getapplock-transact-sql)

## 2. Pubblicare l’API

Se hai ricevuto `Litra-Server.zip`, estrai l’archivio. Trovi già la pubblicazione nella cartella `artifacts\api` e lo script nella cartella `Litra.Api\Sql`. Puoi passare direttamente ai passaggi sul server API. Copia in IIS esclusivamente i file della pubblicazione.

Sul PC di sviluppo con SDK .NET 10 apri PowerShell nella cartella che contiene `litra.slnx`. Il comando seguente prepara i file del sito.

```powershell
dotnet publish .\Litra.Api\Litra.Api.csproj -c Release -o .\artifacts\api
```

Passa ora al server API.

1. Installa il ruolo **Server Web (IIS)** e gli strumenti di gestione. Installa quindi il [Hosting Bundle ASP.NET Core 10](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/iis/hosting-bundle?view=aspnetcore-10.0). Se hai installato prima il bundle, esegui la riparazione dopo aver aggiunto IIS. Pianifica l’eventuale riavvio richiesto.
2. Copia il **contenuto** di `artifacts\api` in una cartella dedicata, ad esempio `C:\Sites\Litra.Api`. Controlla che contenga `Litra.Api.dll` e il file `web.config` generato dalla pubblicazione.
3. In Gestione IIS crea il pool `Litra.Api` con **Nessun codice gestito** e imposta l’identità di servizio concordata con l’amministratore SQL. Assegnale lettura ed esecuzione sulla cartella pubblicata. [Configurazione del pool IIS](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/iis/advanced?view=aspnetcore-10.0)
4. Crea un sito dedicato nella radice di `https://litra.azienda.example/`, associato alla cartella e al pool. Configura il binding HTTPS con nome host, porta 443 e certificato corrispondente. Mantieni il sito fermo fino al termine della configurazione. Abilita l’autenticazione anonima di IIS per inoltrare le richieste all’API, che gestisce direttamente login e sessioni.

## 3. Configurare il servizio e il primo amministratore

Le variabili con doppio trattino basso vengono lette dal processo ASP.NET Core. Impostale per il solo servizio Litra tramite la gestione delle configurazioni aziendale o le [variabili del pool IIS](https://learn.microsoft.com/en-us/iis/configuration/system.applicationhost/applicationpools/add/environmentvariables/). Una variabile assegnata in un terminale PowerShell vale per i programmi avviati da quella sessione. IIS avvia un processo indipendente.

| Variabile | Valore o uso |
|---|---|
| `ConnectionStrings__Litra` | Obbligatoria. Usa la stringa di connessione riportata sotto con il nome SQL effettivo. |
| `ASPNETCORE_ENVIRONMENT` | `Production`. Se è presente anche `DOTNET_ENVIRONMENT`, impostala allo stesso valore. |
| `Database__Initialize` | `false` per impostazione predefinita. Con lo schema già applicato l’API non ha bisogno di creare tabelle. |
| `Bootstrap__Email` | Email di accesso del primo amministratore, solo a database vuoto. |
| `Bootstrap__Password` | Password iniziale univoca di 12–128 caratteri, solo a database vuoto. |
| `Bootstrap__Name` | Facoltativa. Il nome predefinito è `Amministratore`. |
| `TrustedProxy` | Lascia assente con IIS diretto. Per un proxy aggiuntivo concorda la configurazione con chi lo gestisce. Il codice accetta un singolo IP di fiducia. |

Con l’autenticazione integrata Windows la stringa di connessione usa l’identità del processo IIS.

```text
Server=tcp:sql.azienda.example,1433;Database=Litra;Integrated Security=True;Encrypt=True;TrustServerCertificate=False;
```

Se il pool IIS `Litra.Api` è nuovo e l’azienda non ha già configurato queste variabili, puoi aggiungere quelle permanenti con [AppCmd](https://learn.microsoft.com/en-us/iis/configuration/system.applicationhost/applicationpools/add/environmentvariables/). Apri PowerShell come amministratore sul server API e sostituisci il nome del server SQL. Il comando usa soltanto valori privi di password e va eseguito una volta per pool.

```powershell
$appcmd = Join-Path $env:SystemRoot 'System32\inetsrv\appcmd.exe'
$settings = @{
    ConnectionStrings__Litra = 'Server=tcp:sql.azienda.example,1433;Database=Litra;Integrated Security=True;Encrypt=True;TrustServerCertificate=False;'
    ASPNETCORE_ENVIRONMENT = 'Production'
    DOTNET_ENVIRONMENT = 'Production'
    Database__Initialize = 'false'
}
foreach ($key in $settings.Keys) {
    $item = "/+[name='Litra.Api'].environmentVariables.[name='$key',value='$($settings[$key])']"
    & $appcmd set config -section:system.applicationHost/applicationPools $item /commit:apphost
    if ($LASTEXITCODE -ne 0) { throw "Verifica la configurazione di $key nel pool Litra.Api." }
}
```

**Proteggi le credenziali di primo avvio.** Se il sistema di distribuzione può fornire variabili temporanee da un archivio di segreti, usa quel meccanismo per i valori `Bootstrap__*`. Tienili fuori dal repository, dall’APK, dal file `web.config`, dalle righe di comando e dai log. Dopo l’avvio e la verifica dell’accesso, rimuovi i valori temporanei e ricicla il pool.

### Alternativa per il primo avvio manuale

Se non hai un archivio di segreti collegato a IIS, puoi creare l’amministratore avviando la stessa API una sola volta da PowerShell sul server API. Lascia il sito fermo. L’account Windows che esegue questo passaggio deve avere temporaneamente i permessi SQL del ruolo `LitraRuntime`. Lascia nel pool solo la configurazione permanente già descritta.

Apri una nuova finestra PowerShell. Adatta il nome del server SQL. Il processo temporaneo si mette in ascolto esclusivamente sul computer locale, su una porta libera. La creazione dell’amministratore avviene all’avvio e non richiede una chiamata HTTP.

```powershell
Set-Location -LiteralPath 'C:\Sites\Litra.Api'
$env:ConnectionStrings__Litra = 'Server=tcp:sql.azienda.example,1433;Database=Litra;Integrated Security=True;Encrypt=True;TrustServerCertificate=False;'
$env:Database__Initialize = 'false'
$env:ASPNETCORE_ENVIRONMENT = 'Production'
$env:DOTNET_ENVIRONMENT = 'Production'
$env:Bootstrap__Email = Read-Host 'Email del primo amministratore'
$secret = Read-Host 'Password iniziale (12-128 caratteri)' -AsSecureString
try {
    $env:Bootstrap__Password = [System.Net.NetworkCredential]::new('', $secret).Password
    dotnet .\Litra.Api.dll --urls 'http://127.0.0.1:0'
} finally {
    $env:Bootstrap__Password = $null
    $env:Bootstrap__Email = $null
    $secret.Dispose()
}
```

Attendi il messaggio di avvio riuscito, premi **Ctrl+C** e chiudi la finestra. Fai revocare all’account di installazione eventuali privilegi SQL concessi per questo passaggio. Avvia il sito IIS con il suo account di servizio. Il primo amministratore viene creato solo quando `litra.Users` è vuota. Cambiare le variabili in seguito non reimposta la password di un utente esistente.

## 4. Verificare il collegamento e configurare Android

1. Da una postazione sulla rete aziendale esegui `Invoke-RestMethod -Uri 'https://litra.azienda.example/health'`. La risposta attesa è `{"status":"ok"}`. Il controllo esegue anche una lettura SQL con l’identità del servizio.
2. Apri lo stesso indirizzo nel browser del telefono dalla rete aziendale o dalla VPN. Verifica che il certificato sia accettato senza avvisi. Installa la versione Android firmata fornita dall’azienda.
3. Nel campo **Server aziendale** di Litra indica l’indirizzo base `https://litra.azienda.example/`, **senza `/api` o `/health`**. Controlla che il nome sia quello fornito dall’azienda, poi inserisci email e password del primo amministratore e tocca **Accedi**. Scegli una nuova password da **Profilo → Cambia password** e accedi di nuovo.
4. In **Home → Configura serbatoio** oppure **Profilo → Gestisci serbatoi → Nuovo serbatoio**, inserisci nome, ubicazione, capacità e litri di gasolio effettivamente presenti. La giacenza iniziale può essere zero e non può superare la capacità. Verifica la misura prima di confermare. Non registrare la stessa quantità anche come carico.
5. In **Profilo → Gestisci veicoli** inserisci targa e modello. In **Gestisci utenti → Nuovo utente** aggiungi il dipendente, seleziona l’auto abituale e assegna i permessi necessari. Trasmetti la password temporanea con un canale riservato. L’utente dovrà cambiarla prima di accedere alla Home.

I permessi per prelievo, carico, storico completo, rettifica e statistiche sono distinti. La rettifica abilita anche la lettura dello storico completo. L’amministratore può gestire tutti gli utenti e i serbatoi. Un dipendente può scegliere un altro veicolo attivo per il rifornimento. Dopo un cambio di autorizzazioni o un ripristino password, l’utente deve accedere di nuovo.

## 5. Collaudo e gestione

Prima di usare i dati reali, prova un account abilitato solo al prelievo in un ambiente separato. Verifica che veda lo storico personale, che il carico sia bloccato e che il livello si aggiorni dopo un movimento. Se hai anche i sorgenti, puoi eseguire una verifica automatica su Windows con .NET 10, PowerShell 7, SQL Server LocalDB e `sqlcmd` dalla cartella della soluzione.

```powershell
dotnet build .\Litra.Api\Litra.Api.csproj -c Debug
pwsh -NoProfile -File .\tests\Test-Api.ps1
```

Il [test](../tests/Test-Api.ps1) usa un’istanza SQL temporanea isolata e indirizzi locali. Verifica anche il comportamento con due prelievi concorrenti. Per la produzione controlla separatamente rete, certificati e identità IIS.

| Sintomo | Primo controllo |
|---|---|
| IIS segnala 500.30 o 500.31 | Verifica Hosting Bundle, runtime .NET 10, configurazione del pool e registro Applicazione di Windows. |
| `/health` non risponde | Dal server API controlla DNS, porta SQL, certificato SQL, permessi del pool e presenza dello schema nel database corretto. |
| Il telefono non raggiunge l’API | Controlla DNS, VPN, accesso alla porta 443 e certificato HTTPS. Sul telefono `localhost` indica il telefono stesso. |
| Il login riesce ma la Home è inaccessibile | Completa il cambio della password temporanea. Dopo variazioni dei permessi accedi nuovamente. |

Pianifica backup SQL e prove periodiche di ripristino. Conserva una copia della pubblicazione precedente. Prima di ogni aggiornamento verifica le eventuali modifiche allo schema con il responsabile SQL. Lo script iniziale crea gli oggetti mancanti e non aggiorna automaticamente le tabelle esistenti.
