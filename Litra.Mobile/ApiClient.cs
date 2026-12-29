using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Litra.Contracts;

namespace Litra.Mobile;

// Il server verifica sempre il token dopo lo sblocco. Ruoli e permessi arrivano dalla rete.
internal sealed record SavedSession(string Server, string Token, DateTimeOffset ExpiresAt, int UserId);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SavedSession))]
[JsonSerializable(typeof(LoginRequest))]
[JsonSerializable(typeof(Session))]
[JsonSerializable(typeof(ChangePasswordRequest))]
[JsonSerializable(typeof(ResetPasswordRequest))]
[JsonSerializable(typeof(SaveUser))]
[JsonSerializable(typeof(UserDto[]))]
[JsonSerializable(typeof(SaveVehicle))]
[JsonSerializable(typeof(CreateTank))]
[JsonSerializable(typeof(SetActive))]
[JsonSerializable(typeof(Dashboard))]
[JsonSerializable(typeof(CreateMovement))]
[JsonSerializable(typeof(CorrectMovement))]
[JsonSerializable(typeof(MovementDto[]))]
internal partial class Wire : JsonSerializerContext;

public sealed class ApiClient
{
    internal const string CompanyServer = "http://10.0.1.42:8181";
    private static readonly HttpClient Http = new(new HttpClientHandler
        { AllowAutoRedirect = false, UseCookies = false, UseProxy = false })
    {
        BaseAddress = new Uri(CompanyServer + "/api/"),
        Timeout = TimeSpan.FromSeconds(25),
        MaxResponseContentBufferSize = 4 * 1024 * 1024
    };
    private Session? _login;
    public event Action<string>? SignedOut;

    public ApiClient()
    {
        // La versione 1.1 effettuava il rientro automatico senza verifica biometrica.
        // Il primo accesso dopo l'aggiornamento deve sempre chiedere la password.
        try { SecureStorage.Default.Remove("litra.session.v1"); }
        catch (Exception) { /* La vecchia sessione non viene mai letta. */ }
    }

    public async Task<UserDto> SignInAsync(string username, string password)
    {
        var body = JsonContent.Create(new LoginRequest(username.Trim(), password), Wire.Default.LoginRequest);
        using var response = await SendAsync(HttpMethod.Post, "login", body);
        var session = await ReadAsync(response, Wire.Default.Session);
        if (session.User is null || string.IsNullOrEmpty(session.User.Username) ||
            string.IsNullOrEmpty(session.Token) || session.ExpiresAt <= DateTimeOffset.UtcNow)
            throw new InvalidOperationException("Verifica la versione dell’API Litra e l’ora del telefono.");

        // Sostituisci l'eventuale accesso del dipendente precedente solo dopo un login valido.
        ClearSession();
        _login = session;
        return session.User;
    }

    public async Task EnableBiometricsAsync()
    {
        var active = _login;
        if (active is null || active.User.MustChangePassword || active.ExpiresAt <= DateTimeOffset.UtcNow)
            throw new InvalidOperationException("Accedi prima con la password definitiva.");
        var saved = new SavedSession(CompanyServer, active.Token, active.ExpiresAt, active.User.Id);
        await SessionVault.SaveAsync(JsonSerializer.Serialize(saved, Wire.Default.SavedSession));
    }

    public async Task<UserDto> UnlockAsync()
    {
        var json = await SessionVault.UnlockAsync();
        SavedSession? saved;
        try { saved = JsonSerializer.Deserialize(json, Wire.Default.SavedSession); }
        catch (JsonException) { saved = null; }
        if (saved is null || saved.Server != CompanyServer || saved.Token is not { Length: 43 }
            || saved.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            SessionVault.Clear();
            throw new InvalidOperationException("Sessione scaduta. Accedi con username e password.");
        }

        // La biometria apre la chiave locale. Solo l'API può confermare la sessione.
        using var response = await SendAsync(HttpMethod.Get, "home", unlockToken: saved.Token);
        var user = (await ReadAsync(response, Wire.Default.Dashboard)).User;
        if (user is null || !user.IsActive || user.Id != saved.UserId || user.MustChangePassword)
        {
            SessionVault.Clear();
            throw new InvalidOperationException("Accedi con username e password.");
        }
        _login = new Session(saved.Token, saved.ExpiresAt, user);
        return user;
    }

    // Blocco locale al passaggio in background. Il logout elimina anche la chiave.
    internal void Lock() => _login = null;

    private void ClearSession()
    {
        Lock();
        SessionVault.Clear();
    }

    private void EndSession(string message)
    {
        ClearSession();
        MainThread.BeginInvokeOnMainThread(() => SignedOut?.Invoke(message));
    }

    public async Task LogoutAsync()
    {
        var message = "";
        try { await WriteAsync(HttpMethod.Post,"logout",null); }
        catch { message = "Disconnesso dal dispositivo. Il server non ha confermato la revoca della sessione."; }
        EndSession(message);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, HttpContent? body=null, string? unlockToken=null)
    {
        var current = _login;
        bool login = path == "login";
        if (unlockToken is not null && (path != "home" || method != HttpMethod.Get))
            throw new InvalidOperationException("Percorso di sblocco non valido.");
        if (!login && current is null && unlockToken is null) throw new InvalidOperationException("Accedi di nuovo.");
        var target = new Uri(Http.BaseAddress!, path);
        if (!Http.BaseAddress!.IsBaseOf(target)) throw new InvalidOperationException("Destinazione non consentita.");
        using var request = new HttpRequestMessage(method, target) { Content = body };
        if (!login) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",unlockToken ?? current!.Token);
        HttpResponseMessage response;
        try { response = await Http.SendAsync(request); }
        catch (OperationCanceledException)
        {
            var message = path.StartsWith("movements",StringComparison.Ordinal)
                ? "Conferma non ricevuta. Riprova in questo modulo senza cambiare i dati. Prima di aprirne uno nuovo controlla lo storico."
                : "Tempo di attesa scaduto. Controlla la rete e riprova.";
            throw new InvalidOperationException(message);
        }
        catch (HttpRequestException) { throw new InvalidOperationException("Server interno non raggiungibile. Verifica la connessione alla rete aziendale."); }
        if (response.IsSuccessStatusCode) return response;
        using (response)
        {
            if (response.StatusCode == HttpStatusCode.Unauthorized && !login)
            {
                if (unlockToken is not null)
                {
                    SessionVault.Clear();
                    throw new InvalidOperationException("Sessione scaduta o revocata. Accedi con la password.");
                }
                if (current == _login) EndSession("Sessione scaduta o revocata. Accedi nuovamente.");
            }
            var message = response.StatusCode switch
            {
                HttpStatusCode.TooManyRequests => "Troppi tentativi. Attendi un minuto e riprova.",
                HttpStatusCode.Unauthorized => "Accesso non riuscito. Controlla username e password.",
                HttpStatusCode.Forbidden => "Operazione non autorizzata.",
                _ => $"Richiesta non riuscita (HTTP {(int)response.StatusCode})."
            };
            try
            {
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                if (json.RootElement.ValueKind==JsonValueKind.Object && json.RootElement.TryGetProperty("message", out var error)
                    && error.ValueKind==JsonValueKind.String && error.GetString() is { Length: >0 and <512 } text)
                    message = text;
            }
            catch (JsonException) { }
            throw new InvalidOperationException(message);
        }
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response,JsonTypeInfo<T> type)
    {
        try { return await response.Content.ReadFromJsonAsync(type) ?? throw new JsonException(); }
        catch (JsonException) { throw new InvalidOperationException("Risposta non valida. Verifica l’indirizzo del server Litra."); }
    }

    private async Task<T> GetAsync<T>(string path,JsonTypeInfo<T> type)
    {
        using var response = await SendAsync(HttpMethod.Get,path);
        return await ReadAsync(response,type);
    }

    private async Task WriteAsync(HttpMethod method,string path,HttpContent? data)
    {
        using var response = await SendAsync(method,path,data);
    }

    public Task<Dashboard> HomeAsync() => GetAsync("home",Wire.Default.Dashboard);
    public Task<UserDto[]> UsersAsync() => GetAsync("users",Wire.Default.UserDtoArray);
    public Task<MovementDto[]> HistoryAsync(int tankId, int skip, int? throughId = null) =>
        GetAsync($"tanks/{tankId}/movements?skip={skip}" + (throughId is null ? "" : $"&throughId={throughId}"),
            Wire.Default.MovementDtoArray);
    public Task SaveUserAsync(int? id,SaveUser input) => WriteAsync(id==null?HttpMethod.Post:HttpMethod.Put,
        id==null?"users":$"users/{id}",JsonContent.Create(input,Wire.Default.SaveUser));
    public Task ResetPasswordAsync(int id,string password) => WriteAsync(HttpMethod.Post,$"users/{id}/reset",
        JsonContent.Create(new ResetPasswordRequest(password),Wire.Default.ResetPasswordRequest));
    public Task SaveVehicleAsync(int? id,SaveVehicle input) => WriteAsync(id==null?HttpMethod.Post:HttpMethod.Put,
        id==null?"vehicles":$"vehicles/{id}",JsonContent.Create(input,Wire.Default.SaveVehicle));
    public Task CreateTankAsync(CreateTank input) => WriteAsync(HttpMethod.Post,"tanks",
        JsonContent.Create(input,Wire.Default.CreateTank));
    public Task SetTankActiveAsync(int id,bool active) => WriteAsync(HttpMethod.Put,$"tanks/{id}/active",
        JsonContent.Create(new SetActive(active),Wire.Default.SetActive));
    public Task RecordAsync(CreateMovement input) => WriteAsync(HttpMethod.Post,"movements",
        JsonContent.Create(input,Wire.Default.CreateMovement));
    public Task CorrectAsync(int id,CorrectMovement input) => WriteAsync(HttpMethod.Post,$"movements/{id}/correction",
        JsonContent.Create(input,Wire.Default.CorrectMovement));
    public async Task ChangePasswordAsync(string current,string password)
    {
        await WriteAsync(HttpMethod.Post,"password",
            JsonContent.Create(new ChangePasswordRequest(current,password),Wire.Default.ChangePasswordRequest));
        EndSession("Password aggiornata. Accedi con quella nuova.");
    }
}
