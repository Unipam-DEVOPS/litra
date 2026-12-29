# Litra

Registro aziendale del gasolio per Android e iPhone. L’app 1.2 usa l’API interna su `http://10.0.1.42:8181`. Il container Linux accede al database `Litra` su SQL Server `10.0.1.217`. L’accesso HTTP richiede una rete aziendale protetta. Password e token sul tratto telefono–API viaggiano in chiaro.

## Aggiornamento dalla versione 1.1

Segui la [procedura di aggiornamento dell'API](docs/Installazione.md#aggiornare-dalla-11-alla-12) prima di distribuire i client. Non servono migrazioni SQL. Puoi usare la mail già registrata nel campo Username finché l'amministratore la sostituisce in **Profilo → Gestisci utenti**. Per i nuovi account usa da 3 a 32 caratteri, iniziando con una lettera ASCII o una cifra. Sono consentiti anche punto, trattino e trattino basso.

Il primo accesso richiede la password. Su un dispositivo personale si può attivare lo sblocco biometrico facoltativo per la sessione corrente. Keystore su Android e Keychain su iOS proteggono il token salvato. Al ritorno dal background l'app si blocca se la biometria è attiva. Le modifiche non inviate possono andare perse. Lo sblocco verifica l'accesso con il server e non prolunga la sessione di 12 ore. Logout e revoca richiedono un nuovo accesso.

## Primo avvio

1. Segui la [guida per Linux, Docker Compose e SQL Server](docs/Installazione.md). Configura il primo amministratore con `bash deploy/litra.sh init 1.2.0`. Non ci sono password predefinite o registrazioni pubbliche.
2. Sulla rete aziendale accedi con username e password. L’indirizzo del server è già configurato.
3. Tocca **Configura serbatoio**. Inserisci il nome, l’ubicazione, la capacità e la quantità misurata in litri. Se il serbatoio è vuoto inserisci esplicitamente **0**. La giacenza iniziale si conferma una sola volta e non viene conteggiata tra gli acquisti.
4. In **Profilo → Gestisci veicoli** registra le auto. In **Gestisci utenti** crea un dipendente, seleziona il veicolo abituale e abilita le singole operazioni. Al primo accesso il dipendente deve scegliere una nuova password. Puoi disattivarlo, aggiornare i permessi o reimpostare la password. Queste modifiche revocano le sessioni dell’utente.
5. Per altri depositi usa **Profilo → Gestisci serbatoi** e scegli il serbatoio in Home prima di registrare un movimento.

## Registro

- **Home** mostra la giacenza calcolata partendo dalla misura iniziale, aggiungendo i carichi e sottraendo i prelievi, comprese le rettifiche. Il livello animato rappresenta il registro. L’app non legge sensori e non comanda la pompa. Trascina verso il basso per leggere eventuali movimenti di altri operatori.
- **Pompa → Prelievo** propone l’auto assegnata. Puoi selezionare un’altra auto attiva. Registra i km attuali e i litri. Se riempi completamente il serbatoio dell’auto seleziona **Pieno completato**. Il consumo medio in km/L richiede almeno due pieni, include i rifornimenti parziali intermedi ed esclude il carburante del primo pieno. Per un dato attendibile devono essere registrati tutti i rifornimenti del veicolo.
- **Pompa → Carico** richiede litri, fornitore, prezzo unitario e numero fattura. Il costo mensile rappresenta gli acquisti registrati. I periodi usano il fuso orario italiano.
- **Storico** conserva l’originale. Chi ha il permesso può rettificare una volta i litri del movimento indicandone il motivo. Per annullarlo inserisci zero. Per correggere altri dati annulla e registra di nuovo, rispettando capienza e progressione del contachilometri.
- Se durante un salvataggio perdi la connessione, riprova dallo stesso modulo con gli stessi dati. Prima di aprirne uno nuovo controlla lo storico. Il server riconosce i tentativi ripetuti con lo stesso identificativo.

## Progetti

| Percorso | Contenuto |
|---|---|
| `Litra.Mobile` | App Android e iOS in .NET MAUI, schermate e disegno animato del serbatoio |
| `Litra.Api` | API ASP.NET Core e [schema SQL](Litra.Api/Sql/Schema.sql) |
| `Litra.Contracts` | Formato delle richieste e delle risposte condiviso |
| `litra` | Classi di dominio del progetto iniziale |
| `tests/Test-Api.ps1` | Collaudo automatico con API e SQL Server LocalDB temporanei |

## Compilazione dai sorgenti

Il progetto seleziona iOS su macOS e Android su Windows. Per forzare una piattaforma usa `-p:LitraPlatform=ios` o `-p:LitraPlatform=android`. Per simulatore, firma e installazione su iPhone leggi [Litra su Mac](docs/iPhone.md).

Apri `litra.slnx` in Rider. Per Android occorrono il workload MAUI Android per .NET 10, JDK 17 e la piattaforma Android SDK 36. Per compilare da PowerShell nella cartella della soluzione, configura i percorsi degli SDK se il rilevamento automatico non li trova.

```powershell
docker compose --env-file .env.prod.example -f docker-compose.prod.yml build api
dotnet publish .\Litra.Mobile\Litra.Mobile.csproj -c Release -f net10.0-android -p:AndroidPackageFormats=apk -o .\artifacts\android
```

Per eseguire i test di integrazione segui la sezione 5 della guida. I test non richiedono credenziali aziendali. Esegui `dotnet run --project tests/Sessioni` per simulare il ciclo di accesso del client senza sensore o server.

L’APK di collaudo usa la chiave di sviluppo. Per la distribuzione aziendale configura una chiave di firma permanente in un archivio protetto e incrementa `ApplicationVersion` a ogni aggiornamento. Conserva una copia sicura della chiave. Il passaggio da una firma di prova a quella aziendale richiede di disinstallare la copia di prova e accedere di nuovo. I movimenti confermati rimangono nel database del server.
