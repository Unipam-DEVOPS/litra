#requires -Version 7.0
<#
  Eseguire dopo dotnet build Litra.Api -c Debug, con PowerShell 7 su Windows.
  Richiede sqlcmd e SQL Server LocalDB. Ogni esecuzione usa un'istanza privata,
  un database vuoto e una porta HTTP locale, senza usare i dati dell'azienda.
#>
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

$assembly = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../Litra.Api/bin/Debug/net10.0/Litra.Api.dll')).Path
$dotnet = (Get-Command dotnet.exe -CommandType Application | Select-Object -First 1).Source
$localDb = (Get-Command SqlLocalDB.exe -CommandType Application | Select-Object -First 1).Source
$sqlcmd = (Get-Command sqlcmd.exe -CommandType Application | Select-Object -First 1).Source
$name = 'LitraTest_' + [guid]::NewGuid().ToString('N')
$server = "(localdb)\$name"
$folder = Join-Path ([IO.Path]::GetTempPath()) $name
$dataPath = Join-Path $folder "$name.mdf"
$logPath = Join-Path $folder "$name.ldf"
$adminUsername = 'admin.litra'
$adminPassword = 'T3!' + [guid]::NewGuid().ToString('N')
$initialPassword = 'G5!' + [guid]::NewGuid().ToString('N')
$newPassword = 'D8!' + [guid]::NewGuid().ToString('N')
$resetPassword = 'V7!' + [guid]::NewGuid().ToString('N')
$handler = [Net.Http.HttpClientHandler]::new()
$handler.AllowAutoRedirect = $false
$handler.UseProxy = $false
$client = [Net.Http.HttpClient]::new($handler)
$client.Timeout = [TimeSpan]::FromSeconds(30)
$api = $null
$createdInstance = $false
$createdFolder = $false
$success = @(200, 201, 204)
$invalid = @(400, 404, 409, 422)

function Assert-LitraTest([bool]$Condition, [string]$Message) {
    if (!$Condition) { throw "Verifica fallita. $Message" }
}

function Wait-LitraApi([Diagnostics.Process]$Process) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt 60) {
        if ($Process.HasExited) { throw "L'API è terminata prima di /health con codice $($Process.ExitCode)." }
        try {
            $health = $client.GetAsync('/health').GetAwaiter().GetResult()
            try {
                if ($health.StatusCode -eq 200) { return }
            } finally { $health.Dispose() }
        } catch [Net.Http.HttpRequestException] { }
        Start-Sleep -Milliseconds 250
    }
    throw "L'API locale non è pronta dopo 60 secondi."
}

function Stop-LitraApi([Diagnostics.Process]$Process) {
    if (!$Process.HasExited) {
        $Process.Kill()
        $Process.WaitForExit()
    }
    $Process.Dispose()
}

# Le richieste possono partire prima di attenderne le risposte, per simulare due telefoni.
function Send-LitraRequest([string]$Method, [string]$Path, [string]$Token, $Payload) {
    $request = [Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::new($Method), $Path)
    if ($Token) {
        $request.Headers.Authorization = [Net.Http.Headers.AuthenticationHeaderValue]::new('Bearer', $Token)
    }
    if ($null -ne $Payload) {
        $json = ConvertTo-Json -InputObject $Payload -Depth 8 -Compress
        $request.Content = [Net.Http.StringContent]::new($json, [Text.Encoding]::UTF8, 'application/json')
    }
    [pscustomobject]@{ Request = $request; Task = $client.SendAsync($request) }
}

function Receive-LitraResponse($Pending, [int[]]$Expected) {
    $response = $null
    try {
        $response = $Pending.Task.GetAwaiter().GetResult()
        $status = [int]$response.StatusCode
        $method = $Pending.Request.Method
        $path = $Pending.Request.RequestUri.PathAndQuery
        # Mai stampare richieste, token o credenziali, neanche in caso di fallimento.
        Assert-LitraTest ($status -in $Expected) "$method $path ha restituito HTTP $status, previsto $($Expected -join '/')."
        $result = $null
        if ($status -lt 300 -and $status -ne 204) {
            $content = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
            if ($content) { $result = ConvertFrom-Json -InputObject $content -NoEnumerate }
        }
        [pscustomobject]@{ Status = $status; Data = $result }
    } finally {
        if ($null -ne $response) { $response.Dispose() }
        $Pending.Request.Dispose()
    }
}

function Invoke-LitraApi([string]$Method, [string]$Path, [string]$Token = '', $Payload = $null, [int[]]$Expected = $success) {
    $result = Receive-LitraResponse (Send-LitraRequest $Method $Path $Token $Payload) $Expected
    $result.Data
}

function New-LitraWithdrawal([int]$TankId, [int]$VehicleId, [decimal]$Liters, [int]$Km, [bool]$Full = $false) {
    @{
        requestId = [guid]::NewGuid(); tankId = $TankId; kind = 1; vehicleId = $VehicleId
        liters = $Liters; kilometers = $Km; fullTank = $Full
    }
}

try {
    # Il nome e i percorsi sono generati internamente. Non accettare stringhe di connessione esterne.
    $null = New-Item -ItemType Directory -Path $folder
    $createdFolder = $true
    & $localDb create $name | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Creazione istanza LocalDB $name fallita." }
    $createdInstance = $true
    & $localDb start $name | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Avvio istanza LocalDB $name fallito." }
    $sql = "CREATE DATABASE [$name] ON PRIMARY (NAME = N'$name', FILENAME = N'$($dataPath.Replace("'", "''"))') LOG ON (NAME = N'${name}_log', FILENAME = N'$($logPath.Replace("'", "''"))');"
    & $sqlcmd -S $server -E -C -d master -b -l 30 -Q $sql
    if ($LASTEXITCODE -ne 0) { throw 'Creazione del database temporaneo fallita.' }

    # Riproduce un client che invia ogni istruzione terminata da un punto e virgola
    # separatamente. La prima esecuzione ha lasciato tre tabelle nel database.
    $schema = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot '../Litra.Api/Sql/Schema.sql')
    $statements = @($schema.Split(';') | Where-Object { $_.Trim() } | ForEach-Object { $_.Trim() + ';' })
    $partial = @($statements | Where-Object { $_ -match '(?m)^SET |CREATE SCHEMA|CREATE TABLE litra\.(Vehicles|Users|Tanks)\s*\(' })
    $snapshot = @"
SELECT object_id INTO #Originali FROM sys.tables WHERE schema_id = SCHEMA_ID(N'litra');
IF (SELECT COUNT(*) FROM #Originali) <> 3 THROW 51000, 'Configurazione parziale inattesa.', 1;
"@
    $verify = @"
IF EXISTS (SELECT object_id FROM #Originali EXCEPT SELECT object_id FROM sys.tables)
    THROW 51001, 'Una tabella esistente è stata sostituita.', 1;
IF (SELECT COUNT(*) FROM sys.tables WHERE schema_id = SCHEMA_ID(N'litra')) <> 6
    THROW 51002, 'Tabelle mancanti.', 1;
IF (SELECT COUNT(*) FROM sys.indexes WHERE object_id IN (OBJECT_ID('litra.Sessions'),OBJECT_ID('litra.Movements'))
    AND name IN ('IX_Sessions_User','IX_OneCorrection','IX_TankHistory','IX_VehicleHistory') AND is_disabled=0) <> 4
    THROW 51003, 'Indici mancanti.', 1;
"@
    $batches = $partial + @($snapshot) + $statements + @($verify) + $statements + @($verify)
    ($batches -join "`nGO`n") + "`nGO`n" | & $sqlcmd -S $server -E -C -d $name -b -l 30
    if ($LASTEXITCODE -ne 0) { throw 'Installazione dello schema per istruzioni separate fallita.' }
    Write-Host 'OK  Installazione parziale ripresa e rieseguita, 6 tabelle e 4 indici'

    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $listener.Start()
    try { $port = $listener.LocalEndpoint.Port } finally { $listener.Stop() }
    $url = "http://127.0.0.1:$port"
    $client.BaseAddress = [uri]"$url/api/"
    $start = [Diagnostics.ProcessStartInfo]::new($dotnet)
    $start.WorkingDirectory = Split-Path -Parent $assembly
    $start.ArgumentList.Add($assembly)
    $start.UseShellExecute = $false
    $start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    $start.CreateNoWindow = $true
    foreach ($key in @($start.Environment.Keys)) {
        if ($key -match '^(ASPNETCORE_|DOTNET_)?(Kestrel__Endpoints__|ConnectionStrings__|Database__|Bootstrap__|InternalHttp__|TrustedProxy$|FORWARDEDHEADERS_ENABLED$|URLS$|LITRA_SQL_)') {
            $null = $start.Environment.Remove($key)
        }
    }
    $start.Environment['ASPNETCORE_URLS'] = $url
    $start.Environment['ASPNETCORE_ENVIRONMENT'] = 'Development'
    $start.Environment['DOTNET_ENVIRONMENT'] = 'Development'
    $start.Environment['ConnectionStrings__Litra'] = "Server=$server;Database=$name;Integrated Security=true;Encrypt=true;TrustServerCertificate=true"
    $start.Environment['Database__Initialize'] = 'true'
    $start.Environment['Logging__LogLevel__Default'] = 'Warning'
    # Stesso ingresso standard di docker compose run -T. Il secondo avvio non deve cambiare la password.
    $start.ArgumentList.Add('--bootstrap-admin')
    $start.RedirectStandardInput = $true
    foreach ($password in @($adminPassword, $initialPassword)) {
        $init = [Diagnostics.Process]::Start($start)
        try {
            $init.StandardInput.WriteLine($adminUsername)
            $init.StandardInput.WriteLine($password)
            $init.StandardInput.Close()
            if (!$init.WaitForExit(60000)) { $init.Kill(); throw 'Timeout di inizializzazione.' }
            if ($init.ExitCode -ne 0) { throw 'Inizializzazione amministratore fallita.' }
        } finally { $init.Dispose() }
        $start.Environment['Database__Initialize'] = 'false'
    }
    $start.RedirectStandardInput = $false
    $start.ArgumentList.RemoveAt(1)
    $api = [Diagnostics.Process]::Start($start)
    Wait-LitraApi $api
    Write-Host 'OK  SQL Server LocalDB e API su loopback'

    Invoke-LitraApi GET home -Expected 401
    Invoke-LitraApi POST login -Payload @{username=$adminUsername;password=$initialPassword} -Expected 401
    $session = Invoke-LitraApi POST login -Payload @{username=$adminUsername;password=$adminPassword}
    $admin = $session.token
    Assert-LitraTest ($session.user.isAdmin -and !$session.user.mustChangePassword) 'Primo amministratore.'
    Assert-LitraTest ($session.user.username -ceq $adminUsername) 'Username amministratore.'
    Invoke-LitraApi POST logout $admin | Out-Null

    # Solo nel database LocalDB appena creato. Simula un amministratore della versione 1.1.
    & $sqlcmd -S $server -E -C -d $name -b -Q "UPDATE litra.Users SET Email=N'admin@example.test' WHERE IsAdmin=1"
    if ($LASTEXITCODE -ne 0) { throw 'Preparazione account della versione 1.1 fallita.' }
    $legacy = Invoke-LitraApi POST login -Payload @{email='admin@example.test';password=$adminPassword}
    Assert-LitraTest ($legacy.user.email -ceq 'admin@example.test') 'Compatibilità con il vecchio APK.'
    $adminEdit = @{name=$legacy.user.name;username=$legacy.user.username;isActive=$true;isAdmin=$true}
    $adminPath = "users/$($legacy.user.id)"
    Invoke-LitraApi PUT $adminPath $legacy.token $adminEdit | Out-Null
    $adminEdit.username = 'altro@example.test'
    Invoke-LitraApi PUT $adminPath $legacy.token $adminEdit 400
    $adminEdit.username = '  Admin.Litra  '
    Invoke-LitraApi PUT $adminPath $legacy.token $adminEdit | Out-Null
    Invoke-LitraApi POST logout $legacy.token | Out-Null
    Invoke-LitraApi POST login -Payload @{username='admin@example.test';password=$adminPassword} -Expected 401
    $session = Invoke-LitraApi POST login -Payload @{username=' ADMIN.LITRA ';password=$adminPassword}
    Assert-LitraTest ($session.user.id -eq $legacy.user.id -and $session.user.username -ceq $adminUsername) 'Rinomina dello stesso account.'
    $admin = $session.token
    $dashboard = Invoke-LitraApi GET home $admin
    Assert-LitraTest ($dashboard.tanks.Count -eq 0) 'Il DB di test non deve avere serbatoi precaricati.'
    Invoke-LitraApi POST tanks $admin @{name='Senza livello';location='Milano';capacity=100} 400
    $tank = @{name='Deposito principale';location='Milano';capacity=1000;initialLevel=500}
    Invoke-LitraApi POST tanks $admin $tank | Out-Null
    $badTank = @{name='Fuori limite';location='Milano';capacity=100;initialLevel=101}
    Invoke-LitraApi POST tanks $admin $badTank $invalid
    $dashboard = Invoke-LitraApi GET home $admin
    Assert-LitraTest ($dashboard.tanks.Count -eq 1 -and $dashboard.tanks[0].level -eq 500) 'Giacenza iniziale e capacità.'
    $tankId = $dashboard.tanks[0].id
    Invoke-LitraApi PUT "tanks/$tankId/active" $admin @{} 400
    $historyPath = "tanks/$tankId/movements?skip=0"
    $vehicle = @{plate='AA100AA';model='Auto principale';isActive=$true}
    Invoke-LitraApi POST vehicles $admin $vehicle | Out-Null
    Invoke-LitraApi POST vehicles $admin @{plate='BB200BB';model='Auto sostitutiva';isActive=$true} | Out-Null
    Invoke-LitraApi POST vehicles $admin $vehicle $invalid
    $dashboard = Invoke-LitraApi GET home $admin
    $car = ($dashboard.vehicles | Where-Object plate -EQ 'AA100AA').id
    $otherCar = ($dashboard.vehicles | Where-Object plate -EQ 'BB200BB').id
    $user = @{
        name='Mario Rossi';username='mario.rossi';password=$initialPassword;vehicleId=$car
        isActive=$true;isAdmin=$false;canWithdraw=$true;canDeposit=$false;canCorrect=$false
        canViewAll=$false;canViewStatistics=$false
    }
    foreach ($badName in @('ab', 'a b', '-mario', 'mario@example.test', ('a' * 33))) {
        $badUser = $user.Clone()
        $badUser.username = $badName
        Invoke-LitraApi POST users $admin $badUser 400
    }
    Invoke-LitraApi POST users $admin $user | Out-Null
    $duplicate = $user.Clone()
    $duplicate.username = ' Mario.ROSSI '
    Invoke-LitraApi POST users $admin $duplicate 409
    $users = @(Invoke-LitraApi GET users $admin)
    Assert-LitraTest ($users.Count -eq 2) 'Utente duplicato.'
    $driverId = ($users | Where-Object username -EQ $user.username).id
    $login = @{username=$user.username;password=$initialPassword}
    $first = Invoke-LitraApi POST login -Payload $login
    Assert-LitraTest $first.user.mustChangePassword 'Cambio password obbligatorio per il dipendente.'
    Invoke-LitraApi GET home $first.token -Expected 403
    Invoke-LitraApi POST password $first.token @{currentPassword=$initialPassword;newPassword=$newPassword} | Out-Null
    Invoke-LitraApi GET home $first.token -Expected 401
    Invoke-LitraApi POST login -Payload $login -Expected 401
    $login.password = $newPassword
    $driver = (Invoke-LitraApi POST login -Payload $login).token
    $dashboard = Invoke-LitraApi GET home $driver
    Assert-LitraTest ($dashboard.user.vehicleId -eq $car -and $null -eq $dashboard.tanks[0].stats) 'Auto assegnata e protezione statistiche.'
    Invoke-LitraApi GET users $driver -Expected 403
    Invoke-LitraApi POST tanks $driver @{name='Test';location='Test';capacity=500;initialLevel=10} 403
    Invoke-LitraApi PUT "tanks/$tankId/active" $driver @{isActive=$false} 403
    Write-Host 'OK  Login, ruoli, cambio password obbligatorio, veicoli e giacenza amministrativa'

    $deposit = @{
        requestId=[guid]::NewGuid(); tankId=$tankId; kind=2; liters=200; supplier='Fornitore'
        pricePerLiter=1.80; invoice='TEST-01'
    }
    Invoke-LitraApi POST movements $driver $deposit 403
    $overflow = $deposit.Clone()
    $overflow.requestId = [guid]::NewGuid()
    $overflow.liters = 501
    Invoke-LitraApi POST movements $admin $overflow $invalid
    Invoke-LitraApi POST movements $driver (New-LitraWithdrawal $tankId $car 501 9000) $invalid
    Invoke-LitraApi POST movements $driver (New-LitraWithdrawal $tankId $car 0 9000) $invalid
    Invoke-LitraApi PUT "tanks/$tankId/active" $admin @{isActive=$false} | Out-Null
    Invoke-LitraApi POST movements $driver (New-LitraWithdrawal $tankId $car 10 9000) $invalid
    Invoke-LitraApi PUT "tanks/$tankId/active" $admin @{isActive=$true} | Out-Null

    $withdraw = New-LitraWithdrawal $tankId $car 40 10000 $true
    Invoke-LitraApi POST movements $driver $withdraw | Out-Null
    Invoke-LitraApi POST movements $driver $withdraw | Out-Null
    $different = $withdraw.Clone()
    $different.liters = 25
    Invoke-LitraApi POST movements $driver $different $invalid
    Invoke-LitraApi POST movements $driver (New-LitraWithdrawal $tankId $car 10 9900) $invalid
    Invoke-LitraApi POST movements $admin $deposit | Out-Null
    Invoke-LitraApi POST movements $admin $deposit | Out-Null
    Invoke-LitraApi POST movements $driver (New-LitraWithdrawal $tankId $car 50 10700 $true) | Out-Null
    Invoke-LitraApi POST movements $driver (New-LitraWithdrawal $tankId $otherCar 10 1000) | Out-Null
    $personal = @(Invoke-LitraApi GET $historyPath $driver)
    Assert-LitraTest ($personal.Count -eq 3 -and @($personal | Where-Object userId -NE $driverId).Count -eq 0) 'Storico personale.'
    $history = @(Invoke-LitraApi GET $historyPath $admin)
    Assert-LitraTest ($history.Count -eq 4) 'I tentativi ripetuti non devono creare doppioni.'
    $snapshot = $history[0].id
    $original = $history | Where-Object kilometers -EQ 10700
    $correctionPath = "movements/$($original.id)/correction"
    Invoke-LitraApi POST $correctionPath $admin @{requestId=[guid]::NewGuid();reason='Senza quantità'} 400
    $correction = @{requestId=[guid]::NewGuid();newLiters=35;reason='Errore di lettura'}
    Invoke-LitraApi POST $correctionPath $driver $correction 403
    Invoke-LitraApi POST $correctionPath $admin $correction | Out-Null
    Invoke-LitraApi POST $correctionPath $admin $correction | Out-Null
    $correction.requestId = [guid]::NewGuid()
    Invoke-LitraApi POST $correctionPath $admin $correction $invalid
    $history = @(Invoke-LitraApi GET $historyPath $admin)
    $adjustment = $history | Where-Object kind -EQ 3
    $before = $history | Where-Object id -EQ $original.id
    Assert-LitraTest ($history.Count -eq 5 -and $before.liters -eq 50 -and $before.correctedLiters -eq 35) 'Originale conservato e singola rettifica.'
    Assert-LitraTest ($adjustment.originalId -eq $original.id -and $adjustment.delta -eq 15 -and $adjustment.notes -eq $correction.reason) 'Traccia della rettifica.'
    $page = @(Invoke-LitraApi GET "tanks/$tankId/movements?skip=1&throughId=$snapshot" $admin)
    Assert-LitraTest ($page.Count -eq 3 -and $page[0].id -eq $original.id) 'Paginazione stabile dopo un nuovo movimento.'
    $dashboard = Invoke-LitraApi GET home $admin
    $stats = $dashboard.tanks[0].stats
    Assert-LitraTest ($dashboard.tanks[0].level -eq 615) 'Giacenza dopo rettifica.'
    Assert-LitraTest ($stats.withdrawn -eq 85 -and $stats.deposited -eq 200 -and $stats.cost -eq 360) 'Statistiche distinte tra carichi, prelievi e rettifiche.'
    Assert-LitraTest ($stats.lastSevenDays.Count -eq 7 -and ($stats.lastSevenDays | Measure-Object -Sum).Sum -eq 85) 'Prelievi corretti ultimi sette giorni.'
    Assert-LitraTest (($dashboard.vehicles | Where-Object id -EQ $car).kmPerLiter -eq 20) 'Consumo tra pieni dopo rettifica.'
    $driverView = Invoke-LitraApi GET home $driver
    Assert-LitraTest ($null -eq ($driverView.vehicles | Where-Object id -EQ $car).kmPerLiter) 'Statistiche del veicolo riservate.'
    Write-Host 'OK  Permessi, capienza, contachilometri, storico, idempotenza, rettifiche e statistiche'

    Invoke-LitraApi POST tanks $admin @{name='Secondario';location='Roma';capacity=100;initialLevel=100} | Out-Null
    $small = ((Invoke-LitraApi GET home $admin).tanks | Where-Object name -EQ 'Secondario').id
    $a = Send-LitraRequest POST movements $driver (New-LitraWithdrawal $small $car 70 11000)
    $b = Send-LitraRequest POST movements $driver (New-LitraWithdrawal $small $otherCar 70 1200)
    $statuses = @((Receive-LitraResponse $a ($success + $invalid)).Status, (Receive-LitraResponse $b ($success + $invalid)).Status)
    $after = (Invoke-LitraApi GET home $admin).tanks
    Assert-LitraTest (@($statuses | Where-Object { $_ -in $success }).Count -eq 1) 'Una sola richiesta concorrente deve riuscire.'
    Assert-LitraTest (($after | Where-Object id -EQ $small).level -eq 30 -and ($after | Where-Object id -EQ $tankId).level -eq 615) 'Isolamento delle giacenze e concorrenza.'
    Write-Host 'OK  Concorrenza tra due prelievi e isolamento tra serbatoi'

    $user.password = $null
    $user.canWithdraw = $false
    $user.canDeposit = $true
    Invoke-LitraApi PUT "users/$driverId" $admin $user | Out-Null
    Invoke-LitraApi GET home $driver -Expected 401
    $driver = (Invoke-LitraApi POST login -Payload $login).token
    Invoke-LitraApi POST movements $driver (New-LitraWithdrawal $small $car 5 11500) 403
    $deposit.requestId = [guid]::NewGuid()
    $deposit.tankId = $small
    $deposit.liters = 25.75
    $deposit.invoice = 'TEST-02'
    Invoke-LitraApi POST movements $driver $deposit | Out-Null
    $after = (Invoke-LitraApi GET home $driver).tanks
    Assert-LitraTest (($after | Where-Object id -EQ $small).level -eq 55.75) 'Autorizzazione al carico con litri frazionari.'
    $load = @(Invoke-LitraApi GET "tanks/$small/movements" $admin)[0]
    Invoke-LitraApi POST "movements/$($load.id)/correction" $admin @{requestId=[guid]::NewGuid();newLiters=0;reason='Carico annullato'} | Out-Null
    $updated = (Invoke-LitraApi GET home $admin).tanks | Where-Object id -EQ $small
    Assert-LitraTest ($updated.level -eq 30 -and $updated.stats.cost -eq 0 -and $updated.stats.deposited -eq 0) 'Annullamento del carico e del costo.'
    Invoke-LitraApi POST tanks $admin @{name='Vuoto';location='Roma';capacity=100;initialLevel=0} | Out-Null
    $empty = (Invoke-LitraApi GET home $admin).tanks | Where-Object name -EQ 'Vuoto'
    Assert-LitraTest ($empty.level -eq 0) 'È ammessa la giacenza iniziale esplicitamente pari a zero.'
    Write-Host 'OK  Storico stabile, annullamento di un carico e giacenza iniziale esplicita'
    Invoke-LitraApi POST "users/$driverId/reset" $admin @{password=$resetPassword} | Out-Null
    Invoke-LitraApi GET home $driver -Expected 401
    Invoke-LitraApi POST login -Payload $login -Expected 401
    $login.password = $resetPassword
    $afterReset = Invoke-LitraApi POST login -Payload $login
    Assert-LitraTest $afterReset.user.mustChangePassword 'Cambio password dopo il reset.'
    $user.isActive = $false
    Invoke-LitraApi PUT "users/$driverId" $admin $user | Out-Null
    Invoke-LitraApi POST login -Payload $login -Expected 401
    Invoke-LitraApi POST logout $admin | Out-Null
    Invoke-LitraApi GET home $admin -Expected 401
    Write-Host 'OK  Reset, revoca delle sessioni, disattivazione e logout'

    # Stessa istanza SQL e stesso indirizzo locale, senza bootstrap o modifiche allo schema.
    $start.Environment['ASPNETCORE_ENVIRONMENT'] = 'Production'
    $start.Environment['DOTNET_ENVIRONMENT'] = 'Production'
    $start.Environment['Database__Initialize'] = 'false'
    $null = $start.Environment.Remove('Bootstrap__Username')
    $null = $start.Environment.Remove('Bootstrap__Password')
    $adminLogin = @{ username = $adminUsername; password = $adminPassword }
    foreach ($case in @(
        @{ networks = ''; status = 400 }
        @{ networks = '10.0.1.0/24'; status = 403 }
        @{ networks = '10.0.1.0/24,127.0.0.1/32'; status = 200 }
    )) {
        Stop-LitraApi $api
        $api = $null
        if ($case.networks) { $start.Environment['InternalHttp__AllowedNetworks'] = $case.networks }
        $api = [Diagnostics.Process]::Start($start)
        Wait-LitraApi $api
        $result = Invoke-LitraApi POST login -Payload $adminLogin -Expected $case.status
        if ($case.status -eq 403) {
            # L'indirizzo della connessione effettiva resta 127.0.0.1.
            $client.DefaultRequestHeaders.Add('X-Forwarded-For', '10.0.1.15')
            try { Invoke-LitraApi POST login -Payload $adminLogin -Expected 403 }
            finally { $null = $client.DefaultRequestHeaders.Remove('X-Forwarded-For') }
        } elseif ($case.status -eq 200) {
            $lanDashboard = Invoke-LitraApi GET home $result.token
            Assert-LitraTest ($lanDashboard.user.isAdmin -and ($lanDashboard.tanks | Where-Object id -EQ $tankId).level -eq 615) 'Giacenza persistente dopo il riavvio in LAN.'
            Invoke-LitraApi POST logout $result.token | Out-Null
        }
    }
    Write-Host 'OK  Produzione, HTTP disabilitato di default, reti consentite, indirizzo reale e accesso LAN'
} finally {
    $client.Dispose()
    if ($null -ne $api) { Stop-LitraApi $api }
    if ($createdInstance) {
        & $localDb stop $name -k | Out-Null
        & $localDb delete $name | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Rimozione istanza temporanea $name non riuscita." }
    }
    if ($createdFolder) {
        foreach ($file in @($dataPath, $logPath)) {
            if (Test-Path -LiteralPath $file -PathType Leaf) { Remove-Item -LiteralPath $file }
        }
        [IO.Directory]::Delete($folder, $false)
    }
}
