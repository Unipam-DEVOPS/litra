using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Litra.Contracts;

namespace Litra.Mobile;

internal sealed record SavedSession(string Server, Session Session);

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
    private const string SessionKey = "litra.session.v1";
    internal const string CompanyServer = "http://10.0.1.42:8181";
    private static readonly HttpClient Http = new(new HttpClientHandler
        { AllowAutoRedirect = false, UseCookies = false, UseProxy = false })
    {
        BaseAddress = new Uri(CompanyServer + "/api/"),
        Timeout = TimeSpan.FromSeconds(25),
        MaxResponseContentBufferSize = 4 * 1024 * 1024
    };
    private SavedSession? _login;
    public event Action<string>? SignedOut;

    public async Task<UserDto?> RestoreAsync()
    {
        try
        {
            var json = await SecureStorage.Default.GetAsync(SessionKey);
            var saved = json is null ? null : JsonSerializer.Deserialize(json,Wire.Default.SavedSession);
            if (saved != null && saved.Session.ExpiresAt > DateTimeOffset.UtcNow && saved.Server == CompanyServer)
            {
                _login = saved;
                return saved.Session.User;
            }
        }
        catch (Exception) { /* A device restore can invalidate the platform encryption key. */ }
        ClearSession();
        return null;
    }

    public async Task<UserDto> SignInAsync(string email, string password)
    {
        var body = JsonContent.Create(new LoginRequest(email.Trim(),password),Wire.Default.LoginRequest);
        using var response = await SendAsync(HttpMethod.Post,"login",body);
        var session = await ReadAsync(response,Wire.Default.Session);
        if (session.User == null || string.IsNullOrEmpty(session.Token) || session.ExpiresAt<=DateTimeOffset.UtcNow)
            throw new InvalidOperationException("La risposta del server non è valida. Controlla l’indirizzo e l’ora del telefono.");
        var saved = new SavedSession(CompanyServer,session);
        try { await SecureStorage.Default.SetAsync(SessionKey,JsonSerializer.Serialize(saved,Wire.Default.SavedSession)); }
        catch (Exception)
        {
            ClearSession();
            throw new InvalidOperationException("Archivio protetto non disponibile. Controlla le impostazioni del telefono.");
        }
        _login = saved;
        return session.User;
    }

    private void ClearSession()
    {
        _login = null;
        try { SecureStorage.Default.Remove(SessionKey); }
        catch (Exception) { /* A lost key cannot be reused. */ }
    }

    private void EndSession(string message)
    {
        if (_login == null) return;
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

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, HttpContent? body=null)
    {
        var current = _login;
        bool login = path == "login";
        if (!login && current is null) throw new InvalidOperationException("Accedi di nuovo.");
        var target = new Uri(Http.BaseAddress!, path);
        if (!Http.BaseAddress!.IsBaseOf(target)) throw new InvalidOperationException("Destinazione non consentita.");
        using var request = new HttpRequestMessage(method, target) { Content = body };
        if (!login) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",current!.Session.Token);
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
            if (response.StatusCode==HttpStatusCode.Unauthorized && !login && current==_login)
                EndSession("Sessione scaduta o revocata. Accedi nuovamente.");
            var message = response.StatusCode switch
            {
                HttpStatusCode.TooManyRequests => "Troppi tentativi. Attendi un minuto e riprova.",
                HttpStatusCode.Unauthorized => "Accesso non riuscito. Controlla email e password.",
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
