# Litra

Registro aziendale del gasolio per Android. Il telefono usa l’API via HTTPS. Solo il servizio si connette a SQL Server. Per le operazioni è necessaria la connessione alla rete aziendale o alla VPN.

## Primo avvio

1. Segui la [guida per IIS e SQL Server su due server distinti](docs/Installazione.md). Configura il primo amministratore durante l’avvio del servizio. Non ci sono password predefinite o registrazioni pubbliche.
2. Accedi dal telefono con l’URL HTTPS del servizio, l’email e la password dell’amministratore.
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
| `Litra.Mobile` | App Android in .NET MAUI, schermate e disegno animato del serbatoio |
| `Litra.Api` | API ASP.NET Core e [schema SQL](Litra.Api/Sql/Schema.sql) |
| `Litra.Contracts` | Formato delle richieste e delle risposte condiviso |
| `litra` | Classi di dominio del progetto iniziale |
| `tests/Test-Api.ps1` | Collaudo automatico con API e SQL Server LocalDB temporanei |

## Compilazione dai sorgenti

Apri `litra.slnx` in Rider. Per Android occorrono il workload MAUI Android per .NET 10, JDK 17 e la piattaforma Android SDK 36. Per compilare da PowerShell nella cartella della soluzione, configura i percorsi degli SDK se il rilevamento automatico non li trova.

```powershell
dotnet publish .\Litra.Api\Litra.Api.csproj -c Release -o .\artifacts\api
dotnet publish .\Litra.Mobile\Litra.Mobile.csproj -c Release -f net10.0-android -p:AndroidPackageFormats=apk -o .\artifacts\android
```

Per eseguire i test di integrazione segui la sezione 5 della guida. I test non richiedono credenziali aziendali.

L’APK di collaudo usa la chiave di sviluppo. Per la distribuzione aziendale configura una chiave di firma permanente in un archivio protetto e incrementa `ApplicationVersion` a ogni aggiornamento. Conserva una copia sicura della chiave. Il passaggio da una firma di prova a quella aziendale richiede di disinstallare la copia di prova e accedere di nuovo. I movimenti confermati rimangono nel database del server.
