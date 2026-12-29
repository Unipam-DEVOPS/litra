# Litra 1.2 su iPhone

Il pacchetto contiene i sorgenti MAUI, i contratti condivisi e lo script per il Mac. Il passaggio di compilazione C# è stato verificato per iPhone e simulatore ARM64. Firma, compilazione nativa e prova fisica richiedono un Mac. La schermata di login si può provare subito nel simulatore. Per accedere serve l'API 1.2 sulla rete aziendale.

## 1. Prepara il Mac

1. Installa **Xcode** da Apple, aprilo, accetta le condizioni e installa i componenti iOS. Se manca il simulatore, scarica un runtime iOS da **Xcode → Settings → Components**. La versione di Xcode deve essere compatibile con il workload .NET per iOS. [Versioni e requisiti di .NET per iOS](https://github.com/dotnet/macios/releases)
2. Installa il [pacchetto SDK .NET 10 per macOS](https://dotnet.microsoft.com/it-it/download/dotnet/10.0). Per un Mac con chip Apple scegli Arm64, per un Mac Intel scegli x64 se supportato dalla versione di Xcode. L'SDK include gli strumenti di compilazione.
3. Copia `Litra-Mac-1.2.0.zip` in Download e aprilo una volta. Entra nella cartella estratta che contiene `Litra.Mobile`, `Litra.Contracts` e `deploy`. Se la cartella ha un nome diverso, digita `cd ` nel Terminale, trascina la cartella dal Finder e premi Invio.

Esegui nel Terminale, una riga per volta. Lo ZIP contiene un `global.json` per selezionare la versione 10 dell'SDK.

```bash
cd ~/Downloads/Litra
dotnet --version
xcodebuild -version
sudo dotnet workload install maui
dotnet workload list
```

La prima versione deve iniziare con 10. Se Xcode risulta assente malgrado l'installazione, controlla **Xcode → Settings → Locations → Command Line Tools** e seleziona Xcode. Se hai installato .NET solo nel tuo profilo, esegui il comando di installazione del workload senza `sudo`. [Guida Microsoft all'installazione](https://learn.microsoft.com/en-us/dotnet/maui/get-started/installation?view=net-maui-10.0)

## 2. Avvia il simulatore

```bash
bash deploy/avvia-ios.sh simulatore
```

Il primo avvio può richiedere alcuni minuti. Il comando usa `dotnet build Litra.Mobile/Litra.Mobile.csproj -t:Run -f net10.0-ios`. Per scegliere un simulatore preciso usa `xcrun simctl list devices available` e passa il suo identificativo come secondo argomento dopo `simulatore`. [Comandi di compilazione Microsoft](https://learn.microsoft.com/en-us/dotnet/maui/ios/cli?view=net-maui-10.0)

## 3. Prepara la firma per un iPhone vero

1. Collega l'iPhone sbloccato via USB, autorizza il Mac e aggiungi l'account Apple in **Xcode → Settings → Apple Accounts**. Da iOS 16, dopo l'abbinamento attiva **Impostazioni → Privacy e sicurezza → Modalità sviluppatore** e conferma dopo il riavvio. [Guida Apple alla modalità sviluppatore](https://developer.apple.com/documentation/xcode/enabling-developer-mode-on-a-device?changes=__3_1)
2. Per una prova personale, se non hai già un profilo, crea in Xcode un progetto vuoto **iOS → App** in una cartella separata. In **Signing & Capabilities** scegli il tuo Team, attiva **Automatically manage signing** e imposta **Bundle Identifier** a `it.litra.mobile`. Se lo distribuirà l'azienda, usa il Team aziendale e il suo identificativo approvato. Seleziona l'iPhone come destinazione e avvia l'app vuota una volta per fare predisporre certificato e profilo. Il progetto vuoto serve solo alla firma. [Guida Apple per i dispositivi fisici](https://developer.apple.com/documentation/xcode/running-your-app-on-simulated-or-physical-devices?changes=_1%2C_1%2C_1%2C_1)
3. Se Xcode indica che l'identificativo è già occupato, scegline uno univoco nel progetto di appoggio. Prima di lanciare lo script, esegui `export LITRA_IOS_BUNDLE_ID="il.tuo.id"` sostituendo il valore con quello scelto. Usalo solo se differisce da `it.litra.mobile`.
4. Da **Xcode → Window → Devices and Simulators** seleziona l'iPhone e copia **Identifier**. Se nella versione di Xcode in uso compare **Device Hub**, apri i dettagli del dispositivo da lì. Torna nella cartella di Litra nel Terminale.

```bash
bash deploy/avvia-ios.sh iphone
```

Incolla l'Identifier quando viene richiesto. Lo script seleziona la build di sviluppo per il dispositivo. Se manca un profilo compatibile verifica Team, Bundle Identifier, certificato con chiave privata e registrazione del dispositivo. [Profilo di sviluppo .NET MAUI](https://learn.microsoft.com/en-us/dotnet/maui/ios/device-provisioning/manual-provisioning?view=net-maui-10.0)

Il profilo gratuito Personal Team dura sette giorni. Alla scadenza dovrai ricompilare e reinstallare. Per una distribuzione ai dipendenti occorre scegliere un canale aziendale del programma Apple. [Limiti e programmi Apple](https://developer.apple.com/help/account/basics/about-your-developer-account)

## 4. Prova il login e la biometria

- Collega l'iPhone al Wi-Fi dei dipendenti. Apri [la verifica del server](http://10.0.1.42:8181/health) in Safari e controlla che risponda con `{"status":"ok"}`. Alla prima richiesta di Litra consenti l'accesso alla rete locale. La verifica di salute conferma la raggiungibilità, mentre il login con username richiede che sia già attiva l'API 1.2.
- Puoi usare la mail attuale nel campo Username finché l'amministratore la sostituisce in **Profilo → Gestisci utenti**. Da quel momento usa il nuovo username e la stessa password.
- Con la password definitiva attiva **Attiva accesso biometrico** e conferma con Face ID o Touch ID. Usa solo dispositivi personali. Chi ha dati biometrici registrati sull'iPhone potrebbe sbloccare Litra. I dati della sessione sono nel portachiavi e sono vincolati alle biometrie registrate. [Autenticazione locale Apple](https://developer.apple.com/documentation/LocalAuthentication/accessing-keychain-items-with-face-id-or-touch-id)
- Metti l'app in background, poi riaprila. Prova l'annullamento, quindi sblocca la sessione. È necessaria la rete aziendale per riconfermarla con il server. Lo sblocco non estende le 12 ore. Dopo **Esci dall'account**, scadenza o reset della password, serve un nuovo login. Il passaggio in background con biometria attiva può far perdere modifiche non salvate.
- L'accesso HTTP è limitato nell'app al server previsto. Password e token sul percorso dal telefono all'API restano in chiaro. La biometria protegge il dato salvato sul dispositivo. Per l'uso aziendale è consigliato HTTPS interno. [Configurazione delle eccezioni di rete Apple](https://developer.apple.com/documentation/BundleResources/Information-Property-List/NSAppTransportSecurity/NSExceptionDomains)

